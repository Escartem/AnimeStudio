using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio
{
    internal sealed class MapFile
    {
        public readonly List<(string Cab, CabMap.Entry Entry)> Cabs = new();
        public readonly List<AssetEntry> Assets = new();
        public bool HasAssets;
        public int Errors;
        public string FirstError;
    }

    internal sealed class MapFileReader : IDisposable, ILogger
    {
        // read files wait for the ones before them, a slow one doesn't make them pile up
        private const int MaxWaitingAssets = 500000;

        private readonly MapBuildRequest request;
        private readonly CancellationToken token;
        private readonly AssetsManager manager;
        private readonly AssetMapScanner scanner;
        private readonly CancellationTokenRegistration stop;
        private MapFile current;

        private MapFileReader(MapBuildRequest request, ContainerFinder finder, CancellationToken token)
        {
            this.request = request;
            this.token = token;
            manager = new AssetsManager { SkipProcess = true, Game = request.Game, SpecifyUnityVersion = request.UnityVersion, SpecifyGameVersion = request.GameVersion };
            scanner = new AssetMapScanner(manager, request, finder, token);
            stop = token.Register(manager.Abort);
        }

        public static IEnumerable<MapFile> ReadAll(MapBuildRequest request, string[] files, CancellationToken token)
        {
            // the crypto of some games keeps global state
            var threads = request.Game.Hooks.LoadsFilesInParallel ? Math.Clamp(AssetsManager.LoadThreads, 1, Math.Max(files.Length, 1)) : 1;
            var finder = request.BuildAssetMap ? ContainerNames.For(request.Game)?.GetFinder() : null;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            var gate = new object();
            var done = new Dictionary<int, MapFile>();
            Exception error = null;
            var next = 0;
            var waiting = 0;

            var workers = Enumerable.Range(0, threads).Select(_ => Task.Factory.StartNew(Work, TaskCreationOptions.LongRunning)).ToArray();
            try
            {
                for (var i = 0; i < files.Length; i++)
                {
                    MapFile file;
                    lock (gate)
                    {
                        while (!done.Remove(i, out file))
                        {
                            if (error != null)
                                ExceptionDispatchInfo.Throw(error);
                            Monitor.Wait(gate);
                        }
                        waiting -= file.Assets.Count;
                        Monitor.PulseAll(gate);
                    }
                    yield return file;
                }
            }
            finally
            {
                stop.Cancel();
                lock (gate)
                    Monitor.PulseAll(gate);
                Task.WaitAll(workers);
            }

            void Work()
            {
                try
                {
                    using var reader = new MapFileReader(request, finder, stop.Token);
                    Logger.Redirect = reader;
                    Progress.RouteTo(null, null);
                    while (true)
                    {
                        int i;
                        lock (gate)
                        {
                            while (waiting >= MaxWaitingAssets && !stop.IsCancellationRequested)
                                Monitor.Wait(gate);
                            stop.Token.ThrowIfCancellationRequested();
                            if (next == files.Length)
                                return;
                            i = next++;
                        }
                        var file = reader.Read(files[i]);
                        lock (gate)
                        {
                            done.Add(i, file);
                            waiting += file.Assets.Count;
                            Monitor.PulseAll(gate);
                        }
                    }
                }
                catch (Exception e)
                {
                    lock (gate)
                    {
                        error ??= e;
                        Monitor.PulseAll(gate);
                    }
                }
                finally
                {
                    Logger.Redirect = null;
                }
            }
        }

        private MapFile Read(string path)
        {
            current = new MapFile();
            // a HSR .block has over a hundred bundles
            manager.AfterBundleLoaded = () =>
            {
                // bundles with only resources have to be released too
                if (manager.assetsFileList.Count == 0 && manager.ResourceFileCount == 0)
                    return;
                if (!token.IsCancellationRequested)
                    Add(path);
                manager.ClearLoadedAssets();
                StringCache.Clear();
            };
            manager.Report = request.ProcessedList?.ReportFor(path);
            try
            {
                manager.LoadFiles(path);
                // not called for files outside bundles
                manager.AfterBundleLoaded();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                request.ProcessedList?.Fail(path, e);
                throw;
            }
            finally
            {
                manager.AfterBundleLoaded = null;
                manager.Release();
            }
            token.ThrowIfCancellationRequested();
            request.ProcessedList?.Done(path, current.HasAssets);
            return current;
        }

        private void Add(string path)
        {
            var assetsFiles = manager.assetsFileList;
            if (assetsFiles.Count == 0)
                return;
            current.HasAssets = true;
            if (!string.IsNullOrEmpty(request.CabMapPath))
            {
                var relativePath = Path.GetRelativePath(request.BaseFolder ?? string.Empty, path);
                foreach (var assetsFile in assetsFiles)
                    current.Cabs.Add((assetsFile.fileName, new CabMap.Entry(relativePath, assetsFile.offset, assetsFile.m_Externals.Select(x => x.fileName).ToArray())));
            }
            if (request.BuildAssetMap)
                current.Assets.AddRange(scanner.Scan(path));
        }

        void ILogger.Log(LoggerEvent loggerEvent, string message)
        {
            if (loggerEvent != LoggerEvent.Error || current == null)
                return;
            current.Errors++;
            current.FirstError ??= message;
        }

        public void Dispose()
        {
            stop.Dispose();
            manager.Release();
        }
    }
}
