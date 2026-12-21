using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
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
    public sealed record MapEntry(string Value, bool IsSelected)
    {
        public string Display => string.IsNullOrEmpty(Value) ? "None" : MapsService.DisplayName(Value);
    }

    public sealed record RecentEntry(RecentLoad Load, string Game)
    {
        // the last one clears the list, _ marks the access key in a menu header
        public string Header => Load == null ? "Clear this list" : $"{Load.Path}  ({Game})".Replace("_", "__");
    }

    public partial class MainWindowViewModel
    {
        public ObservableCollection<MapEntry> CabMaps { get; } = new();

        private void Set(Action apply, [CallerMemberName] string name = null)
        {
            apply();
            Session.SaveSettings();
            OnPropertyChanged(name);
        }

        private void SetShared(Action apply, [CallerMemberName] string name = null)
        {
            apply();
            SettingsPanel.Sync(name);
            OnSettingsChanged(new[] { name });
        }

        internal bool OnSettingsChanged(IReadOnlyCollection<string> names)
        {
            bool Has(params string[] any) => any.Any(names.Contains);

            if (Has(nameof(StudioSettings.UnityCNKeys)))
            {
                SettingsPanel.UnityCNKeys.Apply();
                Game.Refresh();
            }
            var saved = Session.SaveSettings();
            Session.ApplySettings();
            Logger.Flags = Settings.LoggerEvents;
            Logger.FileLogging = Settings.EnableFileLogging;
            if (Has(nameof(StudioSettings.EnableConsole)))
                AppLogger.ShowConsole(Settings.EnableConsole);
            if (Has(nameof(StudioSettings.MemoryStrategy)))
                Logger.Info($"Memory usage set to {Settings.MemoryStrategy}, cache folder {MemoryPolicy.CacheDirectory}");
            if (Has(nameof(StudioSettings.Theme)))
                ThemeManager.Apply(Settings.Theme);
            if (Has(nameof(StudioSettings.FloatingPanelsOnTop)))
                Factory.SetFloatingOnTop(Settings.FloatingPanelsOnTop);

            foreach (var name in names)
                OnPropertyChanged(name);
            if (Has(nameof(StudioSettings.EnablePreview), nameof(StudioSettings.EnableModelPreview)))
                Preview.Refresh();
            if (Has(nameof(StudioSettings.DisplayInfo)))
                Preview.UpdateInfo();
            if (Has(nameof(StudioSettings.Types), nameof(StudioSettings.DisplayAll), nameof(StudioSettings.UseBundleContainerName), nameof(StudioSettings.SkipContainer)))
                RefreshAssetListAsync().Forget();
            else if (Has(nameof(StudioSettings.ModelsOnly)))
                AssetList.ApplyQueryAsync().Forget();
            return saved;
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

        public bool DisplayAll { get => Settings.DisplayAll; set => SetShared(() => Settings.DisplayAll = value); }
        public bool EnablePreview { get => Settings.EnablePreview; set => SetShared(() => Settings.EnablePreview = value); }
        public bool DisplayInfo { get => Settings.DisplayInfo; set => SetShared(() => Settings.DisplayInfo = value); }
        public bool EnableModelPreview { get => Settings.EnableModelPreview; set => SetShared(() => Settings.EnableModelPreview = value); }
        public bool ModelsOnly { get => Settings.ModelsOnly; set => SetShared(() => Settings.ModelsOnly = value); }
        public bool EnableConsole => Settings.EnableConsole;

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
                await Dialogs.ShowMessageAsync("Build maps", "No output is selected, there is nothing to build.");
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
            if (existing.Count > 0 && !await Dialogs.ConfirmAsync("Warning", $"{string.Join(", ", existing)} already {(existing.Count == 1 ? "exists, replace it" : "exist, replace them")} ?"))
                return;

            var buildCab = Settings.BuildCabMap;
            await RunTaskAsync(TaskKind.BuildMaps, $"Building maps {Path.GetFileName(output)}",
                task => Session.Maps.BuildAsync(gameFolder, output, buildCab, assetTypes, assetMap, task.Token));
        }
        #endregion
    }
}
