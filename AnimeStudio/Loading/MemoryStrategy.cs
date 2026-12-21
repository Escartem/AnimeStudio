using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace AnimeStudio
{
    public enum MemoryStrategy
    {
        // everything read stays loaded
        Ram,
        // keeps the tree and the list, reads the objects from the game files
        Balanced,
        // tree and list are built from a file on disk, small caches
        Disk,
    }

    public static partial class MemoryPolicy
    {
        public static MemoryStrategy Strategy { get; private set; } = MemoryStrategy.Balanced;

        public static string CacheDirectory { get; private set; } = Path.Combine(AppContext.BaseDirectory, "cache");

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

        // ZZZ meshes are attached to the loaded renderers
        internal static bool KeepScene(Game game) => Strategy == MemoryStrategy.Ram || (game?.Hooks.KeepsScenes ?? false);

        public static void SetCacheDirectory(string directory)
        {
            CacheDirectory = directory;
            CleanCache(directory);
        }

        // nobody else can open it, and it's gone when it's closed or when the process ends
        internal static SafeFileHandle CreateCacheFile()
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(CacheDirectory);
                    var path = Path.Combine(CacheDirectory, $"{Guid.NewGuid():N}.block");
                    var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
                    // elsewhere a killed process leaves its files, but an open one doesn't need its name
                    if (!OperatingSystem.IsWindows())
                        File.Delete(path);
                    return handle;
                }
                catch (IOException) when (attempt < 3) { }
            }
        }

        // the ones with a prefix are of older versions
        [GeneratedRegex(@"^(session-|map-)?[0-9a-f]{32}\.(block|bin|tmp)$")]
        private static partial Regex CacheFileName();

        // left by a crash. Only our files, the folder can be one of the user, and only the ones that no instance has open.
        public static void CleanCache(string directory)
        {
            try
            {
                if (!Directory.Exists(directory))
                    return;
                foreach (var file in Directory.EnumerateFiles(directory).Where(x => CacheFileName().IsMatch(Path.GetFileName(x))))
                {
                    try
                    {
                        File.OpenHandle(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose).Dispose();
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception e)
            {
                Logger.Verbose($"Unable to clean the cache folder {directory}: {e.Message}");
            }
        }

        public static long CacheSize()
        {
            try
            {
                if (!Directory.Exists(CacheDirectory))
                    return 0;
                long total = 0;
                foreach (var file in FileSearch.All(CacheDirectory))
                    total += new FileInfo(file).Length;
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
