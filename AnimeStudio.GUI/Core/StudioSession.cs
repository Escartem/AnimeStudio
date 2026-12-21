using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Core.Preview;

namespace AnimeStudio.GUI.Core
{
    public sealed record LoadResult(string Title, int FileCount, int AssetCount, string Summary);

    public sealed class StudioSession
    {
        public StudioContext Context { get; } = new StudioContext();
        public StatusHub Status { get; } = new StatusHub();
        public StudioSettings Settings { get; private set; }
        public AssetCatalog Catalog { get; private set; } = AssetCatalog.Empty;
        public PreviewService Previews { get; }
        public ExportService Exports { get; }
        public MapsService Maps { get; }
        public string UnityVersion { get; set; } = string.Empty;
        public string Title { get; private set; }
        public int LoadId { get; private set; }
        private string cacheFolder = string.Empty;

        public AssetsManager AssetsManager => Context.AssetsManager;
        public Game Game => Context.Game;
        public string GameVersion => GameVersionOf(Game);

        public StudioSession()
        {
            AppPaths.Apply();
            PluginManager.Load();
            // plugins can add some, the Game panel needs them for its versions
            Task.Run(() => GameLayout.All).Forget();
            Settings = SettingsStore.Load();
            UnityCNManager.SetKeys(Settings.UnityCNKeys);
            Progress.Default = Status;
            Progress.Overall = Status;
            Previews = new PreviewService(Context, () => Settings);
            Exports = new ExportService(Context, () => Settings.ToExportConfig(), Status.SetStatus);
            Maps = new MapsService(this);
        }

        public void Initialize()
        {
            Status.ShowErrorMessages = Settings.ShowErrorMessages;
            Logger.Flags = Settings.LoggerEvents;
            Logger.FileLogging = Settings.EnableFileLogging;
            AppPaths.LogResults();
            ApplySettings();
            PluginManager.LogResults();

            var theme = Theming.ThemeManager.CopyOldThemes(Settings.Theme);
            if (theme != Settings.Theme)
            {
                Settings.Theme = theme;
                SaveSettings();
            }

            var game = GameManager.GetGame(Settings.Game);
            if (game == null)
            {
                // kept in the settings, a plugin can bring it back
                Logger.Warning($"The game {Settings.Game} isn't in the list, using {GameManager.Default.Name}");
                game = GameManager.Default;
            }
            Context.Game = game;
            Context.ApplyUnityCNKey(Settings.LastUnityCNKey);
            LogGame();

            Context.LoadZ3Paths();
            Maps.RestoreSelectedCABMap();
        }

        public void ApplySettings()
        {
            Settings.ApplyToCore();
            AssetsManager.ResolveDependencies = Settings.ResolveDependencies;
            MemoryPolicy.Apply(Settings.MemoryStrategy);
            if (cacheFolder != Settings.CacheFolder)
            {
                cacheFolder = Settings.CacheFolder;
                ApplyCacheFolderAsync().Forget();
            }
        }

        // a network folder that is gone takes a while to answer
        private Task ApplyCacheFolderAsync() => Task.Run(() => AppPaths.SetCacheDirectory(Settings.CacheFolder));

        public static void OpenCacheDirectory()
        {
            Directory.CreateDirectory(MemoryPolicy.CacheDirectory);
            Shell.OpenFolder(MemoryPolicy.CacheDirectory);
        }

        public bool SaveSettings() => SettingsStore.Save(Settings);

        public void Abort()
        {
            Logger.Info("Aborting....");
            AssetsManager.Abort();
        }

        // a big load takes a few seconds to free, so it's done in the background
        public async Task ResetAsync()
        {
            Catalog = AssetCatalog.Empty;
            Title = null;
            LoadId++;
            Previews.ClearCache();
            Status.SetStatus("Releasing loaded files...");
            await Task.Run(() =>
            {
                AssetsManager.Clear();
                if (Settings.AssemblyFolder == null)
                    Context.AssemblyLoader.Unload();
                Status.SetStatus("Freeing memory...");
                AssetsManager.ReleaseMemory();
            });
        }

        public string GameVersionOf(Game game) =>
            game != null && Settings.GameVersions.TryGetValue(game.Name, out var version) && GameLayout.VersionsOf(game).Contains(version) ? version : null;

        public void SetGameVersion(Game game, string version)
        {
            if (version == null)
                Settings.GameVersions.Remove(game.Name);
            else
                Settings.GameVersions[game.Name] = version;
        }

        private void LogGame() => Logger.Info($"Target Game is {Game.Name}{(GameVersion is { } version ? $" {version}" : "")}");

        public void SetGame(Game game)
        {
            Settings.Game = game.Name;
            SaveSettings();
            Context.Game = game;
            LogGame();
            Context.ApplyUnityCNKey(game is UnityCNGame { AsksForKey: true } ? Settings.LastUnityCNKey : null);
        }

        public void SetUnityCNKeys(string game)
        {
            UnityCNManager.SetKeys(Settings.UnityCNKeys);
            // the games were created again. When its key was removed or isn't finished, the current one stays as it was.
            if (GameManager.GetGame(game) is { } current)
            {
                if (current.Name != Game.Name)
                    Settings.Game = current.Name;
                Context.Game = current;
                Context.ApplyUnityCNKey(Settings.LastUnityCNKey);
            }
        }

        public static async Task<string[]> ReadListAsync(string[] paths, CancellationToken token = default)
        {
            if (paths.Length != 1 || !File.Exists(paths[0]) || !Path.GetExtension(paths[0]).Equals(".txt", StringComparison.OrdinalIgnoreCase))
                return paths;
            var lines = await File.ReadAllLinesAsync(paths[0], token);
            return lines.Select(x => x.Trim().Trim('"')).Where(x => x.Length > 0).ToArray();
        }

        public static Task<long> GetTotalSizeAsync(IEnumerable<string> paths, CancellationToken token = default) => Task.Run(() =>
        {
            long total = 0;
            foreach (var path in paths)
            {
                if (File.Exists(path))
                {
                    total += new FileInfo(path).Length;
                    continue;
                }
                if (!Directory.Exists(path))
                    continue;
                foreach (var file in FileSearch.Infos(path))
                {
                    token.ThrowIfCancellationRequested();
                    total += file.Length;
                }
            }
            return total;
        }, token);

        public static string CheckMemory(long totalSize, MemoryStrategy strategy)
        {
            // follows the object count more than the size, from 0.25x (all of GI) to 2.5x (HSR bundles) with Balanced
            var estimated = strategy switch
            {
                MemoryStrategy.Disk => 256L * 1024 * 1024 + (long)(totalSize * 0.2),
                MemoryStrategy.Ram => 512L * 1024 * 1024 + (long)(totalSize * 0.4) + BlockCache.Capacity,
                _ => 512L * 1024 * 1024 + (long)(totalSize * 0.4),
            };
            var free = MemoryInfo.GetAvailablePhysicalMemory();
            if (free == null || estimated <= (long)free.Value)
                return null;
            return $"You are trying to load {FormatBytes(totalSize)} of data, which will make the tool use approximately {FormatBytes(estimated)} of ram, but you have {FormatBytes(free.Value)} left, continue ?";
        }

        public static string FormatBytes(double bytes)
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int i;
            for (i = 0; i < suffixes.Length - 1 && bytes >= 1024; i++)
                bytes /= 1024;
            return $"{bytes:0.##} {suffixes[i]}";
        }

        public Task<LoadResult> LoadAsync(string[] paths, List<AssetFilterDataItem> filter = null, CancellationToken token = default)
            => ResetUnlessDone(() => LoadCoreAsync(paths, filter, token));

        private async Task<LoadResult> ResetUnlessDone(Func<Task<LoadResult>> load)
        {
            await ResetAsync();
            try
            {
                return await load();
            }
            catch (Exception e)
            {
                await ResetAsync();
                if (e is not OperationCanceledException)
                    throw;
                return new LoadResult(null, 0, 0, "Loading cancelled");
            }
        }

        private async Task<LoadResult> LoadCoreAsync(string[] paths, List<AssetFilterDataItem> filter, CancellationToken token)
        {
            MemoryPolicy.Apply(Settings.MemoryStrategy);
            await ApplyCacheFolderAsync();
            Logger.Info($"Loading with memory usage {MemoryPolicy.Strategy}");
            if (Settings.ResolveDependencies && !CabMap.IsLoaded)
                Logger.Info("No CAB map is selected, dependencies are only looked for next to the loaded files");
            using var stop = token.Register(AssetsManager.Abort);
            AssetsManager.SpecifyUnityVersion = UnityVersion;
            AssetsManager.SpecifyGameVersion = GameVersion;
            AssetsManager.Game = Game;
            AssetsManager.FilterData = new AssetFilterData { Items = filter ?? new List<AssetFilterDataItem>() };

            await Task.Run(() =>
            {
                if (paths.Length == 1 && Directory.Exists(paths[0]))
                    AssetsManager.LoadFolder(paths[0]);
                else
                    AssetsManager.LoadFiles(paths);
                LoadAssemblies(paths[0]);
            }, token);
            token.ThrowIfCancellationRequested();

            return await BuildCatalogAsync(paths, token);
        }

        public void LoadAssemblies(string gamePath, bool reload = false)
        {
            var folder = Settings.AssemblyFolder;
            if (folder == null && Settings.FindGameAssemblies && gamePath != null)
                folder = AssemblyLoader.FindGameFolder(gamePath);
            if (folder != null && (reload || folder != Context.AssemblyLoader.Folder))
                Context.AssemblyLoader.Load(folder);
        }

        public Task ReloadAssembliesAsync()
        {
            var gamePath = AssetsManager.assetsFileList.FirstOrDefault()?.SourcePath;
            return Task.Run(() => LoadAssemblies(gamePath, true));
        }

        private async Task<LoadResult> BuildCatalogAsync(string[] sourcePaths, CancellationToken token)
        {
            var files = AssetsManager.assetsFileList;
            if (files.Count == 0)
            {
                if (Game?.Hooks.HasLooseAssets == true)
                {
                    var hooks = Game.Hooks;
                    var loose = await Task.Run(() => CatalogBuilder.CollectLooseFiles(hooks, sourcePaths, Array.Empty<AssetRow>()), token);
                    if (loose.Count > 0)
                    {
                        Catalog = new AssetCatalog(loose, new SceneGraph(), Array.Empty<ClassStructureGroup>(), null);
                        return new LoadResult($"{Game.DisplayName} loose assets", 0, loose.Count, $"Loaded {loose.Count} {Game.DisplayName} loose files for preview.");
                    }
                }
                return new LoadResult(null, 0, 0, "No Unity file can be loaded.");
            }

            var builder = new CatalogBuilder(Context, Settings.ToCatalogOptions(), Status.SetStatus);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, AssetsManager.tokenSource.Token);
            var catalog = await Task.Run(() =>
            {
                var built = builder.Build(linked.Token);
                _ = built.Names;
                return built;
            }, linked.Token);

            if (Game?.Hooks.HasLooseAssets == true)
                catalog.Rows.AddRange(CatalogBuilder.CollectLooseFiles(Game.Hooks, sourcePaths, catalog.Rows));
            Catalog = catalog;

            var productName = catalog.ProductName;
            if (string.IsNullOrEmpty(productName))
            {
                productName = Game != GameManager.Default ? Game.Name : "no productName";
            }
            var title = $"{productName} - {files[0].unityVersion} - {files[0].m_TargetPlatform}";
            Title = title;

            var summary = $"Finished loading {files.Count} files with {catalog.Rows.Count} exportable assets";
            var failed = files.Sum(x => x.FailedObjectCount);
            if (failed > 0)
                summary += $" and {failed} assets failed to read";
            return new LoadResult(title, files.Count, catalog.Rows.Count, summary);
        }

        public async Task<bool> RebuildRowsAsync(CancellationToken token)
        {
            var current = Catalog;
            if (AssetsManager.assetsFileList.Count == 0)
                return false;
            var builder = new CatalogBuilder(Context, Settings.ToCatalogOptions(), Status.SetStatus);
            var rebuilt = await Task.Run(() => AssetIo.Shared(() => builder.Rebuild(current, token), token), token);
            Catalog = rebuilt;
            Status.SetStatus($"{rebuilt.Rows.Count} assets listed");
            return true;
        }

        #region Saved state
        public string CannotSaveStateReason()
        {
            if (AssetsManager.assetsFileList.Count == 0)
                return "Nothing is loaded";
            return SessionState.CanSave(Game, out var reason) ? null : reason;
        }

        public Task SaveStateAsync(string path, CancellationToken token = default)
        {
            var catalog = Catalog;
            var title = Title;
            return Task.Run(() => AssetIo.Run(() => SessionState.Save(path, Context, catalog, title, token), token), token);
        }

        public static Task<SessionState.Header> ReadStateAsync(string path) => Task.Run(() =>
        {
            var header = SessionState.ReadHeader(path);
            if (FindGame(header) == null)
                throw new InvalidDataException($"The state was saved for {header.Game}, which isn't in the game list anymore");
            var changed = header.ChangedSources();
            if (changed.Count > 0)
            {
                var first = string.Join(Environment.NewLine, changed.Take(5));
                throw new InvalidDataException($"{changed.Count} of the {header.Sources.Count} game files changed or are gone since the state was saved, load the files again.{Environment.NewLine}{Environment.NewLine}{first}{(changed.Count > 5 ? Environment.NewLine + "..." : "")}");
            }
            return header;
        });

        private static Game FindGame(SessionState.Header header) =>
            GameManager.GetGame(header.Game);

        public Task<LoadResult> RestoreStateAsync(string path, SessionState.Header header, CancellationToken token = default)
        {
            var game = FindGame(header);
            if (game != Game || header.GameVersion != GameVersion)
            {
                SetGameVersion(game, header.GameVersion);
                SetGame(game);
            }
            return ResetUnlessDone(() => RestoreCoreAsync(path, header, token));
        }

        private async Task<LoadResult> RestoreCoreAsync(string path, SessionState.Header header, CancellationToken token)
        {
            MemoryPolicy.Apply(Settings.MemoryStrategy);
            await ApplyCacheFolderAsync();
            AssetsManager.Game = Game;
            AssetsManager.SpecifyUnityVersion = UnityVersion;
            AssetsManager.SpecifyGameVersion = header.GameVersion;
            AssetsManager.FilterData = new AssetFilterData { Items = new List<AssetFilterDataItem>() };

            var catalog = await Task.Run(() =>
            {
                var restored = SessionState.Restore(path, Context, token);
                LoadAssemblies(header.Sources.FirstOrDefault()?.Path);
                _ = restored.Names;
                return restored;
            }, token);
            AssetsManager.ReleaseParkedObjectTables();
            Catalog = catalog;
            Title = header.Title.Length > 0 ? header.Title : null;
            var saved = header.Saved.ToLocalTime();
            return new LoadResult(Title, AssetsManager.assetsFileList.Count, catalog.Rows.Count,
                $"Restored {catalog.Rows.Count} exportable assets from {AssetsManager.assetsFileList.Count} files, saved {saved:yyyy-MM-dd HH:mm}");
        }
        #endregion

        public Task<int> ExtractAsync(string[] files, string folder, string savePath, CancellationToken token = default)
        {
            var extractor = new Extractor(Game, Status.SetStatus);
            return Task.Run(() => folder != null ? extractor.ExtractFolder(folder, savePath, token) : extractor.ExtractFiles(files, savePath, token), token);
        }

        public Task<int> UpdateContainersAsync() => Task.Run(() =>
            Settings.SkipContainer ? 0 : ContainerResolver.Update(Catalog.Rows, Game, Context.Z3Paths));

        public async Task<int> LoadAssetIndexAsync(string path)
        {
            await Task.Run(() => ResourceIndex.FromFile(path));
            return await UpdateContainersAsync();
        }

        public Task ComputeHashesAsync(IReadOnlyList<AssetRow> rows, CancellationToken token) => Task.Run(() =>
        {
            Progress.Reset();
            var done = 0;
            var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = ExportService.ExportThreads };
            Parallel.For(0, rows.Count, options, i =>
            {
                var row = rows[i];
                if (!row.HasHash && !row.IsVirtual)
                    AssetIo.Shared(() => _ = row.Hash, token);
                Progress.Report(Interlocked.Increment(ref done), rows.Count);
            });
        }, token);
    }
}
