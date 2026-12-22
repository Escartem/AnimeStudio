using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio.App
{
    public static class AppPaths
    {
        public const string SettingsFileName = "AnimeStudio.settings.json";

        private static readonly object gate = new();
        private static List<Action> waiting = new();
        private static string configDirectory;
        private static string writableDirectory;

        public static string BaseDirectory => AppContext.BaseDirectory;

        // a settings file next to the exe switches to portable mode, everything stays there
        public static bool IsPortable { get; } = File.Exists(Path.Combine(BaseDirectory, SettingsFileName));

        // for every version, the GUI and the CLI
        public static string SharedDirectory { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "AnimeStudio");

        public static string ConfigDirectory => configDirectory ??= FindConfigDirectory();

        private static string WritableDirectory => writableDirectory ??= FindWritableDirectory();

        public static string SettingsFile => Path.Combine(ConfigDirectory, SettingsFileName);
        public static string ThemesDirectory => Path.Combine(ConfigDirectory, "themes");
        public static string LayoutsDirectory => Path.Combine(ConfigDirectory, "layouts");
        public static string PluginsDirectory => Path.Combine(ConfigDirectory, "plugins");
        public static string PluginDataDirectory => Path.Combine(ConfigDirectory, "plugin-data");

        public static string MapsDirectory => Path.Combine(WritableDirectory, "Maps");
        public static string StatesDirectory => Path.Combine(WritableDirectory, "States");
        public static string LogsDirectory => Path.Combine(WritableDirectory, "logs");
        public static string CrashesDirectory => Path.Combine(WritableDirectory, "crashes");
        public static string CacheDirectory => Path.Combine(WritableDirectory, "cache");

        public static string LegacyMapsDirectory => Path.Combine(BaseDirectory, "Maps");

        public static bool HasLegacyMaps => !IsSame(LegacyMapsDirectory, MapsDirectory) && Directory.Exists(LegacyMapsDirectory);

        // older versions loaded them, a changed zip could bring its own
        public static bool HasPluginsNextToExe => !IsSame(OldPluginsDirectory, PluginsDirectory) && FilesNextToExe("plugins", "*.dll", true).Length > 0;

        private static string OldPluginsDirectory => Path.Combine(BaseDirectory, "plugins");

        public static string[] FilesNextToExe(string folder, string pattern, bool recursive = false)
        {
            var directory = Path.Combine(BaseDirectory, folder);
            return Directory.Exists(directory) ? Directory.GetFiles(directory, pattern, new EnumerationOptions { RecurseSubdirectories = recursive }) : Array.Empty<string>();
        }

        private static bool IsSame(string a, string b) =>
            string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        public static void Apply()
        {
            CabMap.MapsDirectory = MapsDirectory;
            GameLayout.Folder = LayoutsDirectory;
            Logger.LogDirectory = LogsDirectory;

            // "Cache" is the name in the first versions
            foreach (var old in new[] { BaseDirectory, ConfigDirectory }.SelectMany(x => new[] { Path.Combine(x, "cache"), Path.Combine(x, "Cache") }))
                RemoveOldCache(old);
            MemoryPolicy.SetCacheDirectory(CacheDirectory);

            foreach (var file in FilesNextToExe("layouts", "*.layout"))
                CopyOnce(file, Path.Combine(LayoutsDirectory, Path.GetFileName(file)));
            // they stay when a new version has better ones
            if (Directory.Exists(LayoutsDirectory) && Directory.GetFiles(LayoutsDirectory, "*.layout") is { Length: > 0 } layouts)
                Log(() => Logger.Info($"Using the layouts in {LayoutsDirectory}: {string.Join(", ", layouts.Select(Path.GetFileName))}"));
            if (HasPluginsNextToExe)
                Log(() => Logger.Warning($"The plugins in {OldPluginsDirectory} are not loaded, move the ones you trust to {PluginsDirectory}"));
        }

        // Apply runs before there is a logger
        public static void LogResults()
        {
            Logger.Info($"AnimeStudio v{AppInfo.DisplayVersion}, {AppInfo.Platform}, data folder {ConfigDirectory}{(IsPortable ? ", portable mode" : "")}");
            lock (gate)
            {
                waiting?.ForEach(x => x());
                waiting = null;
            }
        }

        private static void Log(Action write)
        {
            lock (gate)
            {
                if (waiting != null)
                    waiting.Add(write);
                else
                    write();
            }
        }

        private static string FindConfigDirectory()
        {
            if (IsPortable)
                return BaseDirectory;
            return CanWrite(SharedDirectory) ? SharedDirectory : TempInsteadOf(SharedDirectory);
        }

        private static string FindWritableDirectory() =>
            !IsPortable || CanWrite(BaseDirectory) ? ConfigDirectory : TempInsteadOf(BaseDirectory);

        private static string TempInsteadOf(string directory)
        {
            // everyone can write to the temp folder of Linux, and plugins can be loaded from this one
            var temp = OperatingSystem.IsWindows()
                ? Path.Combine(Path.GetTempPath(), "AnimeStudio")
                : Directory.CreateTempSubdirectory("AnimeStudio-").FullName;
            Log(() => Logger.Warning($"Nothing can be written to {directory}, using {temp}"));
            return temp;
        }

        public static bool CanWrite(string directory)
        {
            try
            {
                if (!Path.IsPathFullyQualified(directory))
                    return false;
                Directory.CreateDirectory(directory);
                File.OpenHandle(Path.Combine(directory, $"{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.DeleteOnClose).Dispose();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void SetCacheDirectory(string folder)
        {
            var directory = CacheDirectory;
            if (!string.IsNullOrEmpty(folder))
            {
                if (Directory.Exists(folder) && CanWrite(folder))
                    directory = folder;
                else
                    Log(() => Logger.Warning($"The cache folder {folder} can't be used, using {CacheDirectory}"));
            }
            if (directory == MemoryPolicy.CacheDirectory)
                return;
            MemoryPolicy.SetCacheDirectory(directory);
            Log(() => Logger.Info($"Cache folder set to {directory}"));
        }

        private static void RemoveOldCache(string directory)
        {
            if (!Directory.Exists(directory) || IsSame(directory, CacheDirectory))
                return;
            MemoryPolicy.CleanCache(directory);
            try
            {
                Directory.Delete(directory);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // the list keeps a copy that the user deletes from coming back
        public static bool CopyOnce(string source, string destination)
        {
            if (IsSame(source, destination))
                return false;
            var list = Path.Combine(ConfigDirectory, "copied.txt");
            try
            {
                if (File.Exists(list) && File.ReadLines(list).Contains(source, StringComparer.OrdinalIgnoreCase))
                    return false;
                var exists = File.Exists(destination);
                if (!exists)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(source, destination);
                }
                File.AppendAllLines(list, new[] { source });
                Log(() => Logger.Info(exists ? $"{source} was not copied, there is already a {destination}" : $"Copied {source} to {destination}"));
                return !exists;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log(() => Logger.Warning($"{source} can't be copied to {destination}: {e.Message}"));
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
