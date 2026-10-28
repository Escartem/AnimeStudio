using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Avalonia.Services;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static AnimeStudio.AssetsManager;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class MainWindowViewModel
    {
        private string openDirectory;
        private string saveDirectory;

        [ObservableProperty] private string unityVersion = string.Empty;

        partial void OnUnityVersionChanged(string value) => Session.UnityVersion = value;

        [RelayCommand]
        private async Task LoadFile()
        {
            var files = await Dialogs.PickFilesAsync("Load file", true, openDirectory);
            if (files == null)
                return;
            openDirectory = Path.GetDirectoryName(files[0]);
            await LoadPathsAsync(null, files);
        }

        [RelayCommand]
        private async Task LoadFolder()
        {
            var folder = await Dialogs.PickFolderAsync("Load folder", openDirectory);
            if (folder == null)
                return;
            openDirectory = folder;
            await LoadPathsAsync(null, folder);
        }

        public async Task LoadPathsAsync(List<AssetFilterDataItem> filter, params string[] paths)
        {
            Session.Status.SetStatus("Computing load size...");
            var totalSize = await StudioSession.GetTotalSizeAsync(paths);
            var warning = StudioSession.CheckMemory(totalSize, Settings.MemoryStrategy);
            if (warning != null && !await Dialogs.ConfirmAsync("Warning", warning))
            {
                Session.Status.SetStatus("Loading cancelled");
                return;
            }

            await RunBusyAsync(paths.Length == 1 ? $"Loading {Path.GetFileName(paths[0].TrimEnd('/', '\\'))}" : $"Loading {paths.Length} files", async () =>
            {
                var load = Session.LoadAsync(paths, filter);
                ClearViews();
                var result = await load;
                Title = result.Title != null ? $"{BaseTitle} - {result.Title}" : BaseTitle;
                AssetList.OnCatalogChanged();
                SceneHierarchy.OnCatalogChanged();
                NameHierarchy.OnCatalogChanged();
                AssetClasses.OnCatalogChanged();
                Session.Status.SetStatus(result.Summary);
            });
        }

        private void ClearViews()
        {
            Title = BaseTitle;
            AssetList.OnCatalogChanged();
            SceneHierarchy.OnCatalogChanged();
            NameHierarchy.OnCatalogChanged();
            AssetClasses.OnCatalogChanged();
            Preview.Clear();
            Dump.Clear();
        }

        public async Task ResetViewAsync()
        {
            var reset = Session.ResetAsync();
            ClearViews();
            await reset;
        }

        [RelayCommand]
        private async Task Reset()
        {
            await RunBusyAsync("Resetting", async () =>
            {
                await ResetViewAsync();
                AssetsHelper.Clear();
                AssetBrowser.Clear();
            });
            Session.Status.SetStatus("Reset successfully !!");
        }

        [RelayCommand]
        private void Abort() => Session.Abort();

        [RelayCommand]
        private async Task ExtractFile()
        {
            var files = await Dialogs.PickFilesAsync("Extract file", true, openDirectory);
            if (files == null)
                return;
            var savePath = await Dialogs.PickFolderAsync("Select the save folder", saveDirectory);
            if (savePath == null)
                return;
            var count = 0;
            await RunBusyAsync("Extracting files", async () => count = await Session.ExtractAsync(files, null, savePath));
            Session.Status.SetStatus($"Finished extracting {count} files.");
        }

        [RelayCommand]
        private async Task ExtractFolder()
        {
            var folder = await Dialogs.PickFolderAsync("Extract folder", openDirectory);
            if (folder == null)
                return;
            var savePath = await Dialogs.PickFolderAsync("Select the save folder", saveDirectory);
            if (savePath == null)
                return;
            var count = 0;
            await RunBusyAsync("Extracting folder", async () => count = await Session.ExtractAsync(null, folder, savePath));
            Session.Status.SetStatus($"Finished extracting {count} files.");
        }

        public Task OnGameChangedAsync() => RunBusyAsync("Resetting", ResetViewAsync);

        public async void GoToSceneHierarchy(AssetRow row)
        {
            if (row == null || row.SceneNode < 0)
            {
                await Dialogs.ShowMessageAsync("Warning", "Asset does not exist in hierarchy !");
                return;
            }
            Factory.Show(ToolIds.SceneHierarchy);
            SceneHierarchy.Select(row.SceneNode);
        }

        public void RevealFile(string path) => Shell.RevealFile(path);

        private async Task<string> PickSaveFolderAsync()
        {
            var folder = await Dialogs.PickFolderAsync("Select the save folder", saveDirectory);
            if (folder != null)
                saveDirectory = folder;
            return folder;
        }

        // Called from worker threads.
        private string RequestAssemblyFolder()
        {
            return global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => Dialogs.PickFolderAsync("Select Assembly Folder", openDirectory)).GetAwaiter().GetResult();
        }
    }
}
