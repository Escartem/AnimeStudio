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

        public static string LegacyMapsDirectory => Path.Combine(BaseDirectory, "Maps");

        public static bool HasLegacyMaps => !IsPortable && Directory.Exists(LegacyMapsDirectory);

        public static void Apply()
        {
            AssetsHelper.MapsDirectory = MapsDirectory;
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
