using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Newtonsoft.Json;

namespace AnimeStudio.App
{
    public sealed class PluginInfo
    {
        public string Path { get; init; }
        public string FileName => System.IO.Path.GetFileName(Path);
        public string Name { get; internal set; }
        public string Description { get; internal set; } = string.Empty;
        public string Version { get; internal set; } = string.Empty;
        // at the start, SaveEnabled is for the next one
        public bool IsEnabled { get; internal set; } = true;
        public string Error { get; internal set; }

        internal PluginRegistry Registry { get; } = new();

        public string Adds => string.Join(", ", new[]
        {
            Count(Registry.Games.Count, "game"), Count(Registry.Exporters.Count, "exporter"),
            Count(Registry.Previews.Count, "preview"), Count(Registry.Panels.Count, "panel"),
        }.Where(x => x != null));

        private static string Count(int count, string what) => count == 0 ? null : $"{count} {what}{(count == 1 ? "" : "s")}";
    }

    // plugins/Name.dll, or plugins/Name/Name.dll with the DLLs it needs
    public static class PluginManager
    {
        private static readonly List<PluginInfo> plugins = new();
        private static HashSet<string> disabled = new(StringComparer.OrdinalIgnoreCase);

        public static string Directory { get; set; } = Path.Combine(AppPaths.BaseDirectory, "plugins");
        private static string ConfigFile => Path.Combine(AppPaths.ConfigDirectory, "plugins.json");

        public static IReadOnlyList<PluginInfo> Plugins => plugins;
        private static IEnumerable<PluginInfo> Loaded => plugins.Where(x => x.IsEnabled && x.Error == null);
        public static IEnumerable<PluginPanel> Panels => Loaded.SelectMany(x => x.Registry.Panels);
        private static IPluginExporter[] exporters = Array.Empty<IPluginExporter>();
        private static IPluginPreview[] previews = Array.Empty<IPluginPreview>();

        // before the settings are applied, they can name a game of a plugin
        public static void Load()
        {
            if (plugins.Count > 0 || !System.IO.Directory.Exists(Directory))
                return;
            ReadConfig();
            foreach (var path in FindFiles())
            {
                try
                {
                    LoadFile(path);
                }
                catch (Exception e)
                {
                    Add(path).Error = Describe(e);
                }
            }
            exporters = Loaded.SelectMany(x => x.Registry.Exporters).ToArray();
            previews = Loaded.SelectMany(x => x.Registry.Previews).ToArray();
        }

        public static void LogResults()
        {
            foreach (var plugin in plugins.Where(x => x.IsEnabled))
            {
                if (plugin.Error != null)
                    Logger.Error($"The plugin {plugin.FileName} was not loaded: {plugin.Error}");
                else
                    Logger.Info($"Loaded the plugin {plugin.Name} {plugin.Version} ({plugin.Adds})");
            }
        }

        internal static IPluginExporter ExporterFor(AssetRow row) => Array.Find(exporters, x => x.CanExport(row));
        public static IPluginPreview PreviewFor(AssetRow row) => Array.Find(previews, x => x.CanPreview(row));

        public static void SaveEnabled(IReadOnlyCollection<string> enabled)
        {
            // the ones that aren't in the folder now stay disabled
            var names = new HashSet<string>(disabled, StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in plugins)
            {
                if (enabled.Contains(plugin.FileName))
                    names.Remove(plugin.FileName);
                else
                    names.Add(plugin.FileName);
            }
            System.IO.Directory.CreateDirectory(AppPaths.ConfigDirectory);
            File.WriteAllText(ConfigFile, JsonConvert.SerializeObject(new Config { Disabled = names.OrderBy(x => x).ToList() }, Formatting.Indented));
            disabled = names;
        }

        private sealed class Config
        {
            public List<string> Disabled { get; set; } = new();
        }

        private static void ReadConfig()
        {
            try
            {
                if (File.Exists(ConfigFile))
                    disabled = new HashSet<string>(JsonConvert.DeserializeObject<Config>(File.ReadAllText(ConfigFile))?.Disabled ?? new(), StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                Logger.Warning($"{ConfigFile} can't be read, every plugin is loaded: {e.Message}");
            }
        }

        private static IEnumerable<string> FindFiles()
        {
            var files = System.IO.Directory.GetFiles(Directory, "*.dll").ToList();
            foreach (var folder in System.IO.Directory.GetDirectories(Directory))
            {
                var file = Path.Combine(folder, Path.GetFileName(folder) + ".dll");
                if (File.Exists(file))
                    files.Add(file);
            }
            return files.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
        }

        private static PluginInfo Add(string path)
        {
            var plugin = plugins.Find(x => x.Path == path);
            if (plugin == null)
                plugins.Add(plugin = new PluginInfo { Path = path, Name = Path.GetFileNameWithoutExtension(path) });
            return plugin;
        }

        private static void LoadFile(string path)
        {
            if (disabled.Contains(Path.GetFileName(path)))
            {
                Add(path).IsEnabled = false;
                return;
            }

            Assembly assembly;
            try
            {
                assembly = new PluginLoadContext(path).LoadFromAssemblyPath(path);
            }
            catch (BadImageFormatException)
            {
                // a native library next to a plugin
                return;
            }
            if (!assembly.GetReferencedAssemblies().Any(x => x.Name == typeof(IPlugin).Assembly.GetName().Name))
                return;

            var info = Add(path);
            info.Version = assembly.GetName().Version?.ToString(3) ?? string.Empty;
            var types = FindPlugins(assembly);
            foreach (var type in types)
            {
                var plugin = (IPlugin)Activator.CreateInstance(type);
                info.Name = plugin.Name;
                info.Description = plugin.Description;
                plugin.Register(info.Registry);
            }
            foreach (var game in info.Registry.Games)
                GameManager.AddModule(game);
        }

        private static List<Type> FindPlugins(Assembly assembly)
        {
            Type[] types;
            Exception missing = null;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                // the CLI doesn't have avalonia so it can't load panels, the rest of the plugin works
                types = e.Types;
                missing = e.LoaderExceptions.FirstOrDefault(x => x != null);
            }
            var found = types.Where(x => x is { IsPublic: true, IsAbstract: false } && typeof(IPlugin).IsAssignableFrom(x)).ToList();
            if (found.Count == 0)
                throw missing ?? new InvalidOperationException("it has no public class that implements IPlugin");
            return found;
        }

        private static string Describe(Exception e) => e switch
        {
            TargetInvocationException { InnerException: { } inner } => Describe(inner),
            ReflectionTypeLoadException or TypeLoadException or MissingMethodException or MissingFieldException =>
                $"it was made for another version of AnimeStudio ({e.Message})",
            FileNotFoundException { FileName: { } name } => $"it needs {name.Split(',')[0]}, which isn't next to it",
            _ => e.Message,
        };

        // what the app has is shared, the plugin's copy of AnimeStudio.App would have other types
        private sealed class PluginLoadContext : AssemblyLoadContext
        {
            private readonly string folder;

            public PluginLoadContext(string path) : base(Path.GetFileNameWithoutExtension(path)) => folder = Path.GetDirectoryName(path);

            protected override Assembly Load(AssemblyName name)
            {
                try
                {
                    return Default.LoadFromAssemblyName(name);
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException)
                {
                    var path = Path.Combine(folder, name.Name + ".dll");
                    return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
                }
            }

            protected override IntPtr LoadUnmanagedDll(string name)
            {
                foreach (var directory in new[] { folder, Path.Combine(folder, "runtimes", RuntimeInformation.RuntimeIdentifier, "native") })
                {
                    if (System.IO.Directory.Exists(directory) && NativeLibrary.TryLoad(Path.Combine(directory, name), out var handle))
                        return handle;
                }
                return IntPtr.Zero;
            }
        }
    }
}
