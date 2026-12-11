using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace AnimeStudio
{
    public static class CabMap
    {
        public static string MapsDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "Maps");

        public sealed record Entry(string Path, long Offset, string[] Dependencies);

        private static string baseFolder = "";
        private static Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        // where the needed CABs start in each file, for the current load
        private static readonly Dictionary<string, HashSet<long>> offsets = new Dictionary<string, HashSet<long>>();

        public static bool IsLoaded => entries.Count > 0;

        public static string[] GetNames()
        {
            Directory.CreateDirectory(MapsDirectory);
            return Directory.GetFiles(MapsDirectory, "*.bin", SearchOption.TopDirectoryOnly).Select(Path.GetFileNameWithoutExtension).ToArray();
        }

        // a bare name is a map in MapsDirectory
        public static string ResolvePath(string nameOrPath)
        {
            if (Path.IsPathRooted(nameOrPath)
                || nameOrPath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
                || nameOrPath.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0)
            {
                return Path.GetFullPath(nameOrPath);
            }
            return Path.Combine(MapsDirectory, $"{nameOrPath}.bin");
        }

        public static void Clear()
        {
            entries.Clear();
            offsets.Clear();
            baseFolder = string.Empty;
        }

        internal static void ClearOffsets() => offsets.Clear();

        internal static bool TryGetOffsets(string path, out long[] found)
        {
            found = offsets.TryGetValue(path, out var list) ? list.ToArray() : Array.Empty<long>();
            return found.Length > 0;
        }

        internal static string[] AddDependencies(string[] files)
        {
            if (!IsLoaded)
                return files;

            Logger.Info("Resolving Dependencies...");
            var paths = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            var relativePaths = paths.Select(x => Path.GetRelativePath(baseFolder, x)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var cabs = entries.Where(x => relativePaths.Contains(x.Value.Path)).ToLookup(x => x.Value.Path, x => x.Key, StringComparer.OrdinalIgnoreCase);
            var names = cabs.Count < relativePaths.Count ? paths.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>();
            var cabsByName = entries.Where(x => names.Count > 0 && names.Contains(Path.GetFileName(x.Value.Path))).ToLookup(x => Path.GetFileName(x.Value.Path), x => x.Key, StringComparer.OrdinalIgnoreCase);
            if (cabs.Count + cabsByName.Count == 0)
                Logger.Warning($"The loaded CABMap has none of these files, the ones they depend on aren't loaded. It was made for {baseFolder}");
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in paths)
            {
                offsets.TryAdd(file, new HashSet<long>());
                var own = cabs[Path.GetRelativePath(baseFolder, file)];
                AddOffsets(paths, own.Any() ? own : cabsByName[Path.GetFileName(file)], visited);
            }
            Logger.Verbose($"{paths.Count} files are loaded entirely, {offsets.Count - paths.Count} dependencies from their offsets");
            return offsets.Keys.ToArray();
        }

        private static void AddOffsets(HashSet<string> paths, IEnumerable<string> cabs, HashSet<string> visited)
        {
            var work = new Queue<string>(cabs.Where(visited.Add));
            while (work.Count > 0)
            {
                if (!entries.TryGetValue(work.Dequeue(), out var entry))
                    continue;
                var fullPath = Path.Combine(baseFolder, entry.Path);
                if (!paths.Contains(fullPath))
                {
                    if (!offsets.TryGetValue(fullPath, out var list))
                        offsets.Add(fullPath, list = new HashSet<long>());
                    list.Add(entry.Offset);
                }
                foreach (var dependency in entry.Dependencies)
                {
                    if (visited.Add(dependency))
                        work.Enqueue(dependency);
                }
            }
        }

        public static bool Load(string nameOrPath, CancellationToken token = default)
        {
            var path = ResolvePath(nameOrPath);
            var name = Path.GetFileNameWithoutExtension(path);
            Logger.Info($"Loading {name}...");
            try
            {
                using var reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 64));
                Read(reader, token);
                Logger.Info($"Loaded {name} !!");
                return true;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Logger.Warning($"{name} was not loaded, {e}");
                return false;
            }
        }

        private static void Read(BinaryReader reader, CancellationToken token)
        {
            var folder = reader.ReadString();
            var count = reader.ReadInt32();
            var map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            var strings = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                if ((i & 0xFFF) == 0)
                    token.ThrowIfCancellationRequested();
                var cab = Share(reader.ReadString());
                var path = Share(reader.ReadString());
                var offset = reader.ReadInt64();
                var dependencyCount = reader.ReadInt32();
                var dependencies = new List<string>();
                for (int j = 0; j < dependencyCount; j++)
                    dependencies.Add(Share(reader.ReadString()));
                map.Add(cab, new Entry(path, offset, dependencies.ToArray()));
            }
            baseFolder = folder;
            entries = map;

            string Share(string value)
            {
                if (strings.TryGetValue(value, out var known))
                    return known;
                strings.Add(value);
                return value;
            }
        }

        internal static void Save(string outputFile, string folder, Dictionary<string, Entry> map)
        {
            baseFolder = folder;
            entries = map.OrderBy(x => x.Key).ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputFile)));
            using (var writer = new BinaryWriter(new FileStream(outputFile + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 64)))
            {
                writer.Write(baseFolder);
                writer.Write(entries.Count);
                foreach (var (cab, entry) in entries)
                {
                    writer.Write(cab);
                    writer.Write(entry.Path);
                    writer.Write(entry.Offset);
                    writer.Write(entry.Dependencies.Length);
                    foreach (var dependency in entry.Dependencies)
                        writer.Write(dependency);
                }
            }
            File.Move(outputFile + ".tmp", outputFile, true);
        }
    }
}
