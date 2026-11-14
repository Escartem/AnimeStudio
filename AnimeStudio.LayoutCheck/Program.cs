using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace AnimeStudio.LayoutCheck
{
    // resolve <unity version>...
    //     which bundled version the layouts of each one come from
    // dump <unity version> <class>
    //     a bundled tree, in the dump format
    // trees <path>... [--game Name] [--pattern *.bundle] [--verbose]
    //     compares the type trees in the files with the bundled ones
    // read <path>... [--game Name] [--pattern *] [--bundled] [--fit] [--show 3]
    //     checks that every object takes exactly its bytes, with the tree of the file or the bundled one (--bundled)
    // compare <path>... [--game Name] [--pattern *] [--show 3] [--class Name]
    //     reads every object with and without its layout and compares the values
    // bench <path>... [--game Name] [--pattern *] [--rounds 5]
    //     times both ways
    // hashes <path>... [--game Name] [--pattern *] [--out file]
    //     distinct type hashes per class and version, --out also writes the trees of the files
    // layout <game> <unity version> <class> [hash]
    //     the trees of a class for each version of a game, and which one has the hash
    // checklayout <file.layout>... [--dumps <game bundle .astt>] [--map dump=GameType:version] [--all] [--unity version] [--verbose]
    //     checks the hashes and fields of layout files, and what they give against the dumps
    // synth [--game G,G2] [--class C] [--unity V] [--count 8] [--record dir | --golden dir]
    //     same as compare on random objects, see Synth
    // export <file.layout>... --game T [--version V] --out file.dump
    //     every class of a game version, in the dump format
    // bundlehashes <game bundle .astt>
    //     type hash of every tree
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("usage: AnimeStudio.LayoutCheck resolve <version>... | dump <version> <class> | trees <path>... [--game Name] [--pattern *.bundle] [--verbose]");
                return 2;
            }
            AnimeStudio.App.NativeProbing.Install();
            return args[0] switch
            {
                "resolve" => Resolve(args[1..]),
                "dump" => Dump(args[1], args[2]),
                "trees" => Trees(args[1..]),
                "read" => Read(args[1..]),
                "compare" => Compare(args[1..]),
                "bench" => Bench(args[1..]),
                "hashes" => Hashes(args[1..]),
                "layout" => ShowLayout(args[1..]),
                "checklayout" => CheckLayout(args[1..]),
                "export" => Export(args[1..]),
                "bundlehashes" => BundleHashes(args[1]),
                "synth" => Synth.Run(args[1..]),
                _ => Fail($"unknown command {args[0]}"),
            };
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine(message);
            return 2;
        }

        private static string Option(string[] args, string name, string fallback)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        private static List<string> Positional(string[] args, params string[] valued)
        {
            var list = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (valued.Contains(args[i])) { i++; continue; }
                if (!args[i].StartsWith("--")) list.Add(args[i]);
            }
            return list;
        }

        private static int Resolve(string[] versions)
        {
            var watch = Stopwatch.StartNew();
            var trees = UnityTypeTrees.Bundled;
            Console.WriteLine($"bundle loaded in {watch.ElapsedMilliseconds} ms, {trees.Versions.Count} versions ({trees.Versions[0]} to {trees.Versions[^1]})");
            foreach (var v in versions)
                Console.WriteLine($"{v} -> {trees.ResolveVersion(v) ?? "(none)"}");
            return 0;
        }

        private static int Dump(string version, string classArg)
        {
            var classes = UnityTypeTrees.Bundled.GetClasses(version);
            if (classes == null)
                return Fail($"no bundled version for {version}");
            var unityClass = int.TryParse(classArg, out var id)
                ? classes.Classes.FirstOrDefault(c => c.ClassID == id)
                : classes.Classes.FirstOrDefault(c => c.Name == classArg);
            if (unityClass == null)
                return Fail($"{UnityTypeTrees.Bundled.ResolveVersion(version)} has no class {classArg}");
            Console.WriteLine($"// {UnityTypeTrees.Bundled.ResolveVersion(version)}: {unityClass}");
            if (unityClass.Tree != null)
                Console.Write(Render(unityClass.Tree.m_Nodes));
            return 0;
        }

        private static string Render(IEnumerable<TypeTreeNode> nodes)
        {
            var sb = new StringBuilder();
            foreach (var n in nodes)
                sb.Append(new string('\t', n.m_Level)).Append(Describe(n)).Append('\n');
            return sb.ToString();
        }

        private static string Describe(TypeTreeNode n) =>
            $"{n.m_Type} {n.m_Name} // ByteSize{{{n.m_ByteSize:x}}}, Index{{{n.m_Index:x}}}, Version{{{n.m_Version:x}}}, IsArray{{{n.m_TypeFlags:x}}}, MetaFlag{{{n.m_MetaFlag:x}}}";

        private static bool SameLayout(TypeTreeNode a, TypeTreeNode b) =>
            a.m_Level == b.m_Level && a.m_Type == b.m_Type && a.m_Name == b.m_Name && a.m_ByteSize == b.m_ByteSize
            && a.m_TypeFlags == b.m_TypeFlags && (a.m_MetaFlag & 0x4000) == (b.m_MetaFlag & 0x4000);

        private static bool SameEverything(TypeTreeNode a, TypeTreeNode b) =>
            SameLayout(a, b) && a.m_Version == b.m_Version && a.m_MetaFlag == b.m_MetaFlag && a.m_Index == b.m_Index;

        private static int Trees(string[] args)
        {
            var paths = Positional(args, "--game", "--pattern");
            var pattern = Option(args, "--pattern", "*");
            var verbose = args.Contains("--verbose");
            var game = Option(args, "--game", null) is { } name ? GameManager.GetGame(name) : GameManager.GetGameByType(GameType.Normal);
            if (game == null)
                return Fail($"unknown game, expected one of: {string.Join(", ", GameManager.GetGameNames())}");

            var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, pattern, SearchOption.AllDirectories) : new[] { p }).ToArray();
            Console.WriteLine($"loading {files.Length} files as {game.Name}...");

            Logger.Default = new ConsoleLogger();
            var assetsManager = new AssetsManager { Game = game, Silent = true, ResolveDependencies = false };
            assetsManager.LoadFiles(files, mergeSplitAssets: false);

            var seen = new HashSet<(string, int, TypeTree)>();
            int identical = 0, layoutOnly = 0, differ = 0, missing = 0, filesWithTrees = 0;
            var versions = new SortedDictionary<string, string>();
            foreach (var file in assetsManager.assetsFileList)
            {
                if (file.ClassTrees == null || file.ClassTrees.Count == 0)
                    continue;
                filesWithTrees++;
                var resolved = UnityTypeTrees.Bundled.ResolveVersion(file.unityVersion);
                versions[file.unityVersion] = resolved;
                var classes = UnityTypeTrees.Bundled.GetClasses(file.unityVersion);
                foreach (var (key, tree) in file.ClassTrees)
                {
                    // negative ids are MonoBehaviour scripts
                    if (key < 0 || !seen.Add((file.unityVersion, key, tree)))
                        continue;
                    var className = ((ClassIDType)key).ToString();
                    if (classes == null || !classes.TryGet(key, out var unityClass) || unityClass.Tree == null)
                    {
                        missing++;
                        Console.WriteLine($"MISSING  {file.unityVersion} {key} {className}: not in bundled {resolved}");
                        continue;
                    }
                    var expected = unityClass.Tree.m_Nodes;
                    var actual = tree.m_Nodes;
                    var firstLayout = FirstDifference(expected, actual, SameLayout);
                    if (firstLayout < 0)
                    {
                        if (FirstDifference(expected, actual, SameEverything) < 0) identical++; else layoutOnly++;
                        continue;
                    }
                    differ++;
                    Console.WriteLine($"DIFFER   {file.unityVersion} {key} {unityClass.Name} (bundled {resolved}), first at node {firstLayout}:");
                    Console.WriteLine($"  bundled: {(firstLayout < expected.Count ? Describe(expected[firstLayout]) : "(end)")}");
                    Console.WriteLine($"  file:    {(firstLayout < actual.Count ? Describe(actual[firstLayout]) : "(end)")}");
                    if (verbose)
                    {
                        Console.WriteLine("  --- bundled\n" + Render(expected));
                        Console.WriteLine("  --- file\n" + Render(actual));
                    }
                }
            }

            Console.WriteLine();
            foreach (var (v, r) in versions)
                Console.WriteLine($"files of {v} use bundled {r ?? "(none)"}");
            Console.WriteLine($"{assetsManager.assetsFileList.Count} files, {filesWithTrees} with type trees");
            Console.WriteLine($"{identical} trees identical, {layoutOnly} same layout (only versions or other flags differ), {differ} with a different layout, {missing} not bundled");
            return differ + missing == 0 ? 0 : 1;
        }

        private static AssetsManager LoadFiles(string[] args, out Game game)
        {
            var paths = Positional(args, "--game", "--pattern", "--show");
            var pattern = Option(args, "--pattern", "*");
            game = Option(args, "--game", null) is { } name ? GameManager.GetGame(name) : GameManager.GetGameByType(GameType.Normal);
            if (game == null)
                throw new ArgumentException($"unknown game, expected one of: {string.Join(", ", GameManager.GetGameNames())}");
            var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, pattern, SearchOption.AllDirectories) : new[] { p }).ToArray();
            Console.WriteLine($"loading {files.Length} files as {game.Name}...");
            var log = args.Contains("--log");
            if (log)
            {
                Logger.Default = new ConsoleLogger();
                Logger.Flags = (LoggerEvent)~0 & ~LoggerEvent.Verbose;
            }
            var assetsManager = new AssetsManager { Game = game, Silent = !log, ResolveDependencies = false };
            assetsManager.LoadFiles(files, mergeSplitAssets: false);
            return assetsManager;
        }

        private sealed class ClassResult
        {
            public int Ok, Failed;
            public long Bytes;
            public List<string> Failures = new();
        }

        private static int Read(string[] args)
        {
            var bundledOnly = args.Contains("--bundled");
            // like Layouts: the first object of each type picks the tree when no hash does
            var fit = args.Contains("--fit");
            var show = int.Parse(Option(args, "--show", "3"));
            var assetsManager = LoadFiles(args, out var game);
            var watch = Stopwatch.StartNew();

            var results = new SortedDictionary<(string Version, int ClassID), ClassResult>();
            int skippedScripts = 0, noTree = 0, objects = 0;
            foreach (var file in assetsManager.assetsFileList)
            {
                var resolved = UnityTypeTrees.Bundled.ResolveVersion(file.unityVersion) ?? "?";
                var fitted = new Dictionary<int, (TypeTree, LayoutSource)>();
                foreach (var info in file.m_Objects)
                {
                    var reader = file.CreateObjectReader(info);
                    var type = reader.serializedType;
                    if (bundledOnly && type != null)
                        type = new SerializedType { classID = type.classID, m_OldTypeHash = type.m_OldTypeHash };
                    // only the file can have the tree of a script
                    if (info.classID == (int)ClassIDType.MonoBehaviour && !(type?.m_Type?.m_Nodes?.Count > 0))
                    {
                        skippedScripts++;
                        continue;
                    }
                    TypeTree tree;
                    LayoutSource source;
                    if (fit)
                    {
                        if (!fitted.TryGetValue(info.typeID, out var picked))
                            fitted[info.typeID] = picked = Layouts.Resolve(reader);
                        (tree, source) = picked;
                    }
                    else
                        (tree, source) = Layouts.Resolve(file.unityVersion, info.classID, type, game);
                    if (tree == null)
                    {
                        noTree++;
                        continue;
                    }
                    objects++;
                    var key = ($"{file.unityVersion.Replace("\n", "\\n")} -> {resolved} [{source}]", info.classID);
                    if (!results.TryGetValue(key, out var result))
                        results[key] = result = new ClassResult();
                    string failure = null;
                    try
                    {
                        // the core reads with the plan, the walker says where it fails
                        reader.Reset();
                        LayoutPlan.For(tree).Skip(reader, 0);
                        var read = reader.Position - reader.byteStart;
                        if (read != info.byteSize)
                            failure = $"read {read} of {info.byteSize} bytes, {info.byteSize - read} left";
                    }
                    catch (Exception e) when (e is LayoutException or EndOfStreamException)
                    {
                        try
                        {
                            TreeWalker.For(tree).Walk(reader);
                            failure = $"the plan failed but not the walker: {e.Message}";
                        }
                        catch (TreeWalker.WalkException w)
                        {
                            failure = $"{w.NodePath}: {w.Message}";
                        }
                    }
                    if (failure == null)
                    {
                        result.Ok++;
                        result.Bytes += info.byteSize;
                    }
                    else
                    {
                        result.Failed++;
                        if (result.Failures.Count < show)
                            result.Failures.Add($"{file.fileName} #{info.m_PathID}: {failure}");
                    }
                }
            }

            foreach (var ((version, classID), r) in results)
            {
                var status = r.Failed == 0 ? "ok  " : "FAIL";
                Console.WriteLine($"{status} {version} {classID} {(ClassIDType)classID}: {r.Ok} ok, {r.Failed} failed");
                foreach (var f in r.Failures)
                    Console.WriteLine($"       {f}");
            }
            var failedObjects = results.Values.Sum(r => r.Failed);
            Console.WriteLine();
            Console.WriteLine($"{assetsManager.assetsFileList.Count} files, {objects} objects walked in {watch.ElapsedMilliseconds} ms: {objects - failedObjects} ok, {failedObjects} failed");
            Console.WriteLine($"{results.Count(r => r.Value.Failed > 0)} of {results.Count} classes with failures; {skippedScripts} script objects without a tree skipped, {noTree} objects with no bundled tree");
            return failedObjects == 0 ? 0 : 1;
        }

        private static readonly Newtonsoft.Json.JsonSerializerSettings jsonSettings = new()
        {
            ReferenceLoopHandling = Newtonsoft.Json.ReferenceLoopHandling.Ignore,
            Formatting = Newtonsoft.Json.Formatting.None,
        };

        private static int Compare(string[] args)
        {
            var show = int.Parse(Option(args, "--show", "3"));
            var onlyClass = Option(args, "--class", null);
            var assetsManager = LoadFiles(args, out _);

            var results = new SortedDictionary<(string Version, ClassIDType Type), ClassResult>();
            long legacyTicks = 0, layoutTicks = 0;
            int compared = 0;
            foreach (var file in assetsManager.assetsFileList)
            {
                foreach (var info in file.m_Objects)
                {
                    if (!Enum.IsDefined(typeof(ClassIDType), info.classID))
                        continue;
                    var type = (ClassIDType)info.classID;
                    if (!Layouts.IsMigrated(type) || (onlyClass != null && type.ToString() != onlyClass))
                        continue;
                    var key = (file.unityVersion, type);
                    if (!results.TryGetValue(key, out var result))
                        results[key] = result = new ClassResult();
                    compared++;

                    string failure = null;
                    Layouts.Enabled = false;
                    var start = Stopwatch.GetTimestamp();
                    string legacyJson;
                    try
                    {
                        legacyJson = Newtonsoft.Json.JsonConvert.SerializeObject(ObjectFactory.Create(file.CreateObjectReader(info)), jsonSettings);
                    }
                    catch (Exception e)
                    {
                        legacyJson = $"(the old reader threw: {e.GetType().Name}: {e.Message})";
                    }
                    legacyTicks += Stopwatch.GetTimestamp() - start;

                    Layouts.Enabled = true;
                    var reader = file.CreateObjectReader(info);
                    start = Stopwatch.GetTimestamp();
                    AnimeStudio.Object obj = null;
                    try
                    {
                        obj = ObjectFactory.Create(reader);
                    }
                    catch (Exception e)
                    {
                        failure = $"the layout reader threw: {e.GetType().Name}: {e.Message}";
                    }
                    layoutTicks += Stopwatch.GetTimestamp() - start;

                    if (failure == null && (reader.LegacyOnly || !reader.Fields.IsActive))
                        failure = reader.LegacyOnly ? "fell back to the old reader (layout failed)" : "not read through a layout (no tree)";
                    if (failure == null)
                    {
                        // What is left has to fit in the object.
                        try
                        {
                            reader.Fields.Finish();
                            var read = reader.Position - reader.byteStart;
                            if (read != info.byteSize)
                                failure = $"layout took {read} of {info.byteSize} bytes";
                        }
                        catch (LayoutException e)
                        {
                            failure = $"layout overruns the object: {e.Message}";
                        }
                    }
                    if (failure == null)
                    {
                        var layoutJson = Newtonsoft.Json.JsonConvert.SerializeObject(obj, jsonSettings);
                        // See Synth.
                        if (layoutJson != legacyJson && !Synth.SameReading(legacyJson, layoutJson, out var conflict))
                            failure = $"values differ: {conflict}";
                    }

                    if (failure == null)
                    {
                        result.Ok++;
                    }
                    else
                    {
                        result.Failed++;
                        if (result.Failures.Count < show)
                            result.Failures.Add($"{file.fileName} #{info.m_PathID}: {failure}");
                    }
                }
            }

            foreach (var ((version, type), r) in results)
            {
                Console.WriteLine($"{(r.Failed == 0 ? "ok  " : "FAIL")} {version} {type}: {r.Ok} same, {r.Failed} failed");
                foreach (var f in r.Failures)
                    Console.WriteLine($"       {f}");
            }
            var failed = results.Values.Sum(r => r.Failed);
            Console.WriteLine();
            Console.WriteLine($"{compared} objects compared: {compared - failed} same, {failed} failed");
            Console.WriteLine($"old reader {Stopwatch.GetElapsedTime(0, legacyTicks).TotalMilliseconds:F0} ms, layout reader {Stopwatch.GetElapsedTime(0, layoutTicks).TotalMilliseconds:F0} ms (both include building the object)");
            return failed == 0 ? 0 : 1;
        }

        private static int Bench(string[] args)
        {
            var rounds = int.Parse(Option(args, "--rounds", "5"));
            var assetsManager = LoadFiles(args, out _);
            var objects = assetsManager.assetsFileList
                .SelectMany(f => f.m_Objects.Select(o => (File: f, Info: o)))
                .Where(o => Enum.IsDefined(typeof(ClassIDType), o.Info.classID) && Layouts.IsMigrated((ClassIDType)o.Info.classID))
                .ToList();
            var bytes = objects.Sum(o => (long)o.Info.byteSize);
            Console.WriteLine($"{objects.Count} objects, {bytes / 1024.0 / 1024.0:F1} MB");

            double Pass(bool layouts)
            {
                Layouts.Enabled = layouts;
                var start = Stopwatch.GetTimestamp();
                foreach (var (file, info) in objects)
                    ObjectFactory.Create(file.CreateObjectReader(info));
                return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }

            // The first rounds decode the blocks and compile the code.
            Pass(false);
            Pass(true);
            var legacy = new List<double>();
            var layout = new List<double>();
            for (int r = 0; r < rounds; r++)
            {
                legacy.Add(Pass(false));
                layout.Add(Pass(true));
            }
            legacy.Sort();
            layout.Sort();
            Console.WriteLine($"old reader:    median {legacy[rounds / 2]:F0} ms (min {legacy[0]:F0})");
            Console.WriteLine($"layout reader: median {layout[rounds / 2]:F0} ms (min {layout[0]:F0}), {layout[rounds / 2] / legacy[rounds / 2]:F2}x the old one");
            return 0;
        }

        private static int Hashes(string[] args)
        {
            var output = Option(args, "--out", null);
            var assetsManager = LoadFiles(args.Where((a, i) => a != "--out" && (i == 0 || args[i - 1] != "--out")).ToArray(), out var game);
            var counts = new SortedDictionary<(string Version, int ClassID, string Hash), int>();
            var trees = new Dictionary<string, (string Version, int ClassID, TypeTree Tree)>();
            foreach (var file in assetsManager.assetsFileList)
            {
                foreach (var info in file.m_Objects)
                {
                    // parking a file drops the types, GetReader restores them
                    var type = info.serializedType ?? file.CreateObjectReader(info).serializedType;
                    if (type?.m_OldTypeHash == null || type.m_ScriptTypeIndex >= 0)
                        continue;
                    var hash = Convert.ToHexString(type.m_OldTypeHash);
                    var key = (file.unityVersion, info.classID, hash);
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                    if (type.m_Type?.m_Nodes?.Count > 0)
                        trees.TryAdd(hash, (file.unityVersion, info.classID, type.m_Type));
                }
            }
            int same = 0, differ = 0, own = 0, sameOwn = 0;
            foreach (var group in counts.GroupBy(c => (c.Key.Version, c.Key.ClassID)))
            {
                var bundled = UnityTypeTrees.Bundled.GetClasses(group.Key.Version);
                UnityClass unityClass = null;
                var name = bundled != null && bundled.TryGet(group.Key.ClassID, out unityClass) ? unityClass.Name : ((ClassIDType)group.Key.ClassID).ToString();
                var bundledHash = unityClass?.Tree != null ? Convert.ToHexString(TypeTreeHash.Compute(unityClass.Tree)) : null;
                var parts = new List<string>();
                foreach (var g in group)
                {
                    string verdict;
                    if (g.Key.Hash == bundledHash) { verdict = "= unity"; same++; }
                    else { verdict = bundledHash == null ? "not in unity" : "differs from unity"; differ++; }
                    var hashBytes = Convert.FromHexString(g.Key.Hash);
                    var (_, source) = Layouts.Resolve(group.Key.Version, group.Key.ClassID, new SerializedType { classID = group.Key.ClassID, m_OldTypeHash = hashBytes }, game);
                    verdict += $", read as {source}";
                    if (trees.TryGetValue(g.Key.Hash, out var t))
                    {
                        own++;
                        var ownHash = Convert.ToHexString(TypeTreeHash.Compute(t.Tree));
                        if (ownHash == g.Key.Hash) sameOwn++; else verdict += $", own tree hashes to {ownHash}";
                    }
                    parts.Add($"{g.Key.Hash} x{g.Value} ({verdict})");
                }
                Console.WriteLine($"{group.Key.Version.Replace("\n", "\\n")} {group.Key.ClassID} {name}: {string.Join(", ", parts)}");
            }
            Console.WriteLine($"{same} hashes equal to the bundled Unity tree's, {differ} different; {sameOwn} of {own} trees carried by files hash to their stored hash");
            if (output != null)
            {
                using var writer = new StreamWriter(output);
                foreach (var (hash, (version, classID, tree)) in trees)
                {
                    writer.WriteLine($"// hash {hash} {version} {classID}");
                    writer.Write(Render(tree.m_Nodes));
                }
                Console.WriteLine($"{trees.Count} trees written to {output}");
            }
            return 0;
        }

        private static int ShowLayout(string[] args)
        {
            var game = GameManager.GetGame(args[0]);
            if (game == null)
                return Fail($"unknown game, expected one of: {string.Join(", ", GameManager.GetGameNames())}");
            var unity = UnityTypeTrees.Bundled.GetClasses(args[1]);
            var layouts = GameLayout.For(game);
            if (!TryClassID(args[2], unity, layouts, out var classID))
                return Fail($"no class {args[2]}");
            var wanted = args.Length > 3 ? args[3].ToUpperInvariant() : null;
            string Verdict(string hash) => wanted == null ? "" : hash == wanted ? " (matches)" : $" (wanted {wanted})";
            Console.WriteLine($"// {game.Name}, Unity {UnityTypeTrees.Bundled.ResolveVersion(args[1])}, layout files: {string.Join(", ", layouts.Select(l => l.Name))}");
            var candidates = GameLayout.CandidatesFor(game.Type, args[1], classID);
            foreach (var candidate in candidates)
            {
                var hash = Convert.ToHexString(TypeTreeHash.Compute(candidate.Tree));
                Console.WriteLine($"// {(candidate.Changed ? "" : "unchanged, ")}versions {(candidate.Versions.Count == 0 ? "(all)" : string.Join(" ", candidate.Versions))}: hash {hash}{Verdict(hash)}");
                Console.Write(Render(candidate.Tree.m_Nodes));
            }
            if (candidates.Length == 0)
            {
                var tree = unity != null && unity.TryGet(classID, out var c) ? c.Tree : null;
                if (tree == null)
                    return Fail("the game changes nothing in it and Unity doesn't have it");
                var hash = Convert.ToHexString(TypeTreeHash.Compute(tree));
                Console.WriteLine($"// unchanged by the game: hash {hash}{Verdict(hash)}");
                Console.Write(Render(tree.m_Nodes));
            }
            return 0;
        }

        private static bool TryClassID(string name, UnityClassTable unity, IEnumerable<GameLayout> layouts, out int classID)
        {
            if (int.TryParse(name, out classID))
                return true;
            var found = unity?.Classes.FirstOrDefault(c => c.Name == name);
            var added = layouts.SelectMany(l => l.NewClasses).FirstOrDefault(c => c.Name == name);
            classID = found?.ClassID ?? added.ClassID;
            return found != null || added.Name != null;
        }

        private static GameLayout.Context[] Contexts(IReadOnlyList<GameLayout> layouts, string game, string unity) =>
            GameLayout.ContextsFor(layouts, game, unity);

        private static int CheckLayout(string[] args)
        {
            var paths = Positional(args, "--dumps", "--map", "--unity");
            var layouts = GameLayout.Order(paths.Select(p => GameLayout.Parse(File.ReadAllText(p), Path.GetFileName(p)))).ToList();
            var unityVersion = Option(args, "--unity", null) ?? layouts.Select(l => l.UnityBase).FirstOrDefault(u => u != null);
            if (unityVersion == null)
                return Fail("no unity line in the layout files, give one with --unity");
            var unity = UnityTypeTrees.Bundled.GetClasses(unityVersion);
            var games = layouts.SelectMany(l => l.Games).Distinct().ToList();
            var problems = 0;

            foreach (var layout in layouts)
                foreach (var assertion in layout.Assertions)
                {
                    if (!TryClassID(assertion.ClassName, unity, layouts, out var classID))
                    {
                        Console.WriteLine($"FAIL {layout.Name}:{assertion.Line} no class {assertion.ClassName}");
                        problems++;
                        continue;
                    }
                    var seen = new List<string>();
                    var matched = new List<string>();
                    foreach (var game in games)
                        foreach (var context in Contexts(layouts, game, unityVersion))
                        {
                            if (!assertion.Condition.Holds(context))
                                continue;
                            var (tree, _) = GameLayout.Build(layouts, unity, classID, context);
                            var label = context.Label;
                            seen.Add(label);
                            if (tree != null && Convert.ToHexString(TypeTreeHash.Of(tree)) == assertion.Hash)
                                matched.Add(label);
                        }
                    if (matched.Count > 0)
                        Console.WriteLine($"ok   {layout.Name}:{assertion.Line} {assertion.ClassName} {assertion.Hash}: {string.Join(", ", matched)}");
                    else
                    {
                        problems++;
                        Console.WriteLine($"FAIL {layout.Name}:{assertion.Line} {assertion.ClassName} {assertion.Hash}: no tree hashes to it ({(seen.Count == 0 ? "the condition holds nowhere" : string.Join(", ", seen))})");
                    }
                }

            // Builds every class for every version, to find operations on fields that don't exist.
            var changedClasses = layouts.SelectMany(l => l.Patched).Distinct().ToList();
            var changedStructs = layouts.SelectMany(l => l.PatchedStructs).ToHashSet();
            var targets = unity.Classes.Where(c => !c.IsAbstract && c.Tree != null && (Chain(unity, c).Any(changedClasses.Contains) || c.Tree.m_Nodes.Any(n => changedStructs.Contains(n.m_Type)))).Select(c => c.ClassID)
                .Concat(layouts.SelectMany(l => l.NewClasses).Select(c => c.ClassID)).Distinct().ToList();
            foreach (var game in games)
                foreach (var context in Contexts(layouts, game, unityVersion))
                    foreach (var classID in targets)
                        GameLayout.Build(layouts, unity, classID, context);
            foreach (var ((file, line), what) in GameLayout.MissingAnchors.Where(m => layouts.Any(l => l.Name == m.Key.File)).OrderBy(m => m.Key.File).ThenBy(m => m.Key.Line))
            {
                problems++;
                Console.WriteLine($"FAIL {file}:{line} {what}");
            }

            if (Option(args, "--dumps", null) is { } dumpsPath)
                problems += CheckDumps(layouts, unity, unityVersion, dumpsPath, args, args.Contains("--all"));
            Console.WriteLine(problems == 0 ? "no problems" : $"{problems} problems");
            return problems == 0 ? 0 : 1;
        }

        private static IEnumerable<string> Chain(UnityClassTable unity, UnityClass c)
        {
            var byName = unity.Classes.ToDictionary(x => x.Name);
            for (var x = c; x != null; x = x.BaseName != null && byName.TryGetValue(x.BaseName, out var b) ? b : null)
                yield return x.Name;
        }

        // Compares a bundle of game type trees (same format as unity.astt) with what the layouts give. Dump versions match by number, or with --map.
        private static int CheckDumps(List<GameLayout> layouts, UnityClassTable unity, string unityVersion, string bundlePath, string[] args, bool all)
        {
            UnityTypeTrees bundle;
            using (var stream = File.OpenRead(bundlePath))
                bundle = UnityTypeTrees.Load(stream);
            var maps = new Dictionary<string, (string Game, string Version)>();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--map")
                {
                    var (name, target) = (args[i + 1][..args[i + 1].IndexOf('=')], args[i + 1][(args[i + 1].IndexOf('=') + 1)..]);
                    var colon = target.IndexOf(':');
                    maps[name] = colon < 0 ? (target, null) : (target[..colon], target[(colon + 1)..]);
                }
            var games = layouts.SelectMany(l => l.Games).Distinct().ToList();
            var changedClasses = layouts.SelectMany(l => l.Patched).ToHashSet();
            var changedStructs = layouts.SelectMany(l => l.PatchedStructs).ToHashSet();

            static bool SameNumbers(string a, string b)
            {
                var x = a.Split('.').Select(s => int.TryParse(s, out var n) ? n : -1).ToList();
                var y = b.Split('.').Select(s => int.TryParse(s, out var n) ? n : -1).ToList();
                while (x.Count < y.Count) x.Add(0);
                while (y.Count < x.Count) y.Add(0);
                return x.SequenceEqual(y) && !x.Contains(-1);
            }

            int ok = 0, wrong = 0, dumpOnly = 0, versionsOnly = 0;
            var wrongByClass = new SortedDictionary<string, List<string>>();
            var dumpOnlyByClass = new SortedDictionary<string, List<string>>();
            foreach (var dumpVersion in bundle.Versions)
            {
                GameLayout.Context? found = null;
                if (maps.TryGetValue(dumpVersion, out var map))
                    found = Contexts(layouts, map.Game, unityVersion).FirstOrDefault(c => c.IsDefault && c.Version == map.Version);
                else
                    foreach (var game in games)
                        foreach (var context in Contexts(layouts, game, unityVersion))
                            if (found == null && context.IsDefault && context.Version != null && SameNumbers(context.Version, dumpVersion))
                                found = context;
                if (found is not { } ctx || ctx.Game == null)
                {
                    Console.WriteLine($"SKIP dump {dumpVersion}: no game type version for it (--map {dumpVersion}=GameType:version)");
                    continue;
                }
                var label = ctx.Label;
                foreach (var c in bundle.GetTablesOfVersion(dumpVersion).Classes)
                {
                    if (c.IsAbstract || c.Tree == null)
                        continue;
                    var (tree, changed) = GameLayout.Build(layouts, unity, c.ClassID, ctx);
                    var dumpHash = Convert.ToHexString(TypeTreeHash.Of(c.Tree));
                    var ours = tree == null ? null : Convert.ToHexString(TypeTreeHash.Of(tree));
                    if (ours == dumpHash)
                    {
                        ok++;
                        continue;
                    }
                    // dumps without node versions have guessed ones
                    if (tree != null && tree.m_Nodes.Count == c.Tree.m_Nodes.Count && tree.m_Nodes.Zip(c.Tree.m_Nodes).All(p => SameLayout(p.First, p.Second)))
                    {
                        versionsOnly++;
                        if (args.Contains("--verbose"))
                            Console.WriteLine($"VERS {c.ClassID} {c.Name}: {label}");
                        continue;
                    }
                    var covered = changed || (unity.TryGet(c.ClassID, out var uc) && (Chain(unity, uc).Any(changedClasses.Contains) || c.Tree.m_Nodes.Any(n => changedStructs.Contains(n.m_Type))));
                    var list = covered || all ? wrongByClass : dumpOnlyByClass;
                    if (covered || all) wrong++; else dumpOnly++;
                    var key = $"{c.ClassID} {c.Name}";
                    if (!list.TryGetValue(key, out var versions))
                        list[key] = versions = new List<string>();
                    versions.Add(label);
                }
            }
            foreach (var (name, versions) in wrongByClass)
                Console.WriteLine($"DIFF {name}: {string.Join(", ", versions)}");
            if (dumpOnlyByClass.Count > 0)
                Console.WriteLine($"{dumpOnlyByClass.Count} classes the layout files don't change differ in the dumps (dump-only knowledge): {string.Join(", ", dumpOnlyByClass.Keys.Take(15))}{(dumpOnlyByClass.Count > 15 ? ", ..." : "")}");
            Console.WriteLine($"dumps: {ok} class trees as the layouts give them, {versionsOnly} with only node versions different, {wrong} different in changed classes, {dumpOnly} in classes no layout file changes");
            return wrongByClass.Count;
        }

        private static int BundleHashes(string bundlePath)
        {
            UnityTypeTrees bundle;
            using (var stream = File.OpenRead(bundlePath))
                bundle = UnityTypeTrees.Load(stream);
            foreach (var version in bundle.Versions)
                foreach (var c in bundle.GetTablesOfVersion(version).Classes)
                    if (!c.IsAbstract && c.Tree != null)
                        Console.WriteLine($"{version} {c.ClassID} {c.Name} {Convert.ToHexString(TypeTreeHash.Of(c.Tree))}");
            return 0;
        }

        // export, to compare dumps with it.
        private static int Export(string[] args)
        {
            var paths = Positional(args, "--game", "--version", "--out");
            var layouts = GameLayout.Order(paths.Select(p => GameLayout.Parse(File.ReadAllText(p), Path.GetFileName(p)))).ToList();
            var unityVersion = layouts.Select(l => l.UnityBase).First(u => u != null);
            var unity = UnityTypeTrees.Bundled.GetClasses(unityVersion);
            var game = Option(args, "--game", null) ?? layouts[0].Games[0];
            var version = Option(args, "--version", null);
            var context = Contexts(layouts, game, unityVersion).Where(c => c.IsDefault && (version == null || c.Version == version)).LastOrDefault();
            if (context.Game == null)
                return Fail($"{game} has no version {version}");
            using var writer = new StreamWriter(Option(args, "--out", null) ?? throw new ArgumentException("--out"));
            var byName = unity.Classes.ToDictionary(c => c.Name);
            foreach (var c in unity.Classes)
            {
                if (c.IsAbstract || c.Tree == null)
                    continue;
                writer.WriteLine($"// classID{{{c.ClassID}}}: {string.Join(" <- ", Chain(unity, c))}");
                var (tree, _) = GameLayout.Build(layouts, unity, c.ClassID, context);
                writer.Write(Render(tree.m_Nodes));
            }
            return 0;
        }

        private static string FirstTextDifference(string a, string b)
        {
            var n = Math.Min(a.Length, b.Length);
            var i = 0;
            while (i < n && a[i] == b[i])
                i++;
            var from = Math.Max(0, i - 40);
            string Around(string s) => s.Substring(from, Math.Min(s.Length - from, 100));
            return $"char {i}\n         old:    {Around(a)}\n         layout: {Around(b)}";
        }

        private static int FirstDifference(List<TypeTreeNode> a, List<TypeTreeNode> b, Func<TypeTreeNode, TypeTreeNode, bool> same)
        {
            var n = Math.Min(a.Count, b.Count);
            for (int i = 0; i < n; i++)
                if (!same(a[i], b[i]))
                    return i;
            return a.Count == b.Count ? -1 : n;
        }
    }
}
