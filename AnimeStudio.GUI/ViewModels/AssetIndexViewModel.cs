using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Tasks;
using AnimeStudio.GUI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed record AssetIndexVersion(string Version, double Coverage, bool Downloaded)
    {
        public string CoverageText => $"{Coverage:0.#} %";
        public string DownloadedText => Downloaded ? "Yes" : string.Empty;
    }

    // original paths of the hashed containers of GI, from github.com/14eyes/gi-asset-indexes
    public partial class AssetIndexViewModel : ToolViewModel
    {
        private readonly StudioSession session;

        [ObservableProperty] private IReadOnlyList<AssetIndexVersion> versions = Array.Empty<AssetIndexVersion>();
        [ObservableProperty, NotifyCanExecuteChangedFor(nameof(LoadCommand))] private AssetIndexVersion selected;
        // instead of the list
        [ObservableProperty] private string message;
        [ObservableProperty] private string loaded = "No asset index is loaded";
        [ObservableProperty] private string otherGame;

        public AssetIndexViewModel(StudioSession session) : base(ToolIds.AssetIndex, "Asset Index")
        {
            this.session = session;
        }

        public void OnGameChanged() => OtherGame = session.Game.Hooks.UsesAssetIndex ? null : $"Only Genshin Impact uses it, the selected game is {Shell.Game.ShortName}.";

        // the list is only asked for once the panel is opened
        public void OnOpened()
        {
            if (Versions.Count == 0 && !RefreshCommand.IsRunning)
                RefreshCommand.Execute(null);
        }

        [RelayCommand]
        private async Task Refresh()
        {
            if (Versions.Count == 0)
                Message = "Fetching the versions from GitHub...";
            var ok = false;
            try
            {
                ok = await AIVersionManager.FetchVersions();
            }
            catch (Exception e)
            {
                Logger.Warning($"Could not fetch the asset index versions: {e.Message}");
            }
            if (ok)
                ListVersions();
            else if (Versions.Count > 0)
                ShowNotice("GitHub can't be reached, see the Log");
            Message = Versions.Count == 0 ? "GitHub can't be reached, see the Log" : null;
        }

        private void ListVersions()
        {
            var picked = Selected?.Version;
            Versions = AIVersionManager.GetVersions().Reverse().Select(x => new AssetIndexVersion(x.Version, x.Coverage, x.Downloaded)).ToList();
            Selected = Versions.FirstOrDefault(x => x.Version == picked)
                ?? Versions.FirstOrDefault(x => session.GameVersion is { } version && x.Version.StartsWith(version + ".") && !x.Version.Contains('-'))
                ?? Versions.FirstOrDefault();
        }

        private bool CanLoad() => Selected != null;

        [RelayCommand(CanExecute = nameof(CanLoad))]
        private async Task Load()
        {
            if (Selected is not { Version: var version } || !CanUse())
                return;
            await Shell.RunTaskAsync(TaskKind.AssetIndex, $"Loading asset index {version}", async task =>
            {
                session.Status.SetStatus("Downloading the asset index from GitHub...");
                var path = await AIVersionManager.FetchAI(version, task.Token);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    ShowNotice($"Could not get asset index {version}, see the Log");
                    return;
                }
                await ApplyAsync(path, version);
            });
            if (Versions.Count > 0)
                ListVersions();
        }

        [RelayCommand]
        private async Task LoadFile()
        {
            if (!CanUse())
                return;
            var files = await Shell.Dialogs.PickFilesAsync("Load Asset Index", false, null, new FileFilter("Asset Index JSON File", "*.json"));
            if (files == null)
                return;
            var name = Path.GetFileName(files[0]);
            await Shell.RunTaskAsync(TaskKind.AssetIndex, $"Loading asset index {name}", _ => ApplyAsync(files[0], name));
        }

        private bool CanUse()
        {
            if (!session.Settings.SkipContainer)
                return true;
            ShowNotice("Skip container recovery is on, the asset index would not be used");
            return false;
        }

        private async Task ApplyAsync(string path, string name)
        {
            session.Status.SetStatus("Reading the asset index...");
            Loaded = "No asset index is loaded";
            var updated = await session.LoadAssetIndexAsync(path);
            Loaded = $"Loaded: {name}";
            Shell.AssetList.RefreshVisible();
            if (updated > 0)
                await Shell.OnContainersChangedAsync();
            var total = session.Catalog.Rows.Count;
            session.Status.SetStatus(total == 0
                ? $"Asset index {name} loaded, it names the containers of Genshin Impact files when they are loaded"
                : $"Asset index {name} loaded, {updated} of {total} assets got their container path");
        }
    }
}
