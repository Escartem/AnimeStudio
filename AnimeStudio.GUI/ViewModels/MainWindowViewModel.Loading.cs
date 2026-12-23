using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Services;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class MainWindowViewModel
    {
        private string openDirectory;
        private string saveDirectory;

        [ObservableProperty] private string unityVersion = string.Empty;

        partial void OnUnityVersionChanged(string value) => Session.UnityVersion = value;

        #region Recent
        private const int MaxRecentLoads = 10;

        public ObservableCollection<RecentEntry> RecentLoads { get; } = new();
        public bool HasRecentLoads => RecentLoads.Count > 0;

        public void RefreshRecentLoads()
        {
            RecentLoads.Clear();
            foreach (var recent in Settings.RecentLoads)
                RecentLoads.Add(new RecentEntry(recent, GameManager.GetGame(recent.Game)?.DisplayName ?? recent.Game));
            if (RecentLoads.Count > 0)
                RecentLoads.Add(new RecentEntry(null, null));
            OnPropertyChanged(nameof(HasRecentLoads));
        }

        private void AddRecentLoad(string path)
        {
            var recent = Settings.RecentLoads;
            recent.RemoveAll(x => string.Equals(x.Path, path, System.StringComparison.OrdinalIgnoreCase));
            recent.Insert(0, new RecentLoad(path, Session.Game.Name));
            if (recent.Count > MaxRecentLoads)
                recent.RemoveRange(MaxRecentLoads, recent.Count - MaxRecentLoads);
            Session.SaveSettings();
            RefreshRecentLoads();
        }

        [RelayCommand]
        private async Task OpenRecent(RecentEntry entry)
        {
            if (entry.Load == null)
            {
                Settings.RecentLoads.Clear();
                Session.SaveSettings();
                RefreshRecentLoads();
                return;
            }
            var (path, name) = entry.Load;
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                Session.Status.SetStatus($"{path} doesn't exist anymore");
                Settings.RecentLoads.Remove(entry.Load);
                Session.SaveSettings();
                RefreshRecentLoads();
                return;
            }
            await LoadPathsAsync(null, GameManager.GetGame(name), new[] { path });
        }
        #endregion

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

        public Task LoadPathsAsync(List<AssetFilterDataItem> filter, params string[] paths) => LoadPathsAsync(filter, null, paths);

        public async Task LoadPathsAsync(List<AssetFilterDataItem> filter, Game game, string[] paths)
        {
            if (paths.Length == 1 && paths[0].EndsWith(SessionState.Extension, System.StringComparison.OrdinalIgnoreCase) && File.Exists(paths[0]))
            {
                await LoadStateFileAsync(paths[0]);
                return;
            }

            var picked = paths;
            var name = paths.Length == 1 ? Path.GetFileName(paths[0].TrimEnd('/', '\\')) : $"{paths.Length} files";
            // before it is queued, so nothing is cancelled if the user says no
            long totalSize = 0;
            var measured = await RunTaskAsync(TaskKind.Measure, $"Measuring {name}", async task =>
            {
                Session.Status.SetStatus("Computing load size...");
                paths = await StudioSession.ReadListAsync(paths, task.Token);
                totalSize = await StudioSession.GetTotalSizeAsync(paths, task.Token);
            });
            if (!measured)
                return;
            if (paths.Length == 0)
            {
                Session.Status.SetStatus($"{name} doesn't list any file");
                return;
            }
            var warning = StudioSession.CheckMemory(totalSize, Settings.MemoryStrategy);
            if (warning != null && !await Dialogs.ConfirmAsync("Warning", warning))
            {
                Session.Status.SetStatus("Loading cancelled");
                return;
            }

            await RunTaskAsync(TaskKind.Load, $"Loading {name}", async task =>
            {
                if (game != null && game != Session.Game)
                {
                    Session.SetGame(game);
                    Game.Refresh();
                }
                var load = Session.LoadAsync(paths, filter, task.Token);
                ClearViews();
                var result = await load;
                ShowLoaded(result);
                if (task.IsCancellationRequested)
                    return;
                if (filter == null && picked.Length == 1 && result.AssetCount > 0)
                    AddRecentLoad(Path.GetFullPath(picked[0]));
                await AutoSaveStateAsync();
            });
        }

        private void ShowLoaded(LoadResult result)
        {
            OnPropertyChanged(nameof(AssembliesText));
            foreach (var host in PluginHosts)
                host.OnCatalogChanged();
            Title = result.Title != null ? $"{BaseTitle} - {result.Title}" : BaseTitle;
            AssetList.OnCatalogChanged();
            SceneHierarchy.OnCatalogChanged();
            NameHierarchy.OnCatalogChanged();
            AssetClasses.OnCatalogChanged();
            Session.Status.SetStatus(result.Summary);
        }

        #region Saved state
        private sealed record StateFile(string Path, (long Length, System.DateTime LastWriteUtc)? Info, int LoadId);

        private AssetCatalog savedCatalog;
        private StateFile stateFile;
        private readonly Dictionary<string, string> lastStates = new();

        private StateFile WorkingState => stateFile?.LoadId == Session.LoadId && File.Exists(stateFile.Path) ? stateFile : null;

        private string GameStatePath => Settings.GameStates.GetValueOrDefault(Session.Game.Name);

        private string LastStatePath => GameStatePath ?? lastStates.GetValueOrDefault(Session.Game.Name);

        private string StateFolder => new[] { Path.GetDirectoryName(LastStatePath), Settings.StatesFolder }.FirstOrDefault(Directory.Exists)
            ?? Directory.CreateDirectory(AppPaths.StatesDirectory).FullName;

        [RelayCommand]
        private Task SaveState() => SaveStateAsync(GetStatePathAsync);

        [RelayCommand]
        private Task SaveStateAs() => SaveStateAsync(PickStatePathAsync);

        private async Task SaveStateAsync(System.Func<Task<string>> getPath)
        {
            if (Session.CannotSaveStateReason() is { } reason)
            {
                await Dialogs.ShowMessageAsync("Save state", reason);
                return;
            }
            var loadId = Session.LoadId;
            if (await getPath() is { } path)
                await RunTaskAsync(TaskKind.SaveState, $"Saving state to {Path.GetFileName(path)}", task => SaveStateToAsync(path, loadId, task.Token));
        }

        private Task<string> PickStatePathAsync()
        {
            var game = Session.Game.Name;
            var name = Path.GetFileName(LastStatePath) ?? string.Join("_", game.Split(Path.GetInvalidFileNameChars())) + SessionState.Extension;
            return Dialogs.PickSaveFileAsync($"Save {game} state", name, StateFolder, true, new FileFilter("AnimeStudio state", "*" + SessionState.Extension));
        }

        // only asks when there is no file yet or another program changed it, null to not save
        private async Task<string> GetStatePathAsync()
        {
            if (WorkingState is not { } file)
                return await PickStatePathAsync();
            if (SplitFile.GetInfo(file.Path) == file.Info)
                return file.Path;
            var choice = await Dialogs.ChooseAsync("Save state",
                $"{file.Path} was changed by something else since it was opened or saved here, replace it ?",
                "Save as...", "Replace", "Cancel");
            return choice switch { "Save as..." => await PickStatePathAsync(), "Replace" => file.Path, _ => null };
        }

        private async Task<string> GetGameStatePathAsync()
        {
            if (stateFile?.LoadId != Session.LoadId && GameStatePath is { } path && await CanReplaceGameStateAsync(path))
                return path;
            return await GetStatePathAsync();
        }

        private async Task<bool> CanReplaceGameStateAsync(string path)
        {
            if (!File.Exists(path))
                return Directory.Exists(Path.GetDirectoryName(path));
            var game = Session.Game;
            var manager = Session.AssetsManager;
            // loaded from the Asset Browser, only a part of the files
            if (manager.FilterData.Items.Count > 0)
                return false;
            var sources = manager.SourcePaths();
            try
            {
                return await Task.Run(() => SessionState.IsMadeFrom(path, game, sources));
            }
            catch (System.Exception e) when (e is InvalidDataException or IOException or System.UnauthorizedAccessException)
            {
                return false;
            }
        }

        private async Task SaveStateToAsync(string path, int loadId, CancellationToken token)
        {
            if (loadId != Session.LoadId)
                throw new System.InvalidOperationException("Something else was loaded in the meantime");
            Session.Status.SetStatus($"Saving state to {path}...");
            var catalog = Session.Catalog;
            await Session.SaveStateAsync(path, token);
            SetStateFile(path, catalog);
            Session.Status.SetStatus($"State saved to {path}");
        }

        private void SetStateFile(string path, AssetCatalog catalog)
        {
            SetGameStatePath(path);
            stateFile = new StateFile(path, SplitFile.GetInfo(path), Session.LoadId);
            savedCatalog = catalog;
        }

        private void SetGameStatePath(string path)
        {
            var game = Session.Game.Name;
            if (Settings.GameStates.Remove(game, out var last))
                lastStates[game] = last;
            if (path != null)
            {
                foreach (var other in Settings.GameStates.Where(x => string.Equals(x.Value, path, System.StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).ToList())
                    Settings.GameStates.Remove(other);
                Settings.GameStates[game] = path;
                Settings.StatesFolder = Path.GetDirectoryName(path);
            }
            Session.SaveSettings();
        }

        private async Task AutoSaveStateAsync()
        {
            if (!Settings.AutoSaveState || GameStatePath is not { } path || Session.CannotSaveStateReason() != null)
                return;
            var summary = Session.Status.Status;
            try
            {
                await SaveStateToAsync(path, Session.LoadId, StudioTask.Current?.Token ?? default);
            }
            catch (System.Exception e) when (e is not System.OperationCanceledException)
            {
                Logger.Error("Unable to save the state", e);
            }
            Session.Status.SetStatus(summary);
        }

        // null when another load stopped it, that one names its assets itself
        internal async Task<int?> ResolveContainersAsync()
        {
            var named = 0;
            if (!await RunTaskAsync(TaskKind.Containers, "Naming the containers", async _ => named = await Session.UpdateContainersAsync()))
                return null;
            if (AssetList.Sort != null || AssetList.SearchText.Length > 0)
                AssetList.ApplyQueryAsync().Forget();
            else
                AssetList.RefreshVisible();
            return named;
        }

        [RelayCommand]
        private async Task LoadState()
        {
            var files = await Dialogs.PickFilesAsync("Load state", false, StateFolder, new FileFilter("AnimeStudio state", "*" + SessionState.Extension));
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
                    Session.Status.SetStatus(quiet ? $"The {Session.Game.Name} state could not be restored, see the Log" : "The state could not be restored");
                    if (quiet)
                        Logger.Warning($"The {Session.Game.Name} state ({path}) could not be restored: {e.Message}");
                    else
                        await Dialogs.ShowMessageAsync("Load state", e.Message);
                    return;
                }
                if (quiet && header.GameVersion != Session.GameVersion)
                {
                    Session.Status.SetStatus($"The {Session.Game.Name} state was saved with version {header.GameVersion ?? "Auto"} of the game, not {Session.GameVersion ?? "Auto"}, so it isn't restored");
                    return;
                }

                var restore = Session.RestoreStateAsync(path, header, task.Token);
                ClearViews();
                ShowLoaded(await restore);
                Game.Refresh();
                if (task.IsCancellationRequested)
                    return;
                SetStateFile(path, Session.Catalog);
            });
        }

        public static string PlatformWarning(string platform)
        {
            if (platform == "win-x64")
                return null;
            var missing = "- the Autodesk FBX exporter (the built-in one is used)";
            if (!platform.StartsWith("win-", System.StringComparison.Ordinal))
                missing += System.Environment.NewLine + "- the text of DirectX 9 shaders";
            return $"AnimeStudio is made and tested on Windows x64, the {platform} version is a lot less tested. Not available here:"
                + $"{System.Environment.NewLine}{System.Environment.NewLine}{missing}{System.Environment.NewLine}{System.Environment.NewLine}"
                + "Please report anything else that doesn't work.";
        }

        public async Task WarnAboutPlatformAsync()
        {
            const string hide = "Don't show again";
            if (Settings.HidePlatformWarning || PlatformWarning(AnimeStudio.App.AppInfo.Platform) is not { } warning)
                return;
            if (await Dialogs.ChooseAsync("Not Windows x64", warning, "OK", hide) == hide)
                Set(() => Settings.HidePlatformWarning = true);
        }

        public async Task RestoreGameStateAsync()
        {
            if (Settings.RestoreState && GameStatePath is { } path && File.Exists(path))
                await LoadStateFileAsync(path, quiet: true);
        }

        public async Task<bool> PrepareCloseAsync()
        {
            var running = Tasks.Queue.Active.Where(x => (x.Kind.Writes & TaskResource.Output) != 0 || !x.Kind.Modal && !x.Kind.Brief).Select(x => "- " + x.Title).ToList();
            if (running.Count > 0 && !await Dialogs.ConfirmAsync("Close",
                $"These tasks aren't finished:{System.Environment.NewLine}{System.Environment.NewLine}{string.Join(System.Environment.NewLine, running)}{System.Environment.NewLine}{System.Environment.NewLine}Close anyway ?"))
                return false;
            if (!await AskSaveSettingsAsync())
                return false;
            if (IsWorking || Session.CannotSaveStateReason() != null)
                return true;
            if (Session.Catalog == savedCatalog && WorkingState != null)
                return true;
            var loadId = Session.LoadId;
            var always = Settings.CloseSave == CloseSaveMode.Always;
            var save = Settings.CloseSave switch
            {
                CloseSaveMode.Always => true,
                CloseSaveMode.Never => false,
                _ => await AskSaveOnCloseAsync(),
            };
            if (save != true)
                return save == false;
            var path = always ? await GetGameStatePathAsync() : await GetStatePathAsync();
            return path != null && await SaveOnCloseAsync(path, loadId);
        }

        private async Task<bool> SaveOnCloseAsync(string path, int loadId)
        {
            // the save would wait for them
            foreach (var other in Tasks.Queue.Active.Where(x => x.Kind.ConflictsWith(TaskKind.SaveOnClose)))
                Tasks.Queue.Cancel(other);
            StudioTask saving = null;
            if (await RunTaskAsync(TaskKind.SaveOnClose, $"Saving state to {Path.GetFileName(path)}", task =>
            {
                saving = task;
                return SaveStateToAsync(path, loadId, task.Token);
            }))
                return true;
            return saving?.State == TaskState.Failed
                && await Dialogs.ConfirmAsync("Save session", $"The state could not be saved: {saving.Result}{System.Environment.NewLine}{System.Environment.NewLine}Close anyway ?");
        }

        private async Task<bool> AskSaveSettingsAsync()
        {
            var panels = new ToolViewModel[] { SettingsPanel.IsChanged ? SettingsPanel : null, Plugins.IsChanged ? Plugins : null }.Where(x => x != null).Select(x => x.Title).ToList();
            if (panels.Count == 0)
                return true;
            switch (await Dialogs.ChooseAsync("Unsaved changes", $"The changes in {string.Join(" and ", panels)} aren't saved, save them ?", "Save", "Don't save", "Cancel"))
            {
                case "Save":
                    if (SettingsPanel.IsChanged)
                        SettingsPanel.Apply();
                    return !Plugins.IsChanged || Plugins.SaveChanges();
                case "Don't save":
                    return true;
                default:
                    return false;
            }
        }

        private async Task<bool?> AskSaveOnCloseAsync()
        {
            var file = WorkingState is { } known ? $" to {known.Path}" : string.Empty;
            var choice = await Dialogs.ChooseAsync("Save session",
                $"Save the loaded session{file} ? It opens again in a moment, without loading the game files.",
                "Save", "Don't save", "Cancel");
            return choice switch { "Save" => true, "Don't save" => false, _ => null };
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
            var reset = await RunTaskAsync(TaskKind.Reset, "Resetting", async _ =>
            {
                await ResetViewAsync();
                CabMap.Clear();
                AssetBrowser.Clear();
                SetGameStatePath(null);
            });
            if (reset)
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
            openDirectory = Path.GetDirectoryName(files[0]);
            await ExtractAsync(files.Length == 1 ? Path.GetFileName(files[0]) : $"{files.Length} files", files, null);
        }

        [RelayCommand]
        private async Task ExtractFolder()
        {
            var folder = await Dialogs.PickFolderAsync("Extract folder", openDirectory);
            if (folder == null)
                return;
            openDirectory = folder;
            await ExtractAsync(Path.GetFileName(folder.TrimEnd('/', '\\')), null, folder);
        }

        private async Task ExtractAsync(string name, string[] files, string folder)
        {
            var savePath = await PickSaveFolderAsync();
            if (savePath == null)
                return;
            var count = 0;
            if (await RunTaskAsync(TaskKind.Extract, $"Extracting {name}", async task => count = await Session.ExtractAsync(files, folder, savePath, task.Token)))
                Session.Status.SetStatus($"Finished extracting {count} files.");
        }

        public async Task<bool> ChangeGameAsync(Game game, string version = null)
        {
            var changed = await RunTaskAsync(TaskKind.Unload, "Unloading for the new game", async _ =>
            {
                await ResetViewAsync();
                Session.SetGameVersion(game, version);
                Session.SetGame(game);
            });
            if (changed)
                RestoreGameStateAsync().Forget();
            return changed;
        }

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

        internal async Task<string> PickSaveFolderAsync()
        {
            var folder = await Dialogs.PickFolderAsync("Select the save folder", saveDirectory);
            if (folder != null)
                saveDirectory = folder;
            return folder;
        }

        #region Script DLLs
        public string AssembliesText => Session.Context.AssemblyLoader is { Count: > 0 } loader
            ? $"{loader.Count} DLLs loaded from {loader.Folder}"
            : Settings.AssemblyFolder is { } folder ? $"{folder}, loaded with the next files" : "No DLL loaded";

        [RelayCommand]
        private async Task PickAssemblyFolder()
        {
            var folder = await Dialogs.PickFolderAsync("Select the folder with the DLLs of the game (Managed, or DummyDll for IL2CPP games)", Settings.AssemblyFolder ?? openDirectory);
            if (folder == null)
                return;
            if (!Directory.EnumerateFiles(folder, "*.dll").Any())
            {
                await Dialogs.ShowMessageAsync("Script DLLs", $"There is no DLL in {folder}");
                return;
            }
            Set(() => Settings.AssemblyFolder = folder);
            await ReloadAssemblies();
        }

        [RelayCommand]
        private async Task ReloadAssemblies()
        {
            await Session.ReloadAssembliesAsync();
            Session.Status.SetStatus(AssembliesText);
            RefreshScripts();
        }

        [RelayCommand]
        private void UnloadAssemblies()
        {
            Set(() => Settings.AssemblyFolder = null);
            Session.Context.AssemblyLoader.Unload();
            Session.Status.SetStatus("DLLs unloaded");
            RefreshScripts();
        }

        private void RefreshScripts()
        {
            OnPropertyChanged(nameof(AssembliesText));
            Session.Previews.ClearCache();
            Preview.Refresh();
            Dump.Reload();
        }
        #endregion
    }
}
