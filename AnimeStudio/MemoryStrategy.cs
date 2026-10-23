using System;
using System.IO;
using System.Linq;

namespace AnimeStudio
{
    public enum MemoryStrategy
    {
        // everything read stays loaded
        Ram,
        // Keeps the scene and the asset list, reads the rest from the game files.
        Balanced,
        // Reads the scene on demand too, small caches, big blocks decoded to disk.
        Disk,
    }

    public static class MemoryPolicy
    {
        public static MemoryStrategy Strategy { get; private set; } = MemoryStrategy.Balanced;

        public static string CacheDirectory { get; private set; } = Path.Combine(AppContext.BaseDirectory, "Cache");

        private const long MB = 1024 * 1024;

        public static void Apply(MemoryStrategy strategy)
        {
            Strategy = strategy;
            var defaultThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
            switch (strategy)
            {
                case MemoryStrategy.Ram:
                    BlockCache.Capacity = Math.Clamp(TotalMemory() / 8, 512 * MB, 8192 * MB);
                    OpenFileList.Capacity = int.MaxValue;
                    ArchiveFile.SpillBlockSize = int.MaxValue;
                    SerializedFile.RetainReadObjects = true;
                    AssetsManager.LoadThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 16);
                    break;
                case MemoryStrategy.Disk:
                    BlockCache.Capacity = 32 * MB;
                    OpenFileList.Capacity = 32;
                    ArchiveFile.SpillBlockSize = 4 * (int)MB;
                    SerializedFile.RetainReadObjects = false;
                    AssetsManager.LoadThreads = Math.Min(defaultThreads, 2);
                    break;
                default:
                    BlockCache.Capacity = 256 * MB;
                    OpenFileList.Capacity = 256;
                    ArchiveFile.SpillBlockSize = 64 * (int)MB;
                    SerializedFile.RetainReadObjects = false;
                    AssetsManager.LoadThreads = defaultThreads;
                    break;
            }
        }

        // Whether a load keeps the scene objects (ObjectFactory.KeepScene). ZZZ loads always do: they attach
        // meshes to the loaded renderers, which an object read again wouldn't have.
        internal static bool KeepScene(Game game) => Strategy != MemoryStrategy.Disk || (game?.Type.IsZZZGroup() ?? false);

        public static void SetCacheDirectory(string directory)
        {
            CacheDirectory = directory;
            CleanCache();
        }

        // left by a crash, files of another instance can't be deleted
        public static void CleanCache()
        {
            try
            {
                if (!Directory.Exists(CacheDirectory))
                    return;
                foreach (var file in Directory.EnumerateFiles(CacheDirectory).Where(x => x.EndsWith(".block") || x.EndsWith(".tmp") || x.EndsWith(".bin")))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception e)
            {
                Logger.Verbose($"Unable to clean the cache folder {CacheDirectory}: {e.Message}");
            }
        }

        public static long CacheSize()
        {
            try
            {
                if (!Directory.Exists(CacheDirectory))
                    return 0;
                long total = 0;
                foreach (var file in new DirectoryInfo(CacheDirectory).EnumerateFiles("*", SearchOption.AllDirectories))
                    total += file.Length;
                return total;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static long TotalMemory()
        {
            var total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            return total > 0 ? total : 8192 * MB;
        }
    }
}
