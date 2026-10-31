using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Avalonia.Services;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Tasks;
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
            if (paths.Length == 1 && paths[0].EndsWith(SessionState.Extension, System.StringComparison.OrdinalIgnoreCase) && File.Exists(paths[0]))
            {
                await LoadStateFileAsync(paths[0]);
                return;
            }

            var name = paths.Length == 1 ? Path.GetFileName(paths[0].TrimEnd('/', '\\')) : $"{paths.Length} files";
            // before it is queued, so nothing is cancelled if the user says no
            long totalSize = 0;
            await RunTaskAsync(TaskKind.Measure, $"Measuring {name}", async task =>
            {
                Session.Status.SetStatus("Computing load size...");
                totalSize = await StudioSession.GetTotalSizeAsync(paths, task.Token);
            });
            var warning = StudioSession.CheckMemory(totalSize, Settings.MemoryStrategy);
            if (warning != null && !await Dialogs.ConfirmAsync("Warning", warning))
            {
                Session.Status.SetStatus("Loading cancelled");
                return;
            }

            await RunTaskAsync(TaskKind.Load, $"Loading {name}", async task =>
            {
                var load = Session.LoadAsync(paths, filter, task.Token);
                ClearViews();
                ShowLoaded(await load);
                if (!task.IsCancellationRequested)
                    await SaveLastStateAsync();
            });
        }

        private void ShowLoaded(LoadResult result)
        {
            Title = result.Title != null ? $"{BaseTitle} - {result.Title}" : BaseTitle;
            AssetList.OnCatalogChanged();
            SceneHierarchy.OnCatalogChanged();
            NameHierarchy.OnCatalogChanged();
            AssetClasses.OnCatalogChanged();
            Session.Status.SetStatus(result.Summary);
        }

        #region Saved state
        [RelayCommand]
        private async Task SaveState()
        {
            if (Session.CannotSaveStateReason() is { } reason)
            {
                await Dialogs.ShowMessageAsync("Save state", reason);
                return;
            }
            var path = await Dialogs.PickSaveFileAsync("Save state", "state" + SessionState.Extension, saveDirectory,
                new FileFilter("AnimeStudio state", "*" + SessionState.Extension));
            if (path == null)
                return;
            await RunTaskAsync(TaskKind.SaveState, $"Saving state to {Path.GetFileName(path)}", async _ =>
            {
                try
                {
                    await Session.SaveStateAsync(path);
                    Session.Status.SetStatus($"State saved to {path}");
                }
                catch (System.Exception e)
                {
                    Logger.Error("Unable to save the state", e);
                    Session.Status.SetStatus("Unable to save the state, see the Log");
                }
            });
        }

        [RelayCommand]
        private async Task LoadState()
        {
            var files = await Dialogs.PickFilesAsync("Load state", false, saveDirectory, new FileFilter("AnimeStudio state", "*" + SessionState.Extension));
            if (files != null)
                await LoadStateFileAsync(files[0]);
        }

        public async Task LoadStateFileAsync(string path, bool quiet = false)
        {
            await RunTaskAsync(TaskKind.RestoreState, $"Restoring {Path.GetFileName(path)}", async task =>
            {
                Session.Status.SetStatus("Reading the state...");
                SessionState.Header header;
                try
                {
                    header = await StudioSession.ReadStateAsync(path);
                }
                catch (System.Exception e) when (e is InvalidDataException or IOException or System.UnauthorizedAccessException)
                {
                    Session.Status.SetStatus(quiet ? "The last session could not be restored, see the Log" : "The state could not be restored");
                    if (quiet)
                        Logger.Warning($"The last session could not be restored: {e.Message}");
                    else
                        await Dialogs.ShowMessageAsync("Load state", e.Message);
                    return;
                }

                var restore = Session.RestoreStateAsync(path, header, task.Token);
                ClearViews();
                ShowLoaded(await restore);
                Game.Refresh();
            });
        }

        private async Task SaveLastStateAsync()
        {
            if (!Settings.RestoreLastState || Session.CannotSaveStateReason() != null)
                return;
            var summary = Session.Status.Status;
            Session.Status.SetStatus("Saving the session for the next start...");
            try
            {
                await Session.SaveStateAsync(StudioSession.LastStatePath);
            }
            catch (System.Exception e)
            {
                Logger.Warning($"Unable to save the session for the next start: {e.Message}");
            }
            Session.Status.SetStatus(summary);
        }

        private static void DeleteLastState()
        {
            try
            {
                File.Delete(StudioSession.LastStatePath);
            }
            catch (System.Exception e) when (e is IOException or System.UnauthorizedAccessException)
            {
                Logger.Warning($"Unable to delete the saved session: {e.Message}");
            }
        }

        public async Task OnOpenedAsync()
        {
            if (Settings.RestoreLastState && File.Exists(StudioSession.LastStatePath))
                await LoadStateFileAsync(StudioSession.LastStatePath, quiet: true);
        }
        #endregion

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
            await RunTaskAsync(TaskKind.Reset, "Resetting", async _ =>
            {
                await ResetViewAsync();
                AssetsHelper.Clear();
                AssetBrowser.Clear();
                DeleteLastState();
            });
            Session.Status.SetStatus("Reset successfully !!");
        }

        [RelayCommand]
        private void Abort()
        {
            Tasks.Queue.CancelAll();
            Session.Abort();
        }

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
            await RunTaskAsync(TaskKind.Extract, $"Extracting {(files.Length == 1 ? Path.GetFileName(files[0]) : $"{files.Length} files")}",
                async task => count = await Session.ExtractAsync(files, null, savePath, task.Token));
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
            await RunTaskAsync(TaskKind.Extract, $"Extracting {Path.GetFileName(folder.TrimEnd('/', '\\'))}",
                async task => count = await Session.ExtractAsync(null, folder, savePath, task.Token));
            Session.Status.SetStatus($"Finished extracting {count} files.");
        }

        public Task OnGameChangedAsync() => RunTaskAsync(TaskKind.Unload, "Unloading for the new game", _ => ResetViewAsync());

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
