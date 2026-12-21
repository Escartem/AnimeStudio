using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using Avalonia.Threading;
using AnimeStudio.GUI.Collections;
using AnimeStudio.GUI.Services;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class AssetBrowserViewModel : ToolViewModel
    {
        private static readonly FileFilter[] mapFilters = { new("MessagePack AssetMap File", "*.map"), new("JSON AssetMap File", "*.json") };

        private readonly StudioSession session;
        private List<AssetEntry> first = new();
        private List<AssetEntry> second = new();
        private List<AssetEntry> entries = new();
        // by reference, AssetEntry is a record and identical entries would be merged
        private Dictionary<AssetEntry, int> entryPositions = new(ReferenceEqualityComparer.Instance);
        private CancellationTokenSource queryCts;
        private bool updatingTypes;
        private bool typesChanged;

        public static IReadOnlyList<string> DiffModes { get; } = new[] { "Assets Only in First Map", "Assets Only in Second Map", "Assets with Differences" };

        [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText))] private IndexedList<AssetEntry> rows = new(Array.Empty<AssetEntry>(), Array.Empty<int>());
        [ObservableProperty] private string nameFilter = string.Empty;
        [ObservableProperty] private string containerFilter = string.Empty;
        [ObservableProperty] private string sourceFilter = string.Empty;
        [ObservableProperty] private string pathFilter = string.Empty;
        [ObservableProperty] private string hashFilter = string.Empty;
        [ObservableProperty] private int diffMode;
        [ObservableProperty] private bool hasFirst;
        [ObservableProperty] private bool hasSecond;
        [ObservableProperty] private bool isBusy;
        [ObservableProperty] private string sortColumn;
        [ObservableProperty] private string searchError;
        [ObservableProperty] private bool sortDescending;

        public string CountText => AssetListViewModel.DescribeCount(Rows.Count, entries.Count);

        public ObservableCollection<TypeFilterItem> Types { get; } = new();
        // only read when needed, copying a selection of millions of rows is slow
        public Func<IEnumerable<AssetEntry>> SelectionProvider { get; set; } = Array.Empty<AssetEntry>;

        private List<AssetEntry> SelectedEntries() => SelectionProvider().ToList();

        public AssetBrowserViewModel(StudioSession session) : base(ToolIds.AssetBrowser, "Asset Browser")
        {
            this.session = session;
        }

        private async Task LoadMapAsync(Action<List<AssetEntry>> use)
        {
            var files = await Shell.Dialogs.PickFilesAsync("Load AssetMap", false, null, mapFilters);
            if (files == null)
                return;
            await Shell.RunTaskAsync(TaskKind.AssetMap, $"Loading asset map {Path.GetFileName(files[0])}", async task =>
            {
                IsBusy = true;
                try
                {
                    session.Status.SetStatus("Reading the asset map...");
                    Logger.Info("Loading AssetMap...");
                    if (!await Task.Run(() => ResourceMap.FromFile(files[0], task.Token), task.Token))
                    {
                        session.Status.SetStatus("Could not read the asset map, see the Log");
                        return;
                    }
                    use(ResourceMap.GetEntries());
                    session.Status.SetStatus("Building the asset list...");
                    await RebuildAsync();
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    session.Status.SetStatus($"Asset map loaded, {entries.Count} assets");
                }
                finally
                {
                    IsBusy = false;
                }
            });
        }

        [RelayCommand]
        private Task LoadFirst() => LoadMapAsync(loaded =>
        {
            first = loaded;
            HasFirst = first.Count > 0;
            SortColumn = null;
            Types.Clear();
        });

        [RelayCommand]
        private Task LoadSecond() => LoadMapAsync(loaded =>
        {
            second = loaded;
            HasSecond = second.Count > 0;
        });

        [RelayCommand]
        private async Task ClearSecond()
        {
            second = new List<AssetEntry>();
            HasSecond = false;
            DiffMode = 0;
            await RebuildAsync();
        }

        partial void OnDiffModeChanged(int value) => RebuildAsync().Forget();

        private async Task RebuildAsync()
        {
            var a = first;
            var b = second;
            var mode = DiffMode;
            var (list, positions, types) = await Task.Run(() =>
            {
                List<AssetEntry> result;
                if (b.Count == 0)
                {
                    result = a;
                }
                else
                {
                    var comparer = new AssetEntryComparer();
                    result = mode switch
                    {
                        0 => a.Except(b, comparer).ToList(),
                        1 => b.Except(a, comparer).ToList(),
                        _ => a.Join(b, x => (x.Name, x.Container, x.PathID), y => (y.Name, y.Container, y.PathID), (x, y) => (x, y))
                              .Where(p => p.x.Hash != p.y.Hash).Select(p => p.x).ToList(),
                    };
                }
                var map = new Dictionary<AssetEntry, int>(result.Count, ReferenceEqualityComparer.Instance);
                var found = new HashSet<ClassIDType>();
                for (var i = 0; i < result.Count; i++)
                {
                    map.TryAdd(result[i], i);
                    found.Add(result[i].Type);
                }
                return (result, map, found.OrderBy(AssetRow.GetTypeName).ToList());
            });
            entries = list;
            entryPositions = positions;

            var hidden = Types.Where(x => !x.IsChecked).Select(x => x.Type).ToHashSet();
            Types.Clear();
            var items = types.Select(x => new TypeFilterItem { Type = x, IsChecked = !hidden.Contains(x) }).ToList();
            Types.Add(new TypeFilterItem { IsChecked = items.All(x => x.IsChecked) });
            foreach (var item in items)
                Types.Add(item);
            foreach (var item in Types)
                item.PropertyChanged += (_, _) => OnTypeChanged(item);
            await SearchAsync();
        }

        private void OnTypeChanged(TypeFilterItem item)
        {
            if (updatingTypes)
                return;
            updatingTypes = true;
            if (item == Types[0])
            {
                foreach (var type in Types)
                    type.IsChecked = item.IsChecked;
            }
            else
            {
                Types[0].IsChecked = Types.Skip(1).All(x => x.IsChecked);
            }
            updatingTypes = false;
            typesChanged = true;
        }

        public Task ApplyTypesAsync()
        {
            if (!typesChanged)
                return Task.CompletedTask;
            typesChanged = false;
            return SearchAsync();
        }

        [RelayCommand]
        private async Task SearchAsync()
        {
            var filters = new List<(Func<AssetEntry, string> Field, string Pattern)>();
            bool Add(Func<AssetEntry, string> field, string pattern)
            {
                if (string.IsNullOrEmpty(pattern))
                    return true;
                try
                {
                    AssetQuery.CreateRegex(pattern);
                    filters.Add((field, pattern));
                    return true;
                }
                catch (ArgumentException e)
                {
                    SearchError = e.Message;
                    return false;
                }
            }
            SearchError = null;
            if (!Add(x => x.Name, NameFilter) || !Add(x => x.Container, ContainerFilter) || !Add(x => x.Source, SourceFilter)
                || !Add(x => x.PathID.ToString(), PathFilter) || !Add(x => x.Hash ?? string.Empty, HashFilter))
            {
                return;
            }
            var types = Types.Count > 0 && !Types[0].IsChecked
                ? Types.Where(x => x.IsChecked && x.Type != null).Select(x => x.Type.Value).ToHashSet()
                : null;

            queryCts?.Cancel();
            var cts = queryCts = new CancellationTokenSource();
            var source = entries;
            var positions = entryPositions;
            (string Column, bool Descending)? currentSort = SortColumn == null ? null : (SortColumn, SortDescending);
            IndexedList<AssetEntry> result;
            try
            {
                var query = Task.Run(() =>
                {
                    var indices = AssetQuery.Filter(source.Count, () =>
                    {
                        var parts = filters.Select(x => (x.Field, Regex: AssetQuery.CreateRegex(x.Pattern))).ToArray();
                        return i =>
                        {
                            var entry = source[i];
                            if (types != null && !types.Contains(entry.Type))
                                return false;
                            foreach (var (field, regex) in parts)
                            {
                                if (!regex.IsMatch(field(entry) ?? string.Empty))
                                    return false;
                            }
                            return true;
                        };
                    }, cts.Token);
                    if (currentSort is { } s)
                    {
                        Func<AssetEntry, string> key = s.Column switch
                        {
                            nameof(AssetEntry.Container) => x => x.Container,
                            nameof(AssetEntry.Source) => x => x.Source,
                            nameof(AssetEntry.Type) => x => AssetRow.GetTypeName(x.Type),
                            nameof(AssetEntry.Hash) => x => x.Hash,
                            _ => x => x.Name,
                        };
                        Comparison<int> compare = s.Column == nameof(AssetEntry.PathID)
                            ? (x, y) => source[x].PathID.CompareTo(source[y].PathID)
                            : (x, y) => string.CompareOrdinal(key(source[x]), key(source[y]));
                        indices = IndexSort.Sort(indices, compare, s.Descending, cts.Token);
                    }
                    return new IndexedList<AssetEntry>(source, indices, positions);
                }, cts.Token);
                if (await Task.WhenAny(query, Task.Delay(AssetListViewModel.BusyDelay)) != query && cts == queryCts)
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
            if (!cts.IsCancellationRequested && source == entries)
                Rows = result;
        }

        public Task SortAsync(string column)
        {
            SortDescending = SortColumn == column && !SortDescending;
            SortColumn = column;
            return SearchAsync();
        }

        [RelayCommand]
        public void Clear()
        {
            ResourceMap.Clear();
            first = new List<AssetEntry>();
            second = new List<AssetEntry>();
            entries = new List<AssetEntry>();
            entryPositions = new Dictionary<AssetEntry, int>(ReferenceEqualityComparer.Instance);
            HasFirst = HasSecond = false;
            Types.Clear();
            Rows = new IndexedList<AssetEntry>(entries, Array.Empty<int>());
        }

        [RelayCommand]
        private async Task LoadSelected()
        {
            var selected = SelectedEntries();
            if (selected.Count == 0)
                return;
            var (items, paths) = await Task.Run(() =>
            {
                var exists = new Dictionary<string, bool>();
                var kept = new List<AssetFilterDataItem>(selected.Count);
                foreach (var entry in selected)
                {
                    if (string.IsNullOrEmpty(entry.Source))
                        continue;
                    if (!exists.TryGetValue(entry.Source, out var found))
                    {
                        exists[entry.Source] = found = SplitFile.Exists(entry.Source);
                        if (!found)
                            Logger.Warning($"Unable to find file {entry.Source}, skipping...");
                    }
                    if (found)
                        kept.Add(new AssetFilterDataItem { Source = entry.Source, Type = entry.Type, Name = entry.Name, PathID = entry.PathID, Offset = entry.Offset });
                }
                return (kept, exists.Where(x => x.Value).Select(x => x.Key).ToArray());
            });
            if (paths.Length == 0)
            {
                session.Status.SetStatus("None of the selected source files exist on disk, see the Log");
                return;
            }

            if (MapGame() is not { } game)
                return;
            Logger.Info("Loading...");
            await Shell.LoadPathsAsync(items, game, paths);
        }

        private Game MapGame()
        {
            var game = GameManager.GetGame(ResourceMap.GetGame());
            if (game == null)
                session.Status.SetStatus($"The asset map is for {ResourceMap.GetGame()}, which isn't in the game list");
            return game;
        }

        [RelayCommand]
        private async Task ExportSelected()
        {
            var selected = SelectedEntries();
            if (selected.Count == 0)
            {
                session.Status.SetStatus("No asset is selected in the Asset Browser");
                return;
            }
            if (MapGame() is not { } game)
                return;
            var folder = await Shell.PickSaveFolderAsync();
            if (folder == null)
                return;

            var (wanted, files) = await Task.Run(() =>
            {
                var sources = selected.Select(x => x.Source).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToLookup(SplitFile.Exists);
                foreach (var missing in sources[false])
                    Logger.Warning($"Unable to find file {missing}, skipping...");
                return (selected.Select(x => (x.Name, x.Type, x.PathID, x.Offset)).ToHashSet(), sources[true].ToList());
            });
            if (files.Count == 0)
            {
                session.Status.SetStatus("None of the selected source files exist on disk, see the Log");
                return;
            }
            await Shell.RunTaskAsync(TaskKind.BrowserExport, $"Exporting {selected.Count} assets from the asset map", async task =>
            {
                await Shell.ResetViewAsync();
                if (game != session.Game)
                {
                    session.SetGame(game);
                    Shell.Game.Refresh();
                }
                var manager = session.AssetsManager;
                manager.Game = game;
                manager.SpecifyUnityVersion = session.UnityVersion;
                manager.SpecifyGameVersion = session.GameVersion;
                manager.FilterData = new AssetFilterData { Items = new List<AssetFilterDataItem>() };
                var options = new CatalogOptions
                {
                    IncludeModelGameObjects = true,
                    BuildScene = false,
                    SkipContainer = session.Settings.SkipContainer,
                    UseBundleContainerName = session.Settings.UseBundleContainerName,
                };
                var exported = 0;
                var token = task.Token;
                using var stop = token.Register(manager.Abort);
                await Task.Run(() =>
                {
                    session.LoadAssemblies(files[0]);
                    var index = 0;
                    for (int i = 0; i < files.Count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        session.Status.SetStatus($"Exporting from {Path.GetFileName(files[i])} ({i + 1}/{files.Count})");
                        Progress.ReportOverall(i, files.Count);
                        manager.LoadFiles(files[i]);
                        if (manager.assetsFileList.Count > 0)
                        {
                            var catalog = new CatalogBuilder(session.Context, options).Build(token, index);
                            index = catalog.Rows.Select(x => x.Index + 1).Append(index).Max();
                            var rows = catalog.Rows.Where(x => wanted.Contains((x.Name, x.Type, x.PathID, x.SourceFile?.offset ?? 0))).ToList();
                            exported += session.Exports.ExportAssets(folder, rows, ExportType.Convert, token, openAfterExport: false);
                        }
                        manager.Clear();
                    }
                    session.Exports.WarnAboutScripts();
                }, token);
                session.Status.SetStatus($"Exported {exported} of {selected.Count} assets from {files.Count} files");
                if (exported > 0 && session.Settings.OpenAfterExport)
                    AnimeStudio.App.Shell.OpenFolder(folder);
            });
        }

        [RelayCommand]
        private async Task RelocateSource()
        {
            var folder = await Shell.Dialogs.PickFolderAsync("Select your new folder");
            if (folder == null)
                return;
            await Shell.RunTaskAsync(TaskKind.AssetMap, $"Relocating the sources to {Path.GetFileName(folder)}", async task =>
            {
                var view = Rows;
                session.Status.SetStatus($"Listing the files of {folder}...");
                var missing = await Task.Run(() =>
                {
                    var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in FileSearch.All(folder))
                    {
                        task.Token.ThrowIfCancellationRequested();
                        files[Path.GetFileName(file)] = file;
                    }
                    var count = 0;
                    foreach (var entry in view)
                    {
                        if (files.TryGetValue(Path.GetFileName(entry.Source), out var newPath))
                            entry.Source = newPath;
                        else
                            count++;
                    }
                    return count;
                }, task.Token);
                Rows = new IndexedList<AssetEntry>(view.Source, view.Indices, entryPositions);
                Logger.Info($"Relocated sources folder ! Unmoved assets because of missing file : {missing}.");
            });
        }
    }
}
