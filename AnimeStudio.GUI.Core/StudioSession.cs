using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Core.Preview;
using static AnimeStudio.AssetsManager;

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

        public static string LastStatePath => Path.Combine(AppPaths.ConfigDirectory, "last" + SessionState.Extension);

        private CancellationTokenSource operation = new CancellationTokenSource();

        public AssetsManager AssetsManager => Context.AssetsManager;
        public Game Game => Context.Game;

        public StudioSession()
        {
            AppPaths.Apply();
            Settings = SettingsStore.Load();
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
            Logger.LogDirectory = AppPaths.ConfigDirectory;
            Logger.FileLogging = Settings.EnableFileLogging;
            ApplySettings();

            var game = GameManager.GetGame(Settings.SelectedGame);
            if (game == null)
            {
                Logger.Info("Invalid game index in settings, resetting to default");
                Settings.SelectedGame = 0;
                SaveSettings();
                game = GameManager.GetGame(0);
            }
            Context.Game = game;
            Context.ApplyUnityCNKey(Settings.LastUnityCNKey);
            Logger.Info($"Target Game is {game.Type}");

            Context.LoadZ3Paths();
            Maps.RestoreSelectedCABMap();
        }

        public void ApplySettings()
        {
            Settings.ApplyToCore();
            AssetsManager.ResolveDependencies = Settings.ResolveDependencies;
            MemoryPolicy.Apply(Settings.MemoryStrategy);
        }

        public static void OpenCacheDirectory()
        {
            Directory.CreateDirectory(MemoryPolicy.CacheDirectory);
            Shell.OpenFolder(MemoryPolicy.CacheDirectory);
        }

        public void ReplaceSettings(StudioSettings settings)
        {
            Settings = settings;
            SaveSettings();
            ApplySettings();
        }

        public void SaveSettings() => SettingsStore.Save(Settings);

        public CancellationToken BeginOperation()
        {
            var next = new CancellationTokenSource();
            Interlocked.Exchange(ref operation, next).Dispose();
            return next.Token;
        }

        public void Abort()
        {
            Logger.Info("Aborting....");
            operation.Cancel();
            AssetsManager.tokenSource.Cancel();
            AssetsHelper.tokenSource.Cancel();
        }

        // The same synchronously, for the WinForms GUI.
        public void Reset()
        {
            Catalog = AssetCatalog.Empty;
            Title = null;
            Previews.ClearCache();
            AssetsManager.Clear();
            Context.AssemblyLoader.Clear();
            AssetsManager.ReleaseMemory();
        }

        // a big load takes a few seconds to free, so it's done in the background
        public async Task ResetAsync()
        {
            Catalog = AssetCatalog.Empty;
            Title = null;
            Previews.ClearCache();
            Status.SetStatus("Releasing loaded files...");
            await Task.Run(() =>
            {
                AssetsManager.Clear();
                Context.AssemblyLoader.Clear();
                Status.SetStatus("Freeing memory...");
                AssetsManager.ReleaseMemory();
            });
        }

        public void SetGame(Game game)
        {
            Settings.SelectedGame = GameManager.GetGameIndex(game);
            SaveSettings();
            Context.Game = game;
            Logger.Info($"Target Game is {game.Name}");
            Context.ApplyUnityCNKey(game.Type == GameType.UnityCNCustomKey ? Settings.LastUnityCNKey : null);
        }

        // game objects are recreated when the UnityCN keys change
        public void ReloadGames()
        {
            var current = Game;
            GameManager.ReloadGames();
            var game = GameManager.GetGames().FirstOrDefault(x => x.Type == current?.Type && x.DisplayName == current?.DisplayName)
                ?? GameManager.GetGame(0);
            Settings.SelectedGame = GameManager.GetGameIndex(game);
            SaveSettings();
            Context.Game = game;
            Context.ApplyUnityCNKey(game.Type == GameType.UnityCNCustomKey ? Settings.LastUnityCNKey : null);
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
                foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories))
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
            var hint = strategy == MemoryStrategy.Disk ? string.Empty : " (Options > General > Memory usage > Minimum RAM uses less)";
            return $"You are trying to load {FormatBytes(totalSize)} of data, which will make the tool use approximately {FormatBytes(estimated)} of ram{hint}, but you have {FormatBytes(free.Value)} left, continue ?";
        }

        public static string FormatBytes(double bytes)
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int i;
            for (i = 0; i < suffixes.Length - 1 && bytes >= 1024; i++)
                bytes /= 1024;
            return $"{bytes:0.##} {suffixes[i]}";
        }

        // Without a token, the operation Abort cancels (WinForms GUI).
        public async Task<LoadResult> LoadAsync(string[] paths, List<AssetFilterDataItem> filter = null, CancellationToken token = default)
        {
            await ResetAsync();
            MemoryPolicy.Apply(Settings.MemoryStrategy);
            Logger.Info($"Loading with memory usage {MemoryPolicy.Strategy}");
            if (!token.CanBeCanceled)
                token = BeginOperation();
            using var stop = token.Register(() => AssetsManager.tokenSource.Cancel());
            AssetsManager.SpecifyUnityVersion = UnityVersion;
            AssetsManager.Game = Game;
            AssetsManager.FilterData = new AssetFilterData { Items = filter ?? new List<AssetFilterDataItem>() };

            if (paths.Length == 1 && File.Exists(paths[0]) && Path.GetExtension(paths[0]).Equals(".txt", StringComparison.OrdinalIgnoreCase))
                paths = await File.ReadAllLinesAsync(paths[0], token);

            await Task.Run(() =>
            {
                if (paths.Length == 1 && Directory.Exists(paths[0]))
                    AssetsManager.LoadFolder(paths[0]);
                else
                    AssetsManager.LoadFiles(paths);
            }, token);

            return await BuildCatalogAsync(paths, token);
        }

        private async Task<LoadResult> BuildCatalogAsync(string[] sourcePaths, CancellationToken token)
        {
            var files = AssetsManager.assetsFileList;
            if (files.Count == 0)
            {
                if (Game?.Type == GameType.AFKJourney)
                {
                    var loose = await Task.Run(() => CatalogBuilder.CollectAfkJourneyFiles(sourcePaths, Array.Empty<AssetRow>()), token);
                    if (loose.Count > 0)
                    {
                        Catalog = new AssetCatalog(loose, new SceneGraph(), Array.Empty<ClassStructureGroup>(), null);
                        return new LoadResult("AFK Journey loose assets", 0, loose.Count, $"Loaded {loose.Count} AFK Journey loose files for preview.");
                    }
                }
                return new LoadResult(null, 0, 0, "No Unity file can be loaded.");
            }

            AssetCatalog catalog;
            try
            {
                var builder = new CatalogBuilder(Context, Settings.ToCatalogOptions(), Status.SetStatus);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, AssetsManager.tokenSource.Token);
                catalog = await Task.Run(() =>
                {
                    var built = builder.Build(linked.Token);
                    _ = built.Names;
                    return built;
                }, linked.Token);
            }
            catch (OperationCanceledException)
            {
                Logger.Info("Building asset list has been cancelled !!");
                return new LoadResult(null, files.Count, 0, "Loading cancelled");
            }

            if (Game?.Type == GameType.AFKJourney)
                catalog.Rows.AddRange(CatalogBuilder.CollectAfkJourneyFiles(sourcePaths, catalog.Rows));
            Catalog = catalog;

            var productName = catalog.ProductName;
            if (string.IsNullOrEmpty(productName))
            {
                productName = !Game.Type.IsNormal() ? Game.Name
                    : Game is UnityCNGame unityCN ? unityCN.Name
                    : "no productName";
            }
            var title = $"{productName} - {files[0].unityVersion} - {files[0].m_TargetPlatform}";
            Title = title;

            var summary = $"Finished loading {files.Count} files with {catalog.Rows.Count} exportable assets";
            var failed = files.Sum(x => x.FailedObjectCount);
            if (failed > 0)
                summary += $" and {failed} assets failed to read";
            return new LoadResult(title, files.Count, catalog.Rows.Count, summary);
        }

        #region Saved state
        public string CannotSaveStateReason()
        {
            if (AssetsManager.assetsFileList.Count == 0)
                return "Nothing is loaded";
            return SessionState.CanSave(Game, out var reason) ? null : reason;
        }

        public Task SaveStateAsync(string path)
        {
            var catalog = Catalog;
            var title = Title;
            return Task.Run(() => AssetIo.Run(() => SessionState.Save(path, Context, catalog, title)));
        }

        public static Task<SessionState.Header> ReadStateAsync(string path) => Task.Run(() =>
        {
            var header = SessionState.ReadHeader(path);
            if (FindGame(header) == null)
                throw new InvalidDataException($"The state was saved for {header.GameName}, which isn't in the game list anymore");
            var changed = header.ChangedSources();
            if (changed.Count > 0)
            {
                var first = string.Join(Environment.NewLine, changed.Take(5));
                throw new InvalidDataException($"{changed.Count} of the {header.Sources.Count} game files changed or are gone since the state was saved, load the files again.{Environment.NewLine}{Environment.NewLine}{first}{(changed.Count > 5 ? Environment.NewLine + "..." : "")}");
            }
            return header;
        });

        private static Game FindGame(SessionState.Header header) =>
            GameManager.GetGames().FirstOrDefault(x => x.Type == header.GameType && x.Name == header.GameName) ?? GameManager.GetGame(header.GameType);

        public async Task<LoadResult> RestoreStateAsync(string path, SessionState.Header header, CancellationToken token = default)
        {
            var game = FindGame(header);
            if (game != Game)
                SetGame(game);
            await ResetAsync();
            MemoryPolicy.Apply(Settings.MemoryStrategy);
            if (!token.CanBeCanceled)
                token = BeginOperation();
            AssetsManager.Game = Game;
            AssetsManager.SpecifyUnityVersion = UnityVersion;
            AssetsManager.FilterData = new AssetFilterData { Items = new List<AssetFilterDataItem>() };

            var catalog = await Task.Run(() =>
            {
                var restored = SessionState.Restore(path, Context);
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
            if (!token.CanBeCanceled)
                token = BeginOperation();
            var extractor = new Extractor(Game, Status.SetStatus);
            return Task.Run(() =>
            {
                try
                {
                    return folder != null ? extractor.ExtractFolder(folder, savePath, token) : extractor.ExtractFiles(files, savePath, token);
                }
                catch (OperationCanceledException)
                {
                    return 0;
                }
            }, token);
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
