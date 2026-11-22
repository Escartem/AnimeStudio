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

        public sealed record Entry(string Path, long Offset, List<string> Dependencies);

        private static string baseFolder = "";
        private static Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        // where the needed CABs start in each file, for the current load
        private static readonly Dictionary<string, HashSet<long>> offsets = new Dictionary<string, HashSet<long>>();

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
            if (entries.Count == 0)
            {
                Logger.Warning("CABMap is not build, skip resolving dependencies...");
                return files;
            }

            Logger.Info("Resolving Dependencies...");
            var paths = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            foreach (var file in paths)
            {
                offsets.TryAdd(file, new HashSet<long>());
                AddOffsets(paths, CabsOf(file));
            }
            Logger.Verbose($"{paths.Count} files are loaded entirely, {offsets.Count - paths.Count} dependencies from their offsets");
            return offsets.Keys.ToArray();
        }

        private static HashSet<string> CabsOf(string path)
        {
            var relativePath = Path.GetRelativePath(baseFolder, path);
            return entries.AsParallel().Where(x => x.Value.Path.Equals(relativePath, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private static void AddOffsets(HashSet<string> paths, HashSet<string> cabs)
        {
            var work = new Queue<string>(cabs);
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
                    if (cabs.Add(dependency))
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
                using var reader = new BinaryReader(File.OpenRead(path));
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
            for (int i = 0; i < count; i++)
            {
                if ((i & 0xFFF) == 0)
                    token.ThrowIfCancellationRequested();
                var cab = reader.ReadString();
                var path = reader.ReadString();
                var offset = reader.ReadInt64();
                var dependencies = new List<string>();
                for (int j = reader.ReadInt32(); j > 0; j--)
                    dependencies.Add(reader.ReadString());
                map.Add(cab, new Entry(path, offset, dependencies));
            }
            baseFolder = folder;
            entries = map;
        }

        internal static void Save(string outputFile, string folder, Dictionary<string, Entry> map)
        {
            baseFolder = folder;
            entries = map.OrderBy(x => x.Key).ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputFile)));
            using var writer = new BinaryWriter(File.Create(outputFile));
            writer.Write(baseFolder);
            writer.Write(entries.Count);
            foreach (var (cab, entry) in entries)
            {
                writer.Write(cab);
                writer.Write(entry.Path);
                writer.Write(entry.Offset);
                writer.Write(entry.Dependencies.Count);
                foreach (var dependency in entry.Dependencies)
                    writer.Write(dependency);
            }
        }
    }
}
