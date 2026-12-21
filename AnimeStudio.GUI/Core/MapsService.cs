using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;

namespace AnimeStudio.GUI.Core
{
    public sealed class MapsService
    {
        private const int MaxRecent = 10;
        private readonly StudioSession session;

        public MapsService(StudioSession session) => this.session = session;

        public static string MapsDirectory => CabMap.MapsDirectory;

        public string SelectedCABMap => session.Settings.SelectedCABMap;

        public IReadOnlyList<string> GetKnownCABMaps()
        {
            var settings = session.Settings;
            settings.RecentCABMaps.RemoveAll(path => !File.Exists(path));
            var legacy = AppPaths.HasLegacyMaps ? Directory.GetFiles(AppPaths.LegacyMapsDirectory, "*.bin") : Array.Empty<string>();
            return CabMap.GetNames().Concat(legacy).Concat(settings.RecentCABMaps).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string DisplayName(string nameOrPath) => Path.IsPathRooted(nameOrPath) ? $"{Path.GetFileNameWithoutExtension(nameOrPath)} ({Path.GetDirectoryName(nameOrPath)})" : nameOrPath;

        public static string ValidateName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "Map name is empty";
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) != -1)
                return "Name has invalid characters !!";
            return null;
        }

        public static void OpenMapsDirectory()
        {
            Directory.CreateDirectory(MapsDirectory);
            Shell.OpenFolder(MapsDirectory);
        }

        public void RestoreSelectedCABMap()
        {
            var selected = session.Settings.SelectedCABMap;
            if (!string.IsNullOrEmpty(selected) && !CabMap.Load(selected))
            {
                session.Settings.SelectedCABMap = string.Empty;
                session.SaveSettings();
            }
        }

        public async Task<bool> LoadCABMapAsync(string nameOrPath, CancellationToken token = default)
        {
            var loaded = await Task.Run(() => CabMap.Load(nameOrPath, token), token);
            if (loaded)
            {
                Select(nameOrPath);
            }
            return loaded;
        }

        public void Select(string nameOrPath)
        {
            var settings = session.Settings;
            var isInMapsFolder = string.Equals(Path.GetDirectoryName(CabMap.ResolvePath(nameOrPath)), Path.GetFullPath(MapsDirectory), StringComparison.OrdinalIgnoreCase);
            settings.SelectedCABMap = isInMapsFolder ? Path.GetFileNameWithoutExtension(nameOrPath) : Path.GetFullPath(nameOrPath);
            if (!isInMapsFolder)
            {
                settings.RecentCABMaps.RemoveAll(x => string.Equals(x, settings.SelectedCABMap, StringComparison.OrdinalIgnoreCase));
                settings.RecentCABMaps.Insert(0, settings.SelectedCABMap);
                if (settings.RecentCABMaps.Count > MaxRecent)
                    settings.RecentCABMaps.RemoveRange(MaxRecent, settings.RecentCABMaps.Count - MaxRecent);
            }
            session.SaveSettings();
        }

        public bool DeleteCABMap(string nameOrPath)
        {
            var path = CabMap.ResolvePath(nameOrPath);
            if (!File.Exists(path))
                return false;
            File.Delete(path);
            var settings = session.Settings;
            settings.RecentCABMaps.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
            if (string.Equals(CabMap.ResolvePath(settings.SelectedCABMap), path, StringComparison.OrdinalIgnoreCase))
            {
                settings.SelectedCABMap = string.Empty;
                CabMap.Clear();
            }
            session.SaveSettings();
            Logger.Info($"{Path.GetFileNameWithoutExtension(path)} deleted successfully !!");
            return true;
        }

        public async Task BuildAsync(string gameFolder, string outputFile, bool cabMap, ExportListType assetMapTypes, bool assetMap, CancellationToken token = default)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(outputFile));
            var name = Path.GetFileNameWithoutExtension(outputFile);
            Logger.Info("Scanning for files...");
            var files = await Task.Run(() => FileSearch.All(gameFolder).TakeWhile(_ => !token.IsCancellationRequested).ToArray(), token);
            token.ThrowIfCancellationRequested();
            Logger.Info($"Found {files.Length} files");
            if (files.Length == 0)
                throw new InvalidOperationException($"There are no files in {gameFolder}, no maps were built");

            var cabPath = cabMap ? Path.Combine(folder, $"{name}.bin") : null;
            var built = await Task.Run(() => MapBuilder.Build(new MapBuildRequest
            {
                Files = files,
                BaseFolder = gameFolder,
                Game = session.Game,
                UnityVersion = session.UnityVersion,
                GameVersion = session.GameVersion,
                ContainerPaths = session.Context.Z3Paths,
                OnlyExportable = session.Settings.MinimalAssetMap,
                CabMapPath = cabPath,
                BuildAssetMap = assetMap,
                AssetMapDirectory = folder,
                AssetMapName = name,
                AssetMapTypes = assetMapTypes,
            }, token));

            token.ThrowIfCancellationRequested();
            if (!built)
                throw new InvalidOperationException("The maps were not built, see the Log");
            if (cabPath != null)
                Select(cabPath);
        }
    }
}
