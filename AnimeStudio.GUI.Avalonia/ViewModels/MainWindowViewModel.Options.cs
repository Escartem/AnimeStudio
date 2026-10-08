using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Avalonia.Services;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.Avalonia.ViewModels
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

    public partial class MainWindowViewModel
    {
        public ObservableCollection<LoggerEventOption> LoggerEvents { get; } = new();
        public ObservableCollection<MapEntry> CabMaps { get; } = new();
        public ObservableCollection<AiVersion> AiVersions { get; } = new();

        [ObservableProperty] private bool isMapsBusy;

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

        // Called after the export options were applied or reset.
        public void OnSettingsReplaced()
        {
            Session.Initialize();
            Session.Status.ShowErrorMessages = false;
            InitializeOptions();
            App.ApplyTheme(Settings.Theme);
            AppLogger.ShowConsole(Settings.EnableConsole);
            foreach (var name in new[] { nameof(DisplayAll), nameof(EnablePreview), nameof(DisplayInfo), nameof(EnableModelPreview), nameof(ModelsOnly),
                nameof(ResolveDependencies), nameof(AllowDuplicates), nameof(UseBundleContainerName), nameof(SkipContainer), nameof(EnableConsole),
                nameof(EnableFileLogging), nameof(ShowErrorMessages), nameof(ThemeSystem), nameof(ThemeDark), nameof(ThemeLight),
                nameof(BuildCabMap), nameof(AssetMapMessagePack), nameof(AssetMapXml), nameof(AssetMapJson) })
            {
                OnPropertyChanged(name);
            }
            Preview.Refresh();
        }

        private void Set(Action apply, Action changed = null)
        {
            apply();
            Session.SaveSettings();
            changed?.Invoke();
        }

        public bool DisplayAll { get => Settings.DisplayAll; set => Set(() => Settings.DisplayAll = value); }
        public bool EnablePreview { get => Settings.EnablePreview; set => Set(() => Settings.EnablePreview = value, Preview.Refresh); }
        public bool DisplayInfo { get => Settings.DisplayInfo; set => Set(() => Settings.DisplayInfo = value, Preview.UpdateInfo); }
        public bool EnableModelPreview { get => Settings.EnableModelPreview; set => Set(() => Settings.EnableModelPreview = value); }
        public bool ModelsOnly { get => Settings.ModelsOnly; set => Set(() => Settings.ModelsOnly = value, () => _ = AssetList.ApplyQueryAsync()); }
        public bool ResolveDependencies { get => Settings.ResolveDependencies; set => Set(() => Settings.ResolveDependencies = value, Session.ApplySettings); }
        public bool AllowDuplicates { get => Settings.AllowDuplicates; set => Set(() => Settings.AllowDuplicates = value); }
        public bool UseBundleContainerName { get => Settings.UseBundleContainerName; set => Set(() => Settings.UseBundleContainerName = value); }
        public bool SkipContainer { get => Settings.SkipContainer; set => Set(() => Settings.SkipContainer = value); }
        public bool EnableConsole { get => Settings.EnableConsole; set => Set(() => Settings.EnableConsole = value, () => AppLogger.ShowConsole(value)); }
        public bool EnableFileLogging { get => Settings.EnableFileLogging; set => Set(() => Settings.EnableFileLogging = value, () => Logger.FileLogging = value); }
        public bool ShowErrorMessages { get => Settings.ShowErrorMessages; set => Set(() => Settings.ShowErrorMessages = value); }

        public bool ThemeSystem { get => Settings.Theme == GuiColorTheme.System; set { if (value) SetTheme(GuiColorTheme.System); } }
        public bool ThemeDark { get => Settings.Theme == GuiColorTheme.Dark; set { if (value) SetTheme(GuiColorTheme.Dark); } }
        public bool ThemeLight { get => Settings.Theme == GuiColorTheme.Light; set { if (value) SetTheme(GuiColorTheme.Light); } }

        private void SetTheme(GuiColorTheme theme)
        {
            Set(() => Settings.Theme = theme, () => App.ApplyTheme(theme));
            OnPropertyChanged(nameof(ThemeSystem));
            OnPropertyChanged(nameof(ThemeDark));
            OnPropertyChanged(nameof(ThemeLight));
        }

        [RelayCommand]
        private void ClearConsole()
        {
            if (Settings.EnableConsole)
                Console.Clear();
        }

        public void ResetFromBrowser() => ResetView();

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
            ResetView();
            if (string.IsNullOrEmpty(entry.Value))
            {
                AssetsHelper.Clear();
                Settings.SelectedCABMap = string.Empty;
                Session.SaveSettings();
                return;
            }
            IsMapsBusy = true;
            try
            {
                await Session.Maps.LoadCABMapAsync(entry.Value);
            }
            finally
            {
                IsMapsBusy = false;
            }
        }

        [RelayCommand]
        private async Task LoadCabMapFile()
        {
            var files = await Dialogs.PickFilesAsync("Load CAB map", false, MapsService.MapsDirectory, new FileFilter("CABMap File", "*.bin"));
            if (files == null)
                return;
            IsMapsBusy = true;
            try
            {
                await Session.Maps.LoadCABMapAsync(files[0]);
            }
            finally
            {
                IsMapsBusy = false;
            }
        }

        [RelayCommand]
        private async Task DeleteCabMap()
        {
            var selected = Settings.SelectedCABMap;
            if (string.IsNullOrEmpty(selected))
                return;
            if (await Dialogs.ConfirmAsync("Warning", $"{MapsService.DisplayName(selected)} will be deleted, this can't be undone, continue ?"))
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
                Settings.BuildCabMap ? MapsService.MapsDirectory : saveDirectory, new FileFilter("Map files", "*.bin", "*.map", "*.xml", "*.json"));
            if (file == null)
                return;

            var output = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file));
            var error = MapsService.ValidateName(Path.GetFileName(output));
            if (error != null)
            {
                Logger.Warning(error);
                return;
            }
            if (Settings.BuildCabMap && File.Exists(output + ".bin")
                && !await Dialogs.ConfirmAsync("Warning", "Map already exist, Do you want to override it ?"))
            {
                return;
            }

            IsMapsBusy = true;
            try
            {
                await Session.Maps.BuildAsync(gameFolder, output, Settings.BuildCabMap, assetTypes, assetMap);
            }
            finally
            {
                IsMapsBusy = false;
            }
        }
        #endregion

        #region Asset Index
        public async void RefreshAiVersions()
        {
            if (!await AIVersionManager.FetchVersions())
                return;
            AiVersions.Clear();
            foreach (var (version, cached) in AIVersionManager.GetVersions())
                AiVersions.Add(new AiVersion(version, version + (cached ? " (cached)" : "")));
        }

        [RelayCommand]
        private async Task LoadAiVersion(AiVersion version)
        {
            if (Settings.SkipContainer)
            {
                Logger.Info("Skip container is enabled, aborting...");
                return;
            }
            Logger.Info($"Loading AI v{version.Version}");
            var path = await AIVersionManager.FetchAI(version.Version);
            await Session.LoadAssetIndexAsync(path);
            AssetList.RefreshVisible();
        }

        [RelayCommand]
        private async Task LoadAiFile()
        {
            if (Settings.SkipContainer)
            {
                Logger.Info("Skip container is enabled, aborting...");
                return;
            }
            var files = await Dialogs.PickFilesAsync("Load Asset Index", false, null, new FileFilter("Asset Index JSON File", "*.json"));
            if (files == null)
                return;
            Logger.Info("Loading AI...");
            await Session.LoadAssetIndexAsync(files[0]);
            AssetList.RefreshVisible();
        }
        #endregion
    }
}
