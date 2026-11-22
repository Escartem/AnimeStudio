using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace AnimeStudio
{
    public sealed class MapBuilder
    {
        private readonly MapBuildRequest request;
        private readonly CancellationToken token;
        private readonly AssetsManager manager;

        private MapBuilder(MapBuildRequest request, CancellationToken token)
        {
            this.request = request;
            this.token = token;
            manager = new AssetsManager { Silent = true, SkipProcess = true, Game = request.Game, SpecifyUnityVersion = request.UnityVersion };
        }

        public static bool Build(MapBuildRequest request, CancellationToken token = default)
        {
            var cabMap = !string.IsNullOrEmpty(request.CabMapPath);
            if (!cabMap && !request.BuildAssetMap)
            {
                Logger.Warning("Nothing to build, select a CABMap and/or an AssetMap output");
                return false;
            }

            Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US");
            Logger.Info(cabMap && request.BuildAssetMap ? "Building CABMap and AssetMap..." : cabMap ? "Building CABMap..." : "Building AssetMap...");
            var builder = new MapBuilder(request, token);
            try
            {
                builder.Run(cabMap);
                return true;
            }
            catch (OperationCanceledException)
            {
                Logger.Info("Building the maps has been cancelled !!");
                return false;
            }
            catch (Exception e)
            {
                Logger.Error("Map was not build", e);
                return false;
            }
            finally
            {
                builder.manager.Clear();
                StringCache.Clear();
            }
        }

        private void Run(bool cabMap)
        {
            Progress.Reset();
            var collisions = 0;
            var cabs = new Dictionary<string, CabMap.Entry>(StringComparer.OrdinalIgnoreCase);
            var folder = request.BaseFolder ?? string.Empty;

            using var assetMap = request.BuildAssetMap ? new AssetMapWriter(request) : null;
            var scanner = new AssetMapScanner(manager, request, token);
            ForEachBundle(file =>
            {
                if (cabMap)
                    collisions += AddCabs(cabs, folder, file);
                assetMap?.Add(scanner.Scan(file));
                token.ThrowIfCancellationRequested();
            });

            if (cabMap)
            {
                CabMap.Save(request.CabMapPath, folder, cabs);
                Logger.Info($"CABMap build successfully !! {collisions} collisions found");
            }
            assetMap?.Complete();
        }

        private int AddCabs(Dictionary<string, CabMap.Entry> cabs, string folder, string file)
        {
            var collisions = 0;
            var relativePath = Path.GetRelativePath(folder, file);
            foreach (var assetsFile in manager.assetsFileList)
            {
                if (!cabs.TryAdd(assetsFile.fileName, new CabMap.Entry(relativePath, assetsFile.offset, assetsFile.m_Externals.Select(x => x.fileName).ToList())))
                    collisions++;
            }
            return collisions;
        }

        // a HSR .block has over a hundred bundles
        private void ForEachBundle(Action<string> process)
        {
            using var stop = token.Register(manager.Abort);
            var files = SplitFile.Join(request.Files);
            for (int i = 0; i < files.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var file = files[i];
                var processed = false;

                manager.AfterBundleLoaded = () =>
                {
                    // bundles with only resources have to be released too
                    if (manager.assetsFileList.Count == 0 && manager.ResourceFileCount == 0)
                        return;
                    processed = true;
                    if (manager.assetsFileList.Count > 0 && !token.IsCancellationRequested)
                        process(file);
                    manager.ClearLoadedAssets();
                    StringCache.Clear();
                    // decompressed blocks are large objects, they stay until a gen 2 collection
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
                };

                try
                {
                    manager.LoadFiles(file);
                }
                finally
                {
                    manager.AfterBundleLoaded = null;
                }
                token.ThrowIfCancellationRequested();

                // not called for files outside bundles
                if (!processed && manager.assetsFileList.Count > 0)
                {
                    process(file);
                    processed = true;
                }

                Logger.Info($"[{i + 1}/{files.Length}] {(processed ? $"Processed {Path.GetFileName(file)}" : $"Removed {Path.GetFileName(file)}, no assets found")}");
                Progress.Report(i + 1, files.Length);
                manager.Clear();
                StringCache.Clear();

                if ((i + 1) % 32 == 0)
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
            }
        }
    }
}
