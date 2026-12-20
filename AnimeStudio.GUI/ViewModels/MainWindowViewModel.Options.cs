using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Services;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Tasks;
using AnimeStudio.GUI.Core.Theming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class LoggerEventOption : ObservableObject
    {
        public LoggerEvent Event { get; init; }
        public string Name => Event.ToString();
        [ObservableProperty] private bool isChecked;
    }

    public sealed record MapEntry(string Value, bool IsSelected)
    {
        public string Display => string.IsNullOrEmpty(Value) ? "None" : MapsService.DisplayName(Value);
    }

    public sealed record AiVersion(string Version, string Display);

    // _ marks the access key in a menu header
    public sealed record ThemeEntry(string Id, string Name, bool IsSelected)
    {
        public string Header => Name.Replace("_", "__");
    }

    public sealed record RecentEntry(RecentLoad Load, string Game)
    {
        // the last one clears the list
        public string Header => Load == null ? "Clear this list" : $"{Load.Path}  ({Game})".Replace("_", "__");
    }

    public partial class MainWindowViewModel
    {
        public ObservableCollection<LoggerEventOption> LoggerEvents { get; } = new();
        public ObservableCollection<MapEntry> CabMaps { get; } = new();
        public ObservableCollection<ThemeEntry> Themes { get; } = new();
        public ObservableCollection<AiVersion> AiVersions { get; } = new();


        public bool IsWindows => OperatingSystem.IsWindows();

        private void InitializeOptions()
        {
            LoggerEvents.Clear();
            foreach (var loggerEvent in Enum.GetValues<LoggerEvent>()[1..^1])
            {
                var option = new LoggerEventOption { Event = loggerEvent, IsChecked = Settings.LoggerEvents.HasFlag(loggerEvent) };
                option.PropertyChanged += (_, _) =>
                {
                    Settings.LoggerEvents = option.IsChecked ? Settings.LoggerEvents | option.Event : Settings.LoggerEvents & ~option.Event;
                    Logger.Flags = Settings.LoggerEvents;
                    Session.SaveSettings();
                };
                LoggerEvents.Add(option);
            }
        }

        private void Set(Action apply, Action changed = null)
        {
            apply();
            Session.SaveSettings();
            changed?.Invoke();
        }

        public async Task RefreshAssetListAsync()
        {
            if (Session.AssetsManager.assetsFileList.Count == 0)
                return;
            await RunTaskAsync(TaskKind.AssetList, "Updating the asset list", async task =>
            {
                if (await Session.RebuildRowsAsync(task.Token))
                    AssetList.OnRowsChanged();
            });
        }

        public bool DisplayAll { get => Settings.DisplayAll; set => Set(() => Settings.DisplayAll = value, () => RefreshAssetListAsync().Forget()); }
        public bool EnablePreview { get => Settings.EnablePreview; set => Set(() => Settings.EnablePreview = value, Preview.Refresh); }
        public bool DisplayInfo { get => Settings.DisplayInfo; set => Set(() => Settings.DisplayInfo = value, Preview.UpdateInfo); }
        public bool EnableModelPreview { get => Settings.EnableModelPreview; set => Set(() => Settings.EnableModelPreview = value, Preview.Refresh); }
        public bool ModelsOnly { get => Settings.ModelsOnly; set => Set(() => Settings.ModelsOnly = value, () => AssetList.ApplyQueryAsync().Forget()); }
        public bool ResolveDependencies { get => Settings.ResolveDependencies; set => Set(() => Settings.ResolveDependencies = value, Session.ApplySettings); }
        public bool FindGameAssemblies { get => Settings.FindGameAssemblies; set => Set(() => Settings.FindGameAssemblies = value); }
        public bool AllowDuplicates { get => Settings.AllowDuplicates; set => Set(() => Settings.AllowDuplicates = value); }
        public bool UseBundleContainerName { get => Settings.UseBundleContainerName; set => Set(() => Settings.UseBundleContainerName = value, () => RefreshAssetListAsync().Forget()); }
        public bool SkipContainer { get => Settings.SkipContainer; set => Set(() => Settings.SkipContainer = value, () => RefreshAssetListAsync().Forget()); }
        public bool AutoSaveState { get => Settings.AutoSaveState; set => Set(() => Settings.AutoSaveState = value); }

        public bool CloseSaveAsk { get => Settings.CloseSave == CloseSaveMode.Ask; set { if (value) SetCloseSave(CloseSaveMode.Ask); } }
        public bool CloseSaveAlways { get => Settings.CloseSave == CloseSaveMode.Always; set { if (value) SetCloseSave(CloseSaveMode.Always); } }
        public bool CloseSaveNever { get => Settings.CloseSave == CloseSaveMode.Never; set { if (value) SetCloseSave(CloseSaveMode.Never); } }

        private void SetCloseSave(CloseSaveMode mode)
        {
            Set(() => Settings.CloseSave = mode);
            OnPropertyChanged(nameof(CloseSaveAsk));
            OnPropertyChanged(nameof(CloseSaveAlways));
            OnPropertyChanged(nameof(CloseSaveNever));
        }
        public bool EnableConsole { get => Settings.EnableConsole; set => Set(() => Settings.EnableConsole = value, () => AppLogger.ShowConsole(value)); }
        public bool EnableFileLogging { get => Settings.EnableFileLogging; set => Set(() => Settings.EnableFileLogging = value, () => Logger.FileLogging = value); }
        public bool ShowErrorMessages { get => Settings.ShowErrorMessages; set => Set(() => Settings.ShowErrorMessages = value); }

        public bool MemoryRam { get => Settings.MemoryStrategy == MemoryStrategy.Ram; set { if (value) SetMemoryStrategy(MemoryStrategy.Ram); } }
        public bool MemoryBalanced { get => Settings.MemoryStrategy == MemoryStrategy.Balanced; set { if (value) SetMemoryStrategy(MemoryStrategy.Balanced); } }
        public bool MemoryDisk { get => Settings.MemoryStrategy == MemoryStrategy.Disk; set { if (value) SetMemoryStrategy(MemoryStrategy.Disk); } }

        private void SetMemoryStrategy(MemoryStrategy strategy)
        {
            Set(() => Settings.MemoryStrategy = strategy, Session.ApplySettings);
            OnPropertyChanged(nameof(MemoryRam));
            OnPropertyChanged(nameof(MemoryBalanced));
            OnPropertyChanged(nameof(MemoryDisk));
            Logger.Info($"Memory usage set to {strategy} and saved, cache folder {MemoryPolicy.CacheDirectory}");
            if (Session.AssetsManager.assetsFileList.Count > 0)
                Session.Status.SetStatus($"Memory usage set to {strategy}, it fully applies to the next load");
        }

        [RelayCommand]
        private void OpenCacheFolder() => StudioSession.OpenCacheDirectory();

        [RelayCommand]
        private void SelectTheme(ThemeEntry entry)
        {
            Set(() => Settings.Theme = entry.Id, () => ThemeManager.Apply(entry.Id));
            RefreshThemes();
        }

        [RelayCommand]
        private void OpenThemesFolder()
        {
            try
            {
                ThemeManager.EnsureFolder();
                Shell.OpenFolder(ThemeManager.ThemesDirectory);
            }
            catch (Exception e)
            {
                Logger.Error($"Unable to open the themes folder {ThemeManager.ThemesDirectory}: {e.Message}");
            }
        }

        [RelayCommand]
        private void ReloadThemes()
        {
            ThemeManager.Load();
            ThemeManager.Apply(Settings.Theme);
            RefreshThemes();
            Session.Status.SetStatus($"{ThemeManager.Themes.Count} themes loaded from {ThemeManager.ThemesDirectory}");
        }

        private void RefreshThemes()
        {
            var system = ThemeManager.Find(Settings.Theme) == null;
            Themes.Clear();
            Themes.Add(new ThemeEntry(ThemeManager.SystemId, "System", system));
            foreach (var theme in ThemeManager.Themes)
                Themes.Add(new ThemeEntry(theme.Id, theme.Name, !system && string.Equals(theme.Id, Settings.Theme, StringComparison.OrdinalIgnoreCase)));
        }

        [RelayCommand]
        private void ClearConsole()
        {
            if (Settings.EnableConsole)
                Console.Clear();
        }

        #region Maps
        public bool BuildCabMap { get => Settings.BuildCabMap; set => Set(() => Settings.BuildCabMap = value); }
        public bool AssetMapMessagePack { get => Settings.AssetMapType.HasFlag(ExportListType.MessagePack); set => SetMapType(ExportListType.MessagePack, value); }
        public bool AssetMapXml { get => Settings.AssetMapType.HasFlag(ExportListType.XML); set => SetMapType(ExportListType.XML, value); }
        public bool AssetMapJson { get => Settings.AssetMapType.HasFlag(ExportListType.JSON); set => SetMapType(ExportListType.JSON, value); }

        private void SetMapType(ExportListType type, bool value)
            => Set(() => Settings.AssetMapType = value ? Settings.AssetMapType | type : Settings.AssetMapType & ~type);

        public void RefreshCabMaps()
        {
            var selected = Settings.SelectedCABMap;
            CabMaps.Clear();
            CabMaps.Add(new MapEntry(string.Empty, string.IsNullOrEmpty(selected)));
            foreach (var map in Session.Maps.GetKnownCABMaps())
                CabMaps.Add(new MapEntry(map, string.Equals(map, selected, StringComparison.OrdinalIgnoreCase)));
        }

        [RelayCommand]
        private async Task SelectCabMap(MapEntry entry)
        {
            if (entry.IsSelected && (CabMap.IsLoaded || string.IsNullOrEmpty(entry.Value)))
                return;
            if (!await RunTaskAsync(TaskKind.Unload, "Unloading for the new CAB map", _ => ResetViewAsync()))
                return;
            if (string.IsNullOrEmpty(entry.Value))
            {
                CabMap.Clear();
                Settings.SelectedCABMap = string.Empty;
                Session.SaveSettings();
                return;
            }
            await RunTaskAsync(TaskKind.CabMap, $"Loading CAB map {MapsService.DisplayName(entry.Value)}", task => Session.Maps.LoadCABMapAsync(entry.Value, task.Token));
        }

        [RelayCommand]
        private async Task LoadCabMapFile()
        {
            var files = await Dialogs.PickFilesAsync("Load CAB map", false, MapsService.MapsDirectory, new FileFilter("CABMap File", "*.bin"));
            if (files == null)
                return;
            await RunTaskAsync(TaskKind.CabMap, $"Loading CAB map {Path.GetFileNameWithoutExtension(files[0])}", task => Session.Maps.LoadCABMapAsync(files[0], task.Token));
        }

        [RelayCommand]
        private async Task DeleteCabMap()
        {
            var selected = Settings.SelectedCABMap;
            if (string.IsNullOrEmpty(selected))
                return;
            if (await Dialogs.ConfirmDeleteAsync("Warning", $"{MapsService.DisplayName(selected)} will be deleted, this can't be undone, continue ?"))
                Session.Maps.DeleteCABMap(selected);
        }

        [RelayCommand]
        private void OpenMapsFolder() => MapsService.OpenMapsDirectory();

        [RelayCommand]
        private async Task BuildMaps()
        {
            var assetTypes = Settings.AssetMapType;
            var assetMap = assetTypes != ExportListType.None;
            if (!Settings.BuildCabMap && !assetMap)
            {
                await Dialogs.ShowMessageAsync("Build maps", "Select at least one output in Maps > Outputs.");
                return;
            }
            var gameFolder = await Dialogs.PickFolderAsync("Select Game Folder", openDirectory);
            if (gameFolder == null)
                return;

            Directory.CreateDirectory(MapsService.MapsDirectory);
            var file = await Dialogs.PickSaveFileAsync("Select the name and location of the maps", Session.Game?.Name ?? "map",
                Settings.BuildCabMap ? MapsService.MapsDirectory : saveDirectory, false, new FileFilter("Map files", "*.bin", "*.map", "*.xml", "*.json"));
            if (file == null)
                return;

            var output = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file));
            var error = MapsService.ValidateName(Path.GetFileName(output));
            if (error != null)
            {
                Logger.Warning(error);
                return;
            }
            var existing = new[]
            {
                (Settings.BuildCabMap, ".bin"), (AssetMapMessagePack, ".map"), (AssetMapXml, ".xml"), (AssetMapJson, ".json"),
            }.Where(x => x.Item1 && File.Exists(output + x.Item2)).Select(x => Path.GetFileName(output) + x.Item2).ToList();
            if (existing.Count > 0 && !await Dialogs.ConfirmAsync("Warning", $"{string.Join(", ", existing)} already exist, replace them ?"))
                return;

            var buildCab = Settings.BuildCabMap;
            await RunTaskAsync(TaskKind.BuildMaps, $"Building maps {Path.GetFileName(output)}",
                task => Session.Maps.BuildAsync(gameFolder, output, buildCab, assetTypes, assetMap, task.Token));
        }
        #endregion

        #region Asset Index
        // original paths of the hashed containers of GI, from github.com/14eyes/gi-asset-indexes
        public async void RefreshAiVersions()
        {
            AiVersions.Clear();
            AiVersions.Add(new AiVersion(null, "Fetching versions from GitHub..."));
            bool ok;
            try
            {
                ok = await AIVersionManager.FetchVersions();
            }
            catch (Exception e)
            {
                Logger.Warning($"Could not fetch asset index versions: {e.Message}");
                ok = false;
            }
            AiVersions.Clear();
            if (!ok)
            {
                AiVersions.Add(new AiVersion(null, "Could not reach GitHub, see the Log"));
                return;
            }
            foreach (var (version, _, cached) in AIVersionManager.GetVersions())
                AiVersions.Add(new AiVersion(version, version + (cached ? " (cached)" : "")));
        }

        [RelayCommand]
        private async Task LoadAiVersion(AiVersion version)
        {
            if (version.Version == null || !CanLoadAssetIndex())
                return;
            await RunTaskAsync(TaskKind.AssetIndex, $"Loading asset index v{version.Version}", async task =>
            {
                Session.Status.SetStatus("Downloading the asset index from GitHub...");
                var path = await AIVersionManager.FetchAI(version.Version, task.Token);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    Session.Status.SetStatus($"Could not get asset index v{version.Version}, see the Log");
                    return;
                }
                await ApplyAssetIndex(path, $"v{version.Version}");
            });
        }

        [RelayCommand]
        private async Task LoadAiFile()
        {
            if (!CanLoadAssetIndex())
                return;
            var files = await Dialogs.PickFilesAsync("Load Asset Index", false, null, new FileFilter("Asset Index JSON File", "*.json"));
            if (files == null)
                return;
            await RunTaskAsync(TaskKind.AssetIndex, $"Loading asset index {Path.GetFileName(files[0])}", _ => ApplyAssetIndex(files[0], Path.GetFileName(files[0])));
        }

        private bool CanLoadAssetIndex()
        {
            if (!Settings.SkipContainer)
                return true;
            Session.Status.SetStatus("Skip container recovery is enabled in Options > Asset loading, the asset index would not be used");
            return false;
        }

        private async Task ApplyAssetIndex(string path, string name)
        {
            Session.Status.SetStatus("Reading the asset index...");
            var updated = await Session.LoadAssetIndexAsync(path);
            AssetList.RefreshVisible();
            if (updated > 0)
                await AutoSaveStateAsync();
            var total = Session.Catalog.Rows.Count;
            Session.Status.SetStatus(total == 0
                ? $"Asset index {name} loaded, it names the containers of Genshin Impact files when they are loaded"
                : $"Asset index {name} loaded, {updated} of {total} assets got their container path");
        }
        #endregion
    }
}
