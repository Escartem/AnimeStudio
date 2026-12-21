using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using AnimeStudio.App;
using AnimeStudio.GUI.Collections;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class TypeFilterItem : ObservableObject
    {
        public ClassIDType? Type { get; init; }
        public string Name => Type is { } t ? AssetRow.GetTypeName(t) : "All";
        [ObservableProperty] private bool isChecked;
    }

    public partial class AssetListViewModel : ToolViewModel
    {
        private const int HashQueueLimit = 512;
        internal const int BusyDelay = 150;

        private readonly StudioSession session;
        private readonly DispatcherTimer searchDebounce;
        private CancellationTokenSource queryCts;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(SortColumn)), NotifyPropertyChangedFor(nameof(SortDescending))]
        private AssetSort? sort;
        private bool updatingTypes;
        private bool resettingSearch;

        private readonly LinkedList<AssetRow> hashQueue = new();
        private readonly HashSet<AssetRow> hashQueued = new();
        private readonly List<AssetRow> hashed = new();
        private bool hashWorkerRunning;

        [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText)), NotifyPropertyChangedFor(nameof(ShowsHint))] private IndexedRowList rows = IndexedRowList.Empty;
        [ObservableProperty] private string searchText = string.Empty;
        [ObservableProperty] private AssetRow selectedRow;
        [ObservableProperty] private bool isBusy;

        public ObservableCollection<TypeFilterItem> TypeFilters { get; } = new();
        public bool HasTypeFilters => TypeFilters.Count > 1;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText))] private IList<AssetRow> selectedRows = new List<AssetRow>();
        [ObservableProperty] private string searchError;
        public bool ShowsHint => Catalog.Rows.Count == 0;
        public string CountText => DescribeCount(Rows.Count, Catalog.Rows.Count)
            + (SelectedRows.Count > 0 ? $", {SelectedRows.Count:N0} selected ({StudioSession.FormatBytes(SelectedRows.Sum(x => x.FullSize))})" : string.Empty);

        internal static string DescribeCount(int shown, int total) =>
            (shown == total ? $"{total:N0}" : $"{shown:N0} of {total:N0}") + (total == 1 ? " asset" : " assets");
        public string SortColumn => Sort?.Column.ToString();
        public bool SortDescending => Sort?.Descending == true;

        public event Action<AssetRow> RowSelected;

        public AssetListViewModel(StudioSession session) : base(ToolIds.AssetList, "Asset List")
        {
            this.session = session;
            searchDebounce = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) =>
            {
                searchDebounce.Stop();
                ApplyQueryAsync().Forget();
            });
            searchDebounce.Stop();
        }

        private AssetCatalog Catalog => session.Catalog;

        partial void OnSearchTextChanged(string value)
        {
            if (resettingSearch)
                return;
            searchDebounce.Stop();
            searchDebounce.Start();
        }

        private bool searchRequested;
        public event Action SearchRequested;

        public void RequestSearch()
        {
            searchRequested = true;
            SearchRequested?.Invoke();
        }

        internal bool TakeSearchRequest()
        {
            var requested = searchRequested;
            searchRequested = false;
            return requested;
        }

        [RelayCommand]
        private void ClearSearch() => SearchText = string.Empty;

        partial void OnSelectedRowChanged(AssetRow value)
        {
            if (value != null)
                RowSelected?.Invoke(value);
        }

        [RelayCommand]
        private Task SearchNow()
        {
            searchDebounce.Stop();
            return ApplyQueryAsync();
        }

        public void OnCatalogChanged()
        {
            queryCts?.Cancel();
            Sort = null;
            lock (hashQueue)
            {
                hashQueue.Clear();
                hashQueued.Clear();
            }
            updatingTypes = true;
            TypeFilters.Clear();
            TypeFilters.Add(CreateTypeFilter(null, true));
            foreach (var type in Catalog.GetTypes())
                TypeFilters.Add(CreateTypeFilter(type, false));
            updatingTypes = false;
            OnPropertyChanged(nameof(HasTypeFilters));
            resettingSearch = true;
            SearchText = string.Empty;
            SearchError = null;
            resettingSearch = false;

            if (session.Settings.ModelsOnly)
            {
                Rows = IndexedRowList.Empty;
                ApplyQueryAsync().Forget();
            }
            else
            {
                Show(new IndexedRowList(Catalog.Rows, Enumerable.Range(0, Catalog.Rows.Count).ToArray()));
            }
        }

        public void OnRowsChanged()
        {
            var picked = TypeFilters.Where(x => x.IsChecked && x.Type != null).Select(x => x.Type.Value).ToHashSet();
            var types = Catalog.GetTypes();
            updatingTypes = true;
            TypeFilters.Clear();
            TypeFilters.Add(CreateTypeFilter(null, !types.Any(picked.Contains)));
            foreach (var type in types)
                TypeFilters.Add(CreateTypeFilter(type, picked.Contains(type)));
            updatingTypes = false;
            OnPropertyChanged(nameof(HasTypeFilters));
            ApplyQueryAsync().Forget();
        }

        private TypeFilterItem CreateTypeFilter(ClassIDType? type, bool isChecked)
        {
            var item = new TypeFilterItem { Type = type, IsChecked = isChecked };
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TypeFilterItem.IsChecked) && !updatingTypes)
                    OnTypeFilterChanged(item);
            };
            return item;
        }

        private void OnTypeFilterChanged(TypeFilterItem item)
        {
            updatingTypes = true;
            var all = TypeFilters[0];
            if (item != all && item.IsChecked)
                all.IsChecked = false;
            else if (item == all && all.IsChecked)
            {
                foreach (var other in TypeFilters.Skip(1))
                    other.IsChecked = false;
            }
            updatingTypes = false;
            ApplyQueryAsync().Forget();
        }

        private void Show(IndexedRowList list)
        {
            list.AttachPositions();
            Rows = list;
        }

        public async Task SortAsync(AssetColumn column)
        {
            Sort = new AssetSort(column, Sort?.Column == column && !Sort.Value.Descending);
            if (column == AssetColumn.Hash && Catalog.Rows.Any(x => !x.HasHash))
            {
                var rows = Catalog.Rows;
                var completed = false;
                await Shell.RunTaskAsync(TaskKind.Hashes, $"Computing the hashes of {rows.Count} assets", async task =>
                {
                    session.Status.SetStatus("Computing hashes...");
                    await session.ComputeHashesAsync(rows, task.Token);
                    session.Status.SetStatus($"Hashes of {rows.Count} assets computed");
                    completed = true;
                });
                if (!completed || rows != Catalog.Rows)
                    return;
            }
            await ApplyQueryAsync();
        }

        public async Task ApplyQueryAsync()
        {
            var types = TypeFilters.Count > 0 && !TypeFilters[0].IsChecked
                ? TypeFilters.Where(x => x.IsChecked && x.Type != null).Select(x => x.Type.Value).ToHashSet()
                : null;
            var filter = new AssetFilter(types, session.Settings.ModelsOnly, SearchText);
            try
            {
                AssetQuery.CreateRegex(filter.Search);
                SearchError = null;
            }
            catch (ArgumentException ex)
            {
                SearchError = ex.Message;
                return;
            }

            queryCts?.Cancel();
            var cts = queryCts = new CancellationTokenSource();
            var source = Catalog.Rows;
            var currentSort = Sort;
            int[] result;
            try
            {
                var query = Task.Run(() => AssetQuery.Run(source, filter, currentSort, cts.Token), cts.Token);
                if (await Task.WhenAny(query, Task.Delay(BusyDelay)) != query && cts == queryCts)
                    IsBusy = true;
                result = await query;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                if (cts == queryCts)
                    IsBusy = false;
            }
            if (!cts.IsCancellationRequested && source == Catalog.Rows)
                Show(new IndexedRowList(source, result));
        }

        public IReadOnlyList<AssetRow> VisibleRows => Rows;

        public void RequestHash(AssetRow row)
        {
            if (row.HasHash)
                return;
            lock (hashQueue)
            {
                if (!hashQueued.Add(row))
                    return;
                hashQueue.AddFirst(row);
                if (hashQueue.Count > HashQueueLimit)
                {
                    hashQueued.Remove(hashQueue.Last.Value);
                    hashQueue.RemoveLast();
                }
                if (hashWorkerRunning)
                    return;
                hashWorkerRunning = true;
            }
            Task.Run(HashWorker);
        }

        private void HashWorker()
        {
            while (true)
            {
                AssetRow row;
                lock (hashQueue)
                {
                    if (hashQueue.Count == 0)
                    {
                        hashWorkerRunning = false;
                        break;
                    }
                    row = hashQueue.First.Value;
                    hashQueue.RemoveFirst();
                    hashQueued.Remove(row);
                }
                try
                {
                    AssetIo.Shared(() => _ = row.Hash);
                    lock (hashed)
                        hashed.Add(row);
                }
                catch (Exception e)
                {
                    Logger.Verbose($"Unable to hash {row.Name}: {e.Message}");
                }
            }
            Dispatcher.UIThread.Post(() =>
            {
                List<AssetRow> done;
                lock (hashed)
                {
                    done = new List<AssetRow>(hashed);
                    hashed.Clear();
                }
                foreach (var row in done)
                    row.NotifyDisplayChanged();
            }, DispatcherPriority.Background);
        }

        public void RefreshVisible()
        {
            foreach (var row in Rows)
                row.NotifyDisplayChanged();
        }

        [RelayCommand]
        private void GoToSceneHierarchy() => Shell.GoToSceneHierarchy(SelectedRow);

        [RelayCommand]
        private void ShowOriginalFile()
        {
            if (SelectedRow?.SourceFile is { } file)
                Shell.RevealFile(file.originalPath ?? file.fullName);
        }
    }
}
