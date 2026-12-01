using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading;

namespace AnimeStudio
{
    public static class MapBuilder
    {
        private const int MaxShownErrors = 10;

        public static bool Build(MapBuildRequest request, CancellationToken token = default)
        {
            var cabMap = !string.IsNullOrEmpty(request.CabMapPath);
            if (!cabMap && !request.BuildAssetMap)
            {
                Logger.Warning("Nothing to build, select a CABMap and/or an AssetMap output");
                return false;
            }

            Logger.Info(cabMap && request.BuildAssetMap ? "Building CABMap and AssetMap..." : cabMap ? "Building CABMap..." : "Building AssetMap...");
            var latencyMode = GCSettings.LatencyMode;
            try
            {
                Run(request, cabMap, token);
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
                GCSettings.LatencyMode = latencyMode;
                BlockCache.Clear();
                StringCache.Clear();
            }
        }

        private static void Run(MapBuildRequest request, bool cabMap, CancellationToken token)
        {
            Progress.Reset();
            var files = SplitFile.Join(request.Files);
            var cabs = new Dictionary<string, CabMap.Entry>(StringComparer.OrdinalIgnoreCase);
            var collisions = 0;
            var index = 0;
            var withErrors = 0;

            using var assetMap = request.BuildAssetMap ? new AssetMapWriter(request) : null;
            foreach (var file in MapFileReader.ReadAll(request, files, token))
            {
                token.ThrowIfCancellationRequested();
                foreach (var (cab, entry) in file.Cabs)
                {
                    if (!cabs.TryAdd(cab, entry))
                        collisions++;
                }
                assetMap?.Add(file.Assets);

                var name = Path.GetFileName(files[index++]);
                if (file.Errors > 0 && ++withErrors <= MaxShownErrors)
                    Logger.Warning($"{(file.Errors == 1 ? "1 error" : $"{file.Errors} errors")} in {name}: {string.Join(" ", file.FirstError.Split('\n').Take(2).Select(x => x.Trim()))}");
                Logger.Info($"[{index}/{files.Length}] {(file.HasAssets ? $"Processed {name}" : $"Removed {name}, no assets found")}");
                Progress.Report(index, files.Length);
            }

            if (cabMap)
            {
                CabMap.Save(request.CabMapPath, request.BaseFolder ?? string.Empty, cabs);
                Logger.Info($"CABMap build successfully !! {collisions} collisions found");
            }
            assetMap?.Complete();
            if (withErrors > 0)
                Logger.Warning($"{withErrors} of {files.Length} files had errors, some of their assets can be missing from the maps");
        }
    }
}
