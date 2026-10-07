using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Avalonia.Collections;
using AnimeStudio.GUI.Avalonia.Services;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static AnimeStudio.AssetsManager;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class AssetBrowserViewModel : ToolViewModel
    {
        private static readonly FileFilter[] mapFilters = { new("MessagePack AssetMap File", "*.map"), new("JSON AssetMap File", "*.json") };

        private readonly StudioSession session;
        private List<AssetEntry> first = new();
        private List<AssetEntry> second = new();
        private List<AssetEntry> entries = new();
        private CancellationTokenSource queryCts;
        private (string Column, bool Descending)? sort;

        public static IReadOnlyList<string> DiffModes { get; } = new[] { "Assets Only in First Map", "Assets Only in Second Map", "Assets with Differences" };

        [ObservableProperty] private IndexedList<AssetEntry> rows = new(Array.Empty<AssetEntry>(), Array.Empty<int>());
        [ObservableProperty] private string nameFilter = string.Empty;
        [ObservableProperty] private string containerFilter = string.Empty;
        [ObservableProperty] private string sourceFilter = string.Empty;
        [ObservableProperty] private string pathFilter = string.Empty;
        [ObservableProperty] private string hashFilter = string.Empty;
        [ObservableProperty] private int diffMode;
        [ObservableProperty] private bool hasFirst;
        [ObservableProperty] private bool hasSecond;
        [ObservableProperty] private bool isBusy;

        public ObservableCollection<TypeFilterItem> Types { get; } = new();
        public IList<AssetEntry> SelectedEntries { get; set; } = new List<AssetEntry>();

        public AssetBrowserViewModel(StudioSession session) : base(ToolIds.AssetBrowser, "Asset Browser")
        {
            this.session = session;
        }

        private async Task<List<AssetEntry>> LoadMapAsync()
        {
            var files = await Shell.Dialogs.PickFilesAsync("Load AssetMap", false, null, mapFilters);
            if (files == null)
                return null;
            IsBusy = true;
            try
            {
                Logger.Info("Loading AssetMap...");
                if (await Task.Run(() => ResourceMap.FromFile(files[0])) == -1)
                {
                    Logger.Error("Failed to load map : Map parse failed");
                    return null;
                }
                return ResourceMap.GetEntries();
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task LoadFirst()
        {
            var loaded = await LoadMapAsync();
            if (loaded == null)
                return;
            first = loaded;
            HasFirst = first.Count > 0;
            sort = null;
            await RebuildAsync();
        }

        [RelayCommand]
        private async Task LoadSecond()
        {
            var loaded = await LoadMapAsync();
            if (loaded == null)
                return;
            second = loaded;
            HasSecond = second.Count > 0;
            await RebuildAsync();
        }

        [RelayCommand]
        private async Task ClearSecond()
        {
            second = new List<AssetEntry>();
            HasSecond = false;
            DiffMode = 0;
            await RebuildAsync();
        }

        partial void OnDiffModeChanged(int value) => _ = RebuildAsync();

        private async Task RebuildAsync()
        {
            var a = first;
            var b = second;
            var mode = DiffMode;
            entries = await Task.Run(() =>
            {
                if (b.Count == 0)
                    return a;
                var comparer = new AssetEntryComparer();
                return mode switch
                {
                    0 => a.Except(b, comparer).ToList(),
                    1 => b.Except(a, comparer).ToList(),
                    _ => a.Join(b, x => (x.Name, x.Container, x.PathID), y => (y.Name, y.Container, y.PathID), (x, y) => (x, y))
                          .Where(p => p.x.Hash != p.y.Hash).Select(p => p.x).ToList(),
                };
            });

            Types.Clear();
            Types.Add(new TypeFilterItem { IsChecked = true });
            foreach (var type in entries.Select(x => x.Type).Distinct().OrderBy(AssetRow.GetTypeName))
                Types.Add(new TypeFilterItem { Type = type });
            await SearchAsync();
        }

        [RelayCommand]
        private async Task SearchAsync()
        {
            var filters = new Dictionary<string, Regex>();
            bool Add(string name, string pattern)
            {
                try
                {
                    filters[name] = new Regex(pattern ?? string.Empty, RegexOptions.IgnoreCase);
                    return true;
                }
                catch (ArgumentException)
                {
                    Logger.Error($"Invalid regex {pattern}");
                    return false;
                }
            }
            var types = Types.Count > 0 && !Types[0].IsChecked
                ? string.Join("|", Types.Where(x => x.IsChecked && x.Type != null).Select(x => "^" + x.Name + "$"))
                : string.Empty;
            if (!Add(nameof(AssetEntry.Name), NameFilter) || !Add(nameof(AssetEntry.Container), ContainerFilter)
                || !Add(nameof(AssetEntry.Source), SourceFilter) || !Add(nameof(AssetEntry.PathID), PathFilter)
                || !Add(nameof(AssetEntry.Type), types) || !Add(nameof(AssetEntry.Hash), HashFilter))
            {
                return;
            }

            queryCts?.Cancel();
            var cts = queryCts = new CancellationTokenSource();
            var source = entries;
            var currentSort = sort;
            int[] result;
            try
            {
                result = await Task.Run(() =>
                {
                    var matches = new List<int>(source.Count);
                    for (var i = 0; i < source.Count; i++)
                    {
                        if ((i & 0xFFF) == 0)
                            cts.Token.ThrowIfCancellationRequested();
                        if (source[i].Matches(filters))
                            matches.Add(i);
                    }
                    var indices = matches.ToArray();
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
                        Array.Sort(indices, s.Descending ? (x, y) => compare(y, x) : compare);
                    }
                    return indices;
                }, cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (!cts.IsCancellationRequested && source == entries)
                Rows = new IndexedList<AssetEntry>(source, result);
        }

        public Task SortAsync(string column)
        {
            sort = (column, sort?.Column == column && !sort.Value.Descending);
            return SearchAsync();
        }

        [RelayCommand]
        public void Clear()
        {
            ResourceMap.Clear();
            first = new List<AssetEntry>();
            second = new List<AssetEntry>();
            entries = new List<AssetEntry>();
            HasFirst = HasSecond = false;
            Types.Clear();
            Rows = new IndexedList<AssetEntry>(entries, Array.Empty<int>());
        }

        [RelayCommand]
        private async Task LoadSelected()
        {
            var items = SelectedEntries.Select(entry => new AssetFilterDataItem
            {
                Source = entry.Source,
                Type = entry.Type,
                Name = entry.Name,
                PathID = entry.PathID,
                Offset = entry.Offset
            }).ToList();

            var paths = items.Select(x => x.Source).ToHashSet();
            foreach (var file in paths.Where(x => !File.Exists(x)).ToList())
            {
                Logger.Warning($"Unable to find file {file}, skipping...");
                paths.Remove(file);
                items.RemoveAll(x => x.Source == file);
            }
            if (paths.Count == 0 || paths.Any(string.IsNullOrEmpty))
                return;

            Logger.Info("Loading...");
            session.SetGame(GameManager.GetGameByType(ResourceMap.GetGameType()));
            Shell.OnGameChanged();
            await Shell.LoadPathsAsync(items, paths.ToArray());
        }

        [RelayCommand]
        private async Task ExportSelected()
        {
            var selected = SelectedEntries.ToArray();
            if (selected.Length == 0)
                return;
            var folder = await Shell.Dialogs.PickFolderAsync("Select the save folder");
            if (folder == null)
                return;

            var wanted = selected.Select(x => (x.Container, x.Name, x.Type, x.PathID)).ToHashSet();
            var files = selected.Select(x => x.Source).Distinct().ToList();
            Shell.ResetFromBrowser();
            var manager = session.AssetsManager;
            manager.Game = session.Game;
            manager.FilterData = new AssetFilterData { Items = new List<AssetFilterDataItem>() };
            var options = new CatalogOptions { IncludeModelGameObjects = true, BuildScene = false };
            var token = session.BeginOperation();

            await Task.Run(() =>
            {
                for (int i = 0; i < files.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    manager.LoadFiles(files[i]);
                    if (manager.assetsFileList.Count > 0)
                    {
                        var rows = new CatalogBuilder(session.Context, options).Build(token).Rows
                            .Where(x => wanted.Contains((x.Container, x.Name, x.Type, x.PathID)))
                            .ToList();
                        session.Exports.ExportAssets(folder, rows, ExportType.Convert, token, openAfterExport: i == files.Count - 1);
                    }
                    manager.Clear();
                }
            }, token).ContinueWith(t => { if (t.IsFaulted) Logger.Error("Export failed", t.Exception); });
        }

        [RelayCommand]
        private async Task RelocateSource()
        {
            var folder = await Shell.Dialogs.PickFolderAsync("Select your new folder");
            if (folder == null)
                return;
            var view = Rows;
            var missing = await Task.Run(() =>
            {
                var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                    .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
                var count = 0;
                foreach (var entry in view)
                {
                    if (files.TryGetValue(Path.GetFileName(entry.Source), out var newPath))
                        entry.Source = newPath;
                    else
                        count++;
                }
                return count;
            });
            Rows = new IndexedList<AssetEntry>(view.Source, view.Indices);
            Logger.Info($"Relocated sources folder ! Unmoved assets because of missing file : {missing}.");
        }
    }
}
