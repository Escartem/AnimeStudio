using System;
using System.IO;

namespace AnimeStudio.App
{
    public static class AppPaths
    {
        public const string SettingsFileName = "AnimeStudio.settings.json";

        public static string BaseDirectory => AppContext.BaseDirectory;

        // a settings file next to the exe switches to portable mode
        public static bool IsPortable => File.Exists(Path.Combine(BaseDirectory, SettingsFileName));

        public static string ConfigDirectory => IsPortable
            ? BaseDirectory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "AnimeStudio");

        public static string SettingsFile => Path.Combine(ConfigDirectory, SettingsFileName);

        public static string MapsDirectory => Path.Combine(ConfigDirectory, "Maps");

        public static string StatesDirectory => Path.Combine(ConfigDirectory, "States");

        public static string LegacyMapsDirectory => Path.Combine(BaseDirectory, "Maps");

        public static bool HasLegacyMaps => !IsPortable && Directory.Exists(LegacyMapsDirectory);

        // next to the exe, or in the config folder when that isn't writable
        public static string CacheDirectory { get; private set; } = Path.Combine(BaseDirectory, "cache");
        public static string LogsDirectory { get; private set; } = Path.Combine(BaseDirectory, "logs");
        public static string CrashesDirectory { get; private set; } = Path.Combine(BaseDirectory, "crashes");

        public static void Apply()
        {
            CabMap.MapsDirectory = MapsDirectory;
            var root = CanWrite(BaseDirectory) ? BaseDirectory : ConfigDirectory;
            RemoveOldCache(BaseDirectory);
            RemoveOldCache(ConfigDirectory);
            CacheDirectory = Path.Combine(root, "cache");
            LogsDirectory = Path.Combine(root, "logs");
            CrashesDirectory = Path.Combine(root, "crashes");
            MemoryPolicy.SetCacheDirectory(CacheDirectory);
            AIVersionManager.BaseAIFolder = Path.Combine(root, "AI");
            Logger.LogDirectory = LogsDirectory;
        }

        // older versions named it "Cache", files of another running instance stay
        private static void RemoveOldCache(string parent)
        {
            try
            {
                if (!Directory.Exists(parent))
                    return;
                foreach (var directory in new DirectoryInfo(parent).EnumerateDirectories("Cache"))
                {
                    if (directory.Name == "Cache")
                        directory.Delete(true);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool CanWrite(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var probe = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
                File.WriteAllBytes(probe, Array.Empty<byte>());
                File.Delete(probe);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static string FindMapFile(string fileName)
        {
            var path = Path.Combine(MapsDirectory, fileName);
            if (File.Exists(path) || !HasLegacyMaps)
                return path;
            var legacy = Path.Combine(LegacyMapsDirectory, fileName);
            return File.Exists(legacy) ? legacy : path;
        }
    }
}
