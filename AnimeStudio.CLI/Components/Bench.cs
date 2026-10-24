using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using AnimeStudio.App;
using K4os.Hash.xxHash;

namespace AnimeStudio.CLI
{
    public sealed class BenchOptions
    {
        public string GameName { get; set; }
        public string UnityVersion { get; set; }
        public string Input { get; set; }
        public FileInfo Dump { get; set; }
        public bool Hash { get; set; }
        public bool Deep { get; set; }
        public FileInfo Report { get; set; }
        public bool ResolveDependencies { get; set; }
        public bool NoScene { get; set; }
        public bool Eager { get; set; }
        public int? SpillAbove { get; set; }
        public int? Threads { get; set; }
        public string Memory { get; set; }
        public FileInfo SceneDump { get; set; }
    }

    // loads files like the GUI, the dump lists every object to compare two builds with bench-diff
    public static class Bench
    {
        public sealed class PhaseResult
        {
            public string Name { get; set; }
            public double Seconds { get; set; }
            public long PeakWorkingSet { get; set; }
            public long PeakPrivate { get; set; }
            public long PeakManaged { get; set; }
            public long EndWorkingSet { get; set; }
            public long RetainedManaged { get; set; }
            public long Allocated { get; set; }
            public int Gen0 { get; set; }
            public int Gen1 { get; set; }
            public int Gen2 { get; set; }
            public double GcPauseSeconds { get; set; }
            public long DecodedBytes { get; set; }
        }

        public sealed class BenchReport
        {
            public string Input { get; set; }
            public string Game { get; set; }
            public long InputBytes { get; set; }
            public int InputFiles { get; set; }
            public int SerializedFiles { get; set; }
            public long DeclaredObjects { get; set; }
            public long ReadObjects { get; set; }
            public int CatalogRows { get; set; }
            public int Warnings { get; set; }
            public int Errors { get; set; }
            public long ProcessPeakWorkingSet { get; set; }
            public List<PhaseResult> Phases { get; set; } = new();
            public Dictionary<string, int> ErrorKinds { get; set; } = new();
        }

        private sealed class CountingLogger : ILogger
        {
            public int Warnings;
            public int Errors;

            public readonly Dictionary<string, int> Kinds = new();

            public void Log(LoggerEvent loggerEvent, string message)
            {
                if (loggerEvent == LoggerEvent.Error)
                {
                    lock (Kinds)
                    {
                        Errors++;
                        var kind = Kind(message);
                        Kinds[kind] = Kinds.TryGetValue(kind, out var count) ? count + 1 : 1;
                    }
                }
                else if (loggerEvent == LoggerEvent.Warning)
                {
                    Interlocked.Increment(ref Warnings);
                }
            }

            private static string Kind(string message)
            {
                var lines = message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var type = lines.FirstOrDefault(x => x.StartsWith("Type ", StringComparison.Ordinal));
                var exception = lines.Skip(1).FirstOrDefault(x => !x.StartsWith("Assets ") && !x.StartsWith("Path ") && !x.StartsWith("Type ") && !x.StartsWith("PathID ") && !x.StartsWith("at "));
                var kind = string.Join(" | ", new[] { lines.FirstOrDefault(), type, exception }.Where(x => !string.IsNullOrEmpty(x)));
                kind = Regex.Replace(kind, @"[A-Za-z]:\\\S+|CAB-[0-9a-fA-F]+|-?\b\d+\b", "#");
                return kind.Length > 200 ? kind[..200] : kind;
            }
        }

        private sealed class MemorySampler : IDisposable
        {
            private readonly Thread thread;
            private readonly Process process = Process.GetCurrentProcess();
            private volatile bool running = true;
            private long peakWorkingSet, peakPrivate, peakManaged;

            public MemorySampler()
            {
                thread = new Thread(Loop) { IsBackground = true, Name = "Bench memory sampler" };
                thread.Start();
            }

            public void Reset()
            {
                Interlocked.Exchange(ref peakWorkingSet, 0);
                Interlocked.Exchange(ref peakPrivate, 0);
                Interlocked.Exchange(ref peakManaged, 0);
                Sample();
            }

            public (long WorkingSet, long Private, long Managed) Peaks()
            {
                Sample();
                return (Interlocked.Read(ref peakWorkingSet), Interlocked.Read(ref peakPrivate), Interlocked.Read(ref peakManaged));
            }

            private void Loop()
            {
                while (running)
                {
                    Sample();
                    Thread.Sleep(25);
                }
            }

            private void Sample()
            {
                lock (process)
                {
                    process.Refresh();
                    Max(ref peakWorkingSet, process.WorkingSet64);
                    Max(ref peakPrivate, process.PrivateMemorySize64);
                }
                Max(ref peakManaged, GC.GetTotalMemory(false));
            }

            private static void Max(ref long target, long value)
            {
                long current;
                while (value > (current = Interlocked.Read(ref target)))
                    Interlocked.CompareExchange(ref target, value, current);
            }

            public void Dispose()
            {
                running = false;
                thread.Join();
            }
        }

        public static void Run(BenchOptions o)
        {
            var game = GameManager.GetGame(o.GameName);
            if (game == null)
            {
                Console.WriteLine("Invalid Game !!");
                Console.WriteLine(GameManager.SupportedGames());
                return;
            }

            AppPaths.Apply();
            if (o.Memory != null)
            {
                // by reflection, this file also builds against older cores
                var strategyType = typeof(AssetsManager).Assembly.GetType("AnimeStudio.MemoryStrategy");
                var apply = typeof(AssetsManager).Assembly.GetType("AnimeStudio.MemoryPolicy")?.GetMethod("Apply");
                if (strategyType == null || apply == null)
                {
                    Console.WriteLine("This build has no memory strategies.");
                    return;
                }
                apply.Invoke(null, new[] { Enum.Parse(strategyType, o.Memory, ignoreCase: true) });
                Console.WriteLine($"Memory strategy {Enum.Parse(strategyType, o.Memory, ignoreCase: true)}");
            }
            SetArchiveOption("LazyBlocks", !o.Eager);
            if (o.SpillAbove != null)
                SetArchiveOption("SpillBlockSize", o.SpillAbove.Value);
            if (o.Threads != null)
                typeof(AssetsManager).GetField("LoadThreads")?.SetValue(null, o.Threads.Value);
            // Same as the GUI.
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = new CultureInfo("en-US");
            GCSettings.LatencyMode = Environment.GetEnvironmentVariable("ANIMESTUDIO_BENCH_GC") switch
            {
                "interactive" => GCLatencyMode.Interactive,
                "batch" => GCLatencyMode.Batch,
                _ => GCLatencyMode.SustainedLowLatency,
            };

            var logger = new CountingLogger();
            Logger.Default = logger;
            Logger.Flags = LoggerEvent.Warning | LoggerEvent.Error;
            Logger.FileLogging = false;
            Progress.Silent = true;

            if (game is UnityCNGame unityCNGame)
                UnityCN.SetKey(unityCNGame.Key);
            AssetsHelper.SetUnityVersion(o.UnityVersion);

            var manager = new AssetsManager
            {
                Game = game,
                SpecifyUnityVersion = o.UnityVersion,
                ResolveDependencies = o.ResolveDependencies,
            };
            var context = new StudioContext(manager) { Game = game };

            var (paths, root) = ResolveInput(o.Input);
            var inputFiles = paths.Length == 1 && Directory.Exists(paths[0])
                ? Directory.GetFiles(paths[0], "*.*", SearchOption.AllDirectories)
                : paths.Where(File.Exists).ToArray();
            var report = new BenchReport
            {
                Input = o.Input,
                Game = game.Name,
                InputFiles = inputFiles.Length,
                InputBytes = inputFiles.Sum(x => new FileInfo(x).Length),
            };
            Console.WriteLine($"Input: {inputFiles.Length} files, {FormatBytes(report.InputBytes)}, game {game.Name}");

            using var sampler = new MemorySampler();

            Measure(report, sampler, "load", () =>
            {
                if (paths.Length == 1 && Directory.Exists(paths[0]))
                    manager.LoadFolder(paths[0]);
                else
                    manager.LoadFiles(paths);
            });
            Console.WriteLine($"  disk cache {FormatBytes(manager.DiskCacheBytes)}");
            PauseForDiagnostics("load");

            report.SerializedFiles = manager.assetsFileList.Count;
            report.DeclaredObjects = manager.assetsFileList.Sum(x => (long)x.m_Objects.Count);
            report.ReadObjects = report.DeclaredObjects - manager.assetsFileList.Sum(x => (long)x.FailedObjectCount);

            report.CatalogRows = BuildCatalogAndDump(o, report, sampler, context, root);
            if (Environment.GetEnvironmentVariable("ANIMESTUDIO_BENCH_KEPT") == "1")
                PrintKept(manager);
            PauseForDiagnostics("catalog");

            Measure(report, sampler, "clear", () =>
            {
                manager.Clear();
                typeof(AssetsManager).GetMethod("ReleaseMemory")?.Invoke(null, null);
            });
            PauseForDiagnostics("clear");

            var openFiles = typeof(AssetsManager).Assembly.GetType("AnimeStudio.FileSource")?.GetProperty("OpenFiles")?.GetValue(null);
            if (openFiles is int count && count > 0)
                Console.WriteLine($"Warning: {count} files still open after clear");
            report.Warnings = logger.Warnings;
            report.Errors = logger.Errors;
            report.ErrorKinds = logger.Kinds.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.Value);
            report.ProcessPeakWorkingSet = Process.GetCurrentProcess().PeakWorkingSet64;

            PrintReport(report);
            if (o.Report != null)
            {
                Directory.CreateDirectory(o.Report.DirectoryName);
                File.WriteAllText(o.Report.FullName, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"Report written to {o.Report.FullName}");
            }
        }

        // not in Run, the JIT could keep a reference to the catalog alive during the clear phase
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int BuildCatalogAndDump(BenchOptions o, BenchReport report, MemorySampler sampler, StudioContext context, string root)
        {
            AssetCatalog catalog = null;
            Measure(report, sampler, "catalog", () =>
            {
                var options = new CatalogOptions { BuildScene = !o.NoScene };
                catalog = new CatalogBuilder(context, options).Build(CancellationToken.None);
            });

            if (o.Dump != null)
            {
                var timer = Stopwatch.StartNew();
                WriteDump(o.Dump.FullName, context.AssetsManager, catalog, root, o.Hash || o.Deep, o.Deep);
                Console.WriteLine($"Dump written to {o.Dump.FullName} in {timer.Elapsed.TotalSeconds:0.00}s");
            }
            if (o.SceneDump != null)
            {
                WriteSceneDump(o.SceneDump.FullName, catalog, root);
                Console.WriteLine($"Scene dump written to {o.SceneDump.FullName}");
            }
            return catalog.Rows.Count;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrintKept(AssetsManager manager)
        {
            foreach (var group in manager.assetsFileList.SelectMany(x => x.KeptObjects).GroupBy(x => (x.type, x.GetType().Name)).OrderByDescending(x => x.Count()))
                Console.WriteLine($"  kept {group.Key.type} as {group.Key.Name}: {group.Count()}");
            Console.WriteLine($"  open files {manager.assetsFileList.Count(x => x.IsOpen)} of {manager.assetsFileList.Count}");
        }

        // ANIMESTUDIO_BENCH_PAUSE=<phase> waits after that phase, to take a heap dump
        private static void PauseForDiagnostics(string phase)
        {
            if (!string.Equals(Environment.GetEnvironmentVariable("ANIMESTUDIO_BENCH_PAUSE"), phase, StringComparison.OrdinalIgnoreCase))
                return;
            var flag = Path.Combine(Path.GetTempPath(), $"animestudio-bench-{Environment.ProcessId}.pause");
            File.WriteAllText(flag, phase);
            Console.WriteLine($"Paused after {phase}, pid {Environment.ProcessId}, delete {flag} to continue.");
            while (File.Exists(flag))
                Thread.Sleep(200);
        }

        // a .txt input lists one file per line
        private static (string[] Paths, string Root) ResolveInput(string input)
        {
            var full = Path.GetFullPath(input);
            if (File.Exists(full) && Path.GetExtension(full).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            {
                var lines = File.ReadAllLines(full).Where(x => !string.IsNullOrWhiteSpace(x)).Select(Path.GetFullPath).ToArray();
                return (lines, CommonDirectory(lines));
            }
            if (Directory.Exists(full))
                return (new[] { full }, full);
            return (new[] { full }, Path.GetDirectoryName(full));
        }

        private static string CommonDirectory(string[] files)
        {
            if (files.Length == 0)
                return string.Empty;
            var common = Path.GetDirectoryName(files[0]);
            foreach (var file in files)
            {
                while (!string.IsNullOrEmpty(common) && !file.StartsWith(common + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    common = Path.GetDirectoryName(common);
            }
            return common ?? string.Empty;
        }

        private static void Measure(BenchReport report, MemorySampler sampler, string name, Action action)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var allocated = GC.GetTotalAllocatedBytes(true);
            var gen0 = GC.CollectionCount(0);
            var gen1 = GC.CollectionCount(1);
            var gen2 = GC.CollectionCount(2);
            var pause = GC.GetTotalPauseDuration();
            var decoded = DecodedBytes();
            sampler.Reset();
            var timer = Stopwatch.StartNew();

            action();

            timer.Stop();
            var peaks = sampler.Peaks();
            var result = new PhaseResult
            {
                Name = name,
                Seconds = timer.Elapsed.TotalSeconds,
                PeakWorkingSet = peaks.WorkingSet,
                PeakPrivate = peaks.Private,
                PeakManaged = peaks.Managed,
                Allocated = GC.GetTotalAllocatedBytes(true) - allocated,
                Gen0 = GC.CollectionCount(0) - gen0,
                Gen1 = GC.CollectionCount(1) - gen1,
                Gen2 = GC.CollectionCount(2) - gen2,
                GcPauseSeconds = (GC.GetTotalPauseDuration() - pause).TotalSeconds,
                DecodedBytes = DecodedBytes() - decoded,
            };

            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            result.RetainedManaged = GC.GetTotalMemory(false);
            var process = Process.GetCurrentProcess();
            result.EndWorkingSet = process.WorkingSet64;

            report.Phases.Add(result);
            Console.WriteLine($"  {name}: {result.Seconds:0.00}s, peak {FormatBytes(result.PeakWorkingSet)}, retained {FormatBytes(result.RetainedManaged)}");
        }

        private static void SetArchiveOption(string name, object value)
            => typeof(AssetsManager).Assembly.GetType("AnimeStudio.ArchiveFile")?.GetField(name)?.SetValue(null, value);

        private static long DecodedBytes() =>
            typeof(AssetsManager).Assembly.GetType("AnimeStudio.BlockCache")?.GetProperty("DecodedBytes")?.GetValue(null) is long value ? value : 0;

        private static void PrintReport(BenchReport report)
        {
            Console.WriteLine();
            Console.WriteLine($"Serialized files {report.SerializedFiles}, objects {report.ReadObjects}/{report.DeclaredObjects}, catalog rows {report.CatalogRows}, warnings {report.Warnings}, errors {report.Errors}");
            Console.WriteLine($"{"phase",-8} {"time",9} {"peak WS",10} {"peak priv",10} {"peak heap",10} {"retained",10} {"end WS",10} {"allocated",10} {"gen0/1/2",12} {"gc pause",9} {"decoded",10}");
            foreach (var p in report.Phases)
            {
                Console.WriteLine($"{p.Name,-8} {p.Seconds,8:0.00}s {FormatBytes(p.PeakWorkingSet),10} {FormatBytes(p.PeakPrivate),10} {FormatBytes(p.PeakManaged),10} {FormatBytes(p.RetainedManaged),10} {FormatBytes(p.EndWorkingSet),10} {FormatBytes(p.Allocated),10} {$"{p.Gen0}/{p.Gen1}/{p.Gen2}",12} {p.GcPauseSeconds,8:0.00}s {FormatBytes(p.DecodedBytes),10}");
            }
            Console.WriteLine($"Process peak working set {FormatBytes(report.ProcessPeakWorkingSet)}");
            if (report.ErrorKinds.Count > 0)
            {
                Console.WriteLine("Errors:");
                foreach (var (kind, count) in report.ErrorKinds.Take(15))
                    Console.WriteLine($"  {count,6} x {kind}");
            }
        }

        private static void WriteDump(string path, AssetsManager manager, AssetCatalog catalog, string root, bool hash, bool deep)
        {
            var containers = new Dictionary<(SerializedFile, long), string>();
            var rowsByKey = new Dictionary<(SerializedFile, long), AssetRow>();
            foreach (var row in catalog.Rows)
            {
                if (row.SourceFile == null)
                    continue;
                rowsByKey.TryAdd(row.Key, row);
                if (!string.IsNullOrEmpty(row.Container))
                    containers[row.Key] = row.Container;
            }
            var nameMismatches = 0;

            var lines = new List<string>();
            foreach (var assetsFile in manager.assetsFileList)
            {
                var source = Relative(root, assetsFile.originalPath ?? assetsFile.fullName);
                var read = 0;
                foreach (var info in assetsFile.ObjectInfos)
                {
                    var obj = assetsFile.ReadObjectUncached(info);
                    if (obj == null)
                        continue;
                    read++;
                    if (rowsByKey.TryGetValue((assetsFile, obj.m_PathID), out var listed) && obj.type != ClassIDType.MiHoYoBinData)
                    {
                        var name = SafeName(obj);
                        var expected = name == "" ? listed.TypeString + "#" + listed.Index : name;
                        if (listed.Name != expected && ++nameMismatches <= 10)
                            Console.WriteLine($"  list name '{listed.Name}' but the object is named '{expected}' ({obj.type} {obj.m_PathID} in {assetsFile.fileName})");
                    }
                    var sb = new StringBuilder();
                    sb.Append(source).Append('\t').Append(assetsFile.fileName).Append('\t').Append(obj.m_PathID).Append('\t')
                      .Append(obj.type).Append('\t').Append(obj.byteSize).Append('\t').Append(Clean(SafeName(obj))).Append('\t')
                      .Append(Clean(containers.TryGetValue((assetsFile, obj.m_PathID), out var container) ? container : string.Empty));
                    if (hash)
                        sb.Append('\t').Append(Try(() => obj.GetHash()));
                    if (deep)
                        sb.Append('\t').Append(Try(() => DeepHash(obj)));
                    lines.Add(sb.ToString());
                }
                lines.Add($"#file\t{source}\t{assetsFile.fileName}\t{assetsFile.unityVersion}\tdeclared={assetsFile.m_Objects.Count}\tread={read}");
            }

            Console.WriteLine(nameMismatches == 0 ? "List names match the objects." : $"{nameMismatches} list names differ from their objects.");
            lines.Sort(StringComparer.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, lines);
        }

        private static void WriteSceneDump(string path, AssetCatalog catalog, string root)
        {
            var scene = catalog.Scene;
            var paths = new string[scene.Count];
            string PathOf(int id)
            {
                if (paths[id] != null)
                    return paths[id];
                var parent = scene.GetParent(id);
                return paths[id] = (parent == -1 ? string.Empty : PathOf(parent) + "/") + Clean(scene.GetName(id) ?? string.Empty);
            }
            var lines = new List<string>();
            var stack = new Stack<int>(scene.Roots);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                lines.Add($"node	{PathOf(id)}	{(scene.IsGameObject(id) ? "go" : "file")}	model={scene.HasModel(id)}	children={scene.GetChildCount(id)}");
                foreach (var child in scene.GetChildren(id))
                    stack.Push(child);
            }
            foreach (var row in catalog.Rows)
            {
                if (row.SceneNode >= 0)
                    lines.Add($"row	{Relative(root, row.SourceFile?.originalPath ?? row.SourceFile?.fullName)}	{row.SourceFile?.fileName}	{row.PathID}	{row.Type}	{PathOf(row.SceneNode)}");
            }
            lines.Sort(StringComparer.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, lines);
        }

        private static string DeepHash(Object obj)
        {
            switch (obj)
            {
                case Texture2D texture when texture.image_data != null && texture.image_data.Size > 0:
                    return Hash(texture.image_data.GetData());
                case AudioClip clip when clip.m_AudioData != null && clip.m_AudioData.Size > 0:
                    return Hash(clip.m_AudioData.GetData());
                case Mesh mesh:
                    var hasher = new XXH64();
                    Update(hasher, mesh.m_Vertices);
                    Update(hasher, mesh.m_Normals);
                    Update(hasher, mesh.m_Tangents);
                    Update(hasher, mesh.m_Colors);
                    Update(hasher, mesh.m_UV0);
                    Update(hasher, mesh.m_UV1);
                    Update(hasher, mesh.m_Indices?.ToArray());
                    hasher.Update(BitConverter.GetBytes(mesh.m_VertexCount));
                    if (mesh.m_Skin != null)
                    {
                        foreach (var weight in mesh.m_Skin)
                        {
                            Update(hasher, weight.weight);
                            Update(hasher, weight.boneIndex);
                        }
                    }
                    return hasher.Digest().ToString("x16");
                default:
                    return string.Empty;
            }
        }

        private static void Update<T>(XXH64 hasher, T[] values) where T : unmanaged
        {
            if (values == null)
            {
                hasher.Update(new byte[] { 0xFF });
                return;
            }
            hasher.Update(BitConverter.GetBytes(values.Length));
            hasher.Update(MemoryMarshal.AsBytes(values.AsSpan()));
        }

        private static string Hash(byte[] data) => XXH64.DigestOf(data).ToString("x16");

        private static string SafeName(Object obj) => Try(() => obj.Name);

        private static string Try(Func<string> func)
        {
            try
            {
                return func() ?? string.Empty;
            }
            catch (Exception e)
            {
                return "ERR:" + e.GetType().Name;
            }
        }

        private static string Clean(string value) => value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        private static string Relative(string root, string path)
        {
            if (string.IsNullOrEmpty(path))
                return string.Empty;
            return string.IsNullOrEmpty(root) ? path : Path.GetRelativePath(root, path);
        }

        public static int Diff(FileInfo a, FileInfo b, int max)
        {
            var left = ReadDump(a.FullName, out var leftFiles);
            var right = ReadDump(b.FullName, out var rightFiles);
            string[] columns = { "type", "size", "name", "container", "hash", "deep" };

            var onlyLeft = left.Keys.Where(x => !right.ContainsKey(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var onlyRight = right.Keys.Where(x => !left.ContainsKey(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var changedByColumn = new Dictionary<string, List<string>>();
            foreach (var (key, l) in left)
            {
                if (!right.TryGetValue(key, out var r))
                    continue;
                for (var i = 0; i < columns.Length; i++)
                {
                    var lv = i < l.Length ? l[i] : null;
                    var rv = i < r.Length ? r[i] : null;
                    if (lv == null || rv == null || lv == rv)
                        continue;
                    if (!changedByColumn.TryGetValue(columns[i], out var list))
                        changedByColumn[columns[i]] = list = new List<string>();
                    list.Add($"{key.Replace('\t', ' ')}: '{lv}' -> '{rv}'");
                }
            }
            var fileChanges = leftFiles.Where(x => !rightFiles.Contains(x)).Select(x => "- " + x)
                .Concat(rightFiles.Where(x => !leftFiles.Contains(x)).Select(x => "+ " + x)).ToList();

            Console.WriteLine($"{a.Name}: {left.Count} objects, {b.Name}: {right.Count} objects");
            Print($"Only in {a.Name}", onlyLeft.Select(x => x.Replace('\t', ' ')).ToList(), max);
            Print($"Only in {b.Name}", onlyRight.Select(x => x.Replace('\t', ' ')).ToList(), max);
            foreach (var (column, list) in changedByColumn.OrderBy(x => x.Key))
                Print($"Different {column}", list, max);
            Print("File summaries", fileChanges, max);

            var total = onlyLeft.Count + onlyRight.Count + changedByColumn.Sum(x => x.Value.Count) + fileChanges.Count;
            Console.WriteLine(total == 0 ? "Dumps match." : $"{total} differences.");
            return total;
        }

        private static Dictionary<string, string[]> ReadDump(string path, out HashSet<string> files)
        {
            var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
            files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith("#file\t", StringComparison.Ordinal))
                {
                    files.Add(line[6..].Replace('\t', ' '));
                    continue;
                }
                var parts = line.Split('\t');
                if (parts.Length < 7)
                    continue;
                result[$"{parts[0]}\t{parts[1]}\t{parts[2]}"] = parts[3..];
            }
            return result;
        }

        private static void Print(string title, List<string> items, int max)
        {
            if (items.Count == 0)
                return;
            Console.WriteLine($"{title}: {items.Count}");
            foreach (var item in items.Take(max))
                Console.WriteLine($"  {item}");
            if (items.Count > max)
                Console.WriteLine($"  ... {items.Count - max} more");
        }

        private static string FormatBytes(long bytes)
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            var i = 0;
            for (; i < suffixes.Length - 1 && Math.Abs(value) >= 1024; i++)
                value /= 1024;
            return $"{value:0.##} {suffixes[i]}";
        }
    }
}
