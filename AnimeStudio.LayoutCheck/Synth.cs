using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AnimeStudio.LayoutCheck
{
    // Reads random objects, for the games without files to test on.
    //
    // synth [--game G,G2] [--class C,C2] [--unity V,V2] [--count 8] [--show 3] [--record dir | --golden dir | --consumed]
    //
    // Makes objects from every tree the layouts give a class, one per game version, and puts them in a serialized file
    // with type hashes and no type trees, like the ones of games.
    //   (default)       reads them with and without the layout and compares the values
    //   --record dir    writes the values read without the layout
    //   --golden dir    compares the values with recorded ones
    //   --consumed      only checks that reading without the layout stays in the object
    // The random seed is fixed, so recorded values stay valid.
    //
    // Random values can send a decoder into an endless loop. An object taking more than 2 GB or 20 s is added to
    // runaway.txt and the process exits with 3, the next run skips it.
    public static class Synth
    {
        private static readonly Newtonsoft.Json.JsonSerializerSettings jsonSettings = new()
        {
            ReferenceLoopHandling = Newtonsoft.Json.ReferenceLoopHandling.Ignore,
            Formatting = Newtonsoft.Json.Formatting.None,
            ContractResolver = new FieldsOnly(),
        };

        // only the public fields, properties are computed from them and some decode whole clips
        private sealed class FieldsOnly : Newtonsoft.Json.Serialization.DefaultContractResolver
        {
            protected override IList<Newtonsoft.Json.Serialization.JsonProperty> CreateProperties(Type type, Newtonsoft.Json.MemberSerialization memberSerialization) =>
                base.CreateProperties(type, memberSerialization).Where(p => p.DeclaringType.GetField(p.UnderlyingName) != null).ToList();
        }

        private static readonly string[] SampledMinors = { "5.6.", "2017.4.", "2018.4.", "2019.4.", "2020.3.", "2021.3.", "2022.3.", "2023.2.", "6000.0.", "6000.2." };

        private static bool Trace;
        private static string Only;
        private static string runawayPath;
        private static HashSet<string> runaways = new();
        private static volatile string current;
        private static long currentStart;

        public static int Run(string[] args)
        {
            Trace = args.Contains("--trace");
            Only = Option(args, "--only", null);
            if (args.Contains("--log"))
            {
                Logger.Default = new ConsoleLogger();
                Logger.Flags = (LoggerEvent)~0 & ~LoggerEvent.Verbose;
            }
            var count = int.Parse(Option(args, "--count", "8"));
            var show = int.Parse(Option(args, "--show", "3"));
            var record = Option(args, "--record", null);
            var golden = Option(args, "--golden", null);
            var consumed = args.Contains("--consumed");
            var classFilter = Option(args, "--class", null)?.Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
            var games = Option(args, "--game", null)?.Split(',') ?? DefaultGames();
            var unityFilter = Option(args, "--unity", null)?.Split(',');
            if (record != null)
                Directory.CreateDirectory(record);
            var reviewed = Option(args, "--accepted", golden ?? record ?? Path.Combine("tools", "typetrees", "golden"));
            runawayPath = Path.Combine(record ?? golden ?? reviewed, "runaway.txt");
            if (File.Exists(runawayPath))
                runaways = File.ReadAllLines(runawayPath).ToHashSet();
            LoadRules(Path.Combine(reviewed, "accepted.txt"));
            StartWatchdog();

            var classes = Enum.GetValues<ClassIDType>().Distinct()
                .Where(t => ObjectFactory.ClassOf(t) != typeof(AnimeStudio.Object))
                .Where(t => classFilter == null || classFilter.Contains(t.ToString()))
                .ToArray();

            int same = 0, differ = 0, contexts = 0, added = 0, oldThrew = 0, skipped = 0, bothThrew = 0, accepted = 0;
            foreach (var gameName in games)
            {
                var game = GameManager.GetGame(gameName);
                if (game == null)
                    return Fail($"unknown game {gameName}");
                Console.Error.WriteLine($"{game.Name}...");
                foreach (var unity in unityFilter ?? UnityVersionsOf(game))
                {
                    foreach (var type in classes)
                    {
                        var trees = TreesFor(game, unity, (int)type);
                        if (trees.Count == 0)
                            continue;
                        contexts++;
                        var key = $"{game.Name} {unity} {type}";
                        var result = consumed ? RunConsumed(game, unity, type, trees, count) : RunContext(game, unity, type, trees, count, record, golden);
                        same += result.Same;
                        differ += result.Failures.Count;
                        added += result.Added;
                        skipped += result.Skipped;
                        oldThrew += result.OldThrew;
                        bothThrew += result.BothThrew;
                        accepted += result.Accepted;
                        if (args.Contains("--notes"))
                            foreach (var note in result.Notes.Concat(result.AcceptedNotes).Take(show))
                                Console.WriteLine($"note {key}: {note}");
                        if (result.Failures.Count > 0)
                        {
                            Console.WriteLine($"FAIL {key} ({trees.Count} trees): {result.Same} same, {result.Failures.Count} differ");
                            foreach (var failure in result.Failures.Take(show))
                                Console.WriteLine($"     {failure}");
                        }
                    }
                }
            }
            Console.WriteLine($"{contexts} game/version/class contexts, {same + differ + accepted} objects: {same} same ({added} with fields the old reader left null now read, {oldThrew} the old reader threw on, {bothThrew} both threw), {accepted} accepted differences, {differ} differ, {skipped} skipped (runaway)");
            return differ == 0 ? 0 : 1;
        }

        private static string[] DefaultGames()
        {
            var names = new List<string> { "Normal" };
            foreach (var layout in GameLayout.All)
                foreach (var g in layout.Games)
                    if (g != "*" && !names.Contains(g))
                        names.Add(g);
            names.Add("AFKJourney");
            return names.ToArray();
        }

        private static IEnumerable<string> UnityVersionsOf(Game game)
        {
            var own = GameLayout.For(game).Select(l => l.UnityBase).Where(v => v != null).Distinct().ToArray();
            if (own.Length > 0)
                return own;
            var bundled = UnityTypeTrees.Bundled.Versions;
            return SampledMinors.Select(m => bundled.LastOrDefault(v => v.StartsWith(m, StringComparison.Ordinal))).Where(v => v != null);
        }

        private static List<TypeTree> TreesFor(Game game, string unity, int classID)
        {
            var candidates = GameLayout.CandidatesFor(game.Type, unity, classID);
            if (candidates.Length > 0)
            {
                foreach (var c in candidates)
                    treeVersions.AddOrUpdate(c.Tree, c.Versions.Count > 0 ? c.Versions : new List<string> { "unity" });
                return candidates.Select(c => c.Tree).ToList();
            }
            var classes = UnityTypeTrees.Bundled.GetClasses(unity);
            if (classes != null && classes.TryGet(classID, out var unityClass) && !unityClass.IsAbstract && unityClass.Tree != null)
            {
                treeVersions.AddOrUpdate(unityClass.Tree, new List<string> { "unity" });
                return new List<TypeTree> { unityClass.Tree };
            }
            return new List<TypeTree>();
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TypeTree, List<string>> treeVersions = new();

        // Accepted differences, one rule per line in accepted.txt: games unity classes trees # reason
        // Each is * or a comma list. Unity versions match by prefix, trees by hash or version ("2.5", "noblob", "unity").
        private sealed record Rule(string[] Games, string[] Unity, string[] Classes, string[] Trees, string Reason);

        private static List<Rule> rules = new();

        private static void LoadRules(string path)
        {
            if (!File.Exists(path))
                return;
            foreach (var raw in File.ReadAllLines(path))
            {
                var hash = raw.IndexOf('#');
                var reason = hash < 0 ? "" : raw[(hash + 1)..].Trim();
                var parts = (hash < 0 ? raw : raw[..hash]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0)
                    continue;
                if (parts.Length != 4)
                    throw new InvalidDataException($"{path}: expected games unity classes trees # reason, got \"{raw}\"");
                rules.Add(new Rule(parts[0].Split(','), parts[1].Split(','), parts[2].Split(','), parts[3].Split(','), reason));
            }
        }

        private static string Accepted(Game game, string unity, ClassIDType type, TypeTree tree)
        {
            var hash = Convert.ToHexString(TypeTreeHash.Of(tree));
            var versions = treeVersions.TryGetValue(tree, out var v) ? v : new List<string>();
            foreach (var rule in rules)
            {
                if (!rule.Games.Any(g => g == "*" || g == game.Name))
                    continue;
                if (!rule.Unity.Any(u => u == "*" || unity.StartsWith(u, StringComparison.Ordinal)))
                    continue;
                if (!rule.Classes.Any(c => c == "*" || c == type.ToString()))
                    continue;
                if (rule.Trees.Any(t => t == "*" || t == hash || versions.Any(label => label == t || label.StartsWith(t + " ", StringComparison.Ordinal) || label.EndsWith(" " + t, StringComparison.Ordinal))))
                    return rule.Reason;
            }
            return null;
        }

        private sealed class Result
        {
            public int Same;
            public int Added, OldThrew, Skipped, BothThrew, Accepted;
            public List<string> AcceptedNotes = new();
            public List<string> Failures = new();
            public List<string> Notes = new();
        }

        // Added: the layout also reads fields left null without it, OldThrew: only reads with the layout
        private enum Outcome { Same, Added, OldThrew, BothThrew, Conflict }

        public static bool SameReading(string then, string now, out string conflict) =>
            CompareValues(Lines(then), Lines(now), out conflict) is Outcome.Same or Outcome.Added;

        private static Outcome CompareValues(string then, string now, out string conflict)
        {
            conflict = null;
            if (then == now)
                return Outcome.Same;
            var thenThrew = then.StartsWith("(threw", StringComparison.Ordinal);
            var nowThrew = now.StartsWith("(threw", StringComparison.Ordinal);
            if (thenThrew && !nowThrew)
                return Outcome.OldThrew;
            // random values can make both throw, with different messages
            if (thenThrew && nowThrew)
                return Outcome.BothThrew;
            if (nowThrew)
            {
                conflict = $"old {Short(then)} new {Short(now)}";
                return Outcome.Conflict;
            }
            Split(then, out var thenJson, out var thenRes);
            Split(now, out var nowJson, out var nowRes);
            if (thenRes != nowRes)
            {
                conflict = $"resource bytes differ: old {Short(thenRes)} new {Short(nowRes)}";
                return Outcome.Conflict;
            }
            var added = false;
            if (!Same(Newtonsoft.Json.Linq.JToken.Parse(thenJson), Newtonsoft.Json.Linq.JToken.Parse(nowJson), "", ref added, ref conflict))
                return Outcome.Conflict;
            return added ? Outcome.Added : Outcome.Same;
        }

        private static void Split(string value, out string json, out string resources)
        {
            var end = value.LastIndexOf('}');
            json = end < 0 ? value : value[..(end + 1)];
            resources = end < 0 ? "" : value[(end + 1)..];
        }

        private static bool Same(Newtonsoft.Json.Linq.JToken a, Newtonsoft.Json.Linq.JToken b, string path, ref bool added, ref string conflict)
        {
            if (a.Type == Newtonsoft.Json.Linq.JTokenType.Null && b.Type != Newtonsoft.Json.Linq.JTokenType.Null)
            {
                added = true;
                return true;
            }
            if (NowReadEverywhere.Contains(path[(path.LastIndexOf('.') + 1)..]) && a.Type == Newtonsoft.Json.Linq.JTokenType.Boolean && !(bool)a)
            {
                added |= !Newtonsoft.Json.Linq.JToken.DeepEquals(a, b);
                return true;
            }
            if (a is Newtonsoft.Json.Linq.JObject oa && b is Newtonsoft.Json.Linq.JObject ob)
            {
                foreach (var property in oa.Properties())
                {
                    if (!ob.TryGetValue(property.Name, out var other))
                    {
                        conflict = $"{path}.{property.Name} missing";
                        return false;
                    }
                    if (!Same(property.Value, other, $"{path}.{property.Name}", ref added, ref conflict))
                        return false;
                }
                return true;
            }
            if (a is Newtonsoft.Json.Linq.JArray aa && b is Newtonsoft.Json.Linq.JArray ab)
            {
                if (aa.Count != ab.Count)
                {
                    conflict = $"{path}: {aa.Count} elements, now {ab.Count}";
                    return false;
                }
                for (int i = 0; i < aa.Count; i++)
                    if (!Same(aa[i], ab[i], $"{path}[{i}]", ref added, ref conflict))
                        return false;
                return true;
            }
            if (!Newtonsoft.Json.Linq.JToken.DeepEquals(a, b))
            {
                conflict = $"{path}: {Short(a.ToString(Newtonsoft.Json.Formatting.None))}, now {Short(b.ToString(Newtonsoft.Json.Formatting.None))}";
                return false;
            }
            return true;
        }

        // without a layout m_DirtyAABB is only read for GI, ZZZ, HYG and Endfield
        private static readonly HashSet<string> NowReadEverywhere = new() { "m_DirtyAABB" };

        private static string Short(string s) => s.Length <= 120 ? s : s[..120] + "...";

        private static void Count(Result result, Outcome outcome, string label, string conflict, string accepted)
        {
            switch (outcome)
            {
                case Outcome.Same: result.Same++; break;
                case Outcome.Added: result.Same++; result.Added++; break;
                case Outcome.OldThrew: result.Same++; result.OldThrew++; result.Notes.Add($"{label}: the old reader threw, the new one read it"); break;
                case Outcome.BothThrew: result.Same++; result.BothThrew++; break;
                default:
                    if (accepted != null)
                    {
                        result.Accepted++;
                        result.AcceptedNotes.Add($"{label}: {conflict} -- accepted: {accepted}");
                    }
                    else
                        result.Failures.Add($"{label}: {conflict}");
                    break;
            }
        }

        // label <tab> value per object, a value with line breaks continues on the next lines
        private static Dictionary<string, string> ReadGolden(string path)
        {
            var values = new Dictionary<string, string>();
            string label = null;
            foreach (var line in File.ReadAllLines(path))
            {
                var tab = line.IndexOf('\t');
                if (tab > 0 && System.Text.RegularExpressions.Regex.IsMatch(line[..tab], "^[0-9A-F]{32}#[0-9]+$"))
                {
                    label = line[..tab];
                    values[label] = line[(tab + 1)..];
                }
                else if (label != null)
                {
                    values[label] += "\n" + line;
                }
            }
            return values;
        }

        private static string Lines(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n');

        private static void StartWatchdog()
        {
            var thread = new System.Threading.Thread(() =>
            {
                while (true)
                {
                    System.Threading.Thread.Sleep(100);
                    var key = current;
                    if (key == null)
                        continue;
                    var seconds = System.Diagnostics.Stopwatch.GetElapsedTime(currentStart).TotalSeconds;
                    var memory = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                    if (memory > 2L << 30 || seconds > 20)
                    {
                        File.AppendAllText(runawayPath, key + Environment.NewLine);
                        Console.Error.WriteLine($"runaway: {key} ({memory >> 20} MB, {seconds:F0} s), run again to skip it");
                        Environment.Exit(3);
                    }
                }
            })
            { IsBackground = true };
            thread.Start();
        }

        private static List<(int Type, byte[] Data, string Label)> Objects(Game game, string unity, ClassIDType type, List<TypeTree> trees, int count)
        {
            var objects = new List<(int Type, byte[] Data, string Label)>();
            for (int t = 0; t < trees.Count; t++)
            {
                var plan = LayoutPlan.For(trees[t]);
                var hash = Convert.ToHexString(TypeTreeHash.Of(trees[t]));
                for (int i = 0; i < count; i++)
                {
                    var seed = StableHash($"{game.Name}|{unity}|{type}|{hash}|{i}");
                    objects.Add((t, new Generator(plan, new Random(seed)).Object(), $"{hash}#{i}"));
                }
            }
            return objects;
        }

        private static Result RunConsumed(Game game, string unity, ClassIDType type, List<TypeTree> trees, int count)
        {
            var result = new Result();
            var objects = Objects(game, unity, type, trees, count);
            var file = BuildFile(game, unity, (int)type, trees, objects);
            for (int i = 0; i < objects.Count; i++)
            {
                var info = file.m_Objects[i];
                Layouts.Enabled = false;
                try
                {
                    var reader = file.CreateObjectReader(info);
                    ObjectFactory.Create(reader);
                    var read = reader.Position - reader.byteStart;
                    // Stopping early is fine, the last fields can be unused.
                    if (read <= info.byteSize)
                        result.Same++;
                    else
                        result.Failures.Add($"{objects[i].Label}: old reader took {read} of {info.byteSize} bytes");
                }
                catch (Exception e)
                {
                    result.Failures.Add($"{objects[i].Label}: old reader threw {e.GetType().Name}: {e.Message}");
                }
                finally
                {
                    Layouts.Enabled = true;
                }
            }
            return result;
        }

        private static Result RunContext(Game game, string unity, ClassIDType type, List<TypeTree> trees, int count, string record, string golden)
        {
            var result = new Result();
            var objects = Objects(game, unity, type, trees, count);
            var file = BuildFile(game, unity, (int)type, trees, objects);
            var goldenPath = Path.Combine(record ?? golden ?? ".", $"{game.Name}_{unity}_{type}.txt");
            var expected = golden != null && File.Exists(goldenPath)
                ? ReadGolden(goldenPath)
                : null;
            var recorded = record != null ? new List<string>() : null;

            for (int i = 0; i < objects.Count; i++)
            {
                var info = file.m_Objects[i];
                var label = objects[i].Label;
                var key = $"{game.Name}|{unity}|{type}|{label}";
                if (runaways.Contains(key))
                {
                    result.Skipped++;
                    recorded?.Add($"{label}\t(runaway)");
                    continue;
                }
                current = key;
                currentStart = System.Diagnostics.Stopwatch.GetTimestamp();
                if (Trace)
                    Console.Error.WriteLine($"{type} {label} ({objects[i].Data.Length} bytes), {GC.GetTotalMemory(false) / 1048576} MB");
                string failure;
                if (record != null)
                {
                    recorded.Add($"{label}\t{Read(file, info, layouts: false, out _)}");
                    result.Same++;
                    continue;
                }
                string then;
                var now = Read(file, info, layouts: true, out failure);
                if (golden != null)
                {
                    if (expected == null || !expected.TryGetValue(label, out then))
                    {
                        result.Failures.Add($"{label}: nothing recorded for it");
                        continue;
                    }
                    if (then == "(runaway)")
                    {
                        result.Skipped++;
                        continue;
                    }
                }
                else
                {
                    then = Read(file, info, layouts: false, out _);
                }
                if (failure != null)
                {
                    result.Failures.Add($"{label}: {failure}");
                    continue;
                }
                if (Only != null && label == Only)
                    Console.WriteLine($"{key}\n  old {then}\n  new {now}\n  bytes {Convert.ToHexString(objects[i].Data)}");
                var outcome = CompareValues(Lines(then), Lines(now), out var conflict);
                Count(result, outcome, label, conflict, outcome == Outcome.Conflict ? Accepted(game, unity, type, trees[objects[i].Type]) : null);
            }
            current = null;
            if (recorded != null)
                File.WriteAllLines(goldenPath, recorded);
            return result;
        }

        private static string Read(SerializedFile file, ObjectInfo info, bool layouts, out string failure)
        {
            failure = null;
            Layouts.Enabled = layouts;
            try
            {
                var reader = file.CreateObjectReader(info);
                var obj = ObjectFactory.Create(reader);
                if (Trace)
                    Console.Error.WriteLine($"  read ({(layouts ? "layout" : "old")}), {GC.GetTotalMemory(false) / 1048576} MB");
                if (layouts && Layouts.IsMigrated(reader.type))
                {
                    if (reader.LegacyOnly || !reader.Fields.IsActive)
                        failure = reader.LegacyOnly ? "fell back to the old reader (layout failed)" : "not read through a layout";
                    else
                    {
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
                }
                return Newtonsoft.Json.JsonConvert.SerializeObject(obj, jsonSettings) + Resources(obj);
            }
            catch (Exception e)
            {
                return $"(threw {e.GetType().Name}: {e.Message})";
            }
            finally
            {
                Layouts.Enabled = true;
            }
        }

        private static string Resources(AnimeStudio.Object obj)
        {
            var sb = new StringBuilder();
            foreach (var field in obj.GetType().GetFields().Where(f => f.FieldType == typeof(ResourceReader)))
            {
                sb.Append($"|{field.Name}=");
                try
                {
                    var data = (field.GetValue(obj) as ResourceReader)?.GetData();
                    sb.Append(data == null ? "null" : Convert.ToHexString(data));
                }
                catch (Exception e)
                {
                    sb.Append($"(threw {e.GetType().Name})");
                }
            }
            return sb.ToString();
        }

        // version 22: little endian, no type trees, one type per tree, objects aligned to 8 bytes
        private static SerializedFile BuildFile(Game game, string unity, int classID, List<TypeTree> trees, List<(int Type, byte[] Data, string Label)> objects)
        {
            var meta = new MemoryStream();
            var m = new BinaryWriter(meta);
            m.Write(Encoding.UTF8.GetBytes(unity));
            m.Write((byte)0);
            m.Write((int)BuildTarget.StandaloneWindows64);
            m.Write(false);
            m.Write(trees.Count);
            foreach (var tree in trees)
            {
                m.Write(classID);
                m.Write(false);
                m.Write((short)-1);
                if (classID == 114)
                    m.Write(new byte[16]);
                m.Write(TypeTreeHash.Of(tree));
            }
            m.Write(objects.Count);
            const int headerSize = 48;
            long offset = 0;
            for (int i = 0; i < objects.Count; i++)
            {
                while ((headerSize + meta.Position) % 4 != 0)
                    m.Write((byte)0);
                m.Write((long)(i + 1));
                m.Write(offset);
                m.Write((uint)objects[i].Data.Length);
                m.Write(objects[i].Type);
                offset += objects[i].Data.Length;
                offset = (offset + 7) & ~7L;
            }
            m.Write(0); // scripts
            m.Write(0); // externals
            m.Write(0); // reference types
            m.Write((byte)0); // user information
            m.Flush();

            var dataOffset = (headerSize + meta.Length + 15) & ~15L;
            var stream = new MemoryStream();
            var w = new BinaryWriter(stream);
            WriteBigEndian(w, 0u);
            WriteBigEndian(w, 0u);
            WriteBigEndian(w, 22u);
            WriteBigEndian(w, 0u);
            w.Write((byte)0); // little endian data
            w.Write(new byte[3]);
            WriteBigEndian(w, (uint)meta.Length);
            WriteBigEndian(w, (ulong)(dataOffset + offset));
            WriteBigEndian(w, (ulong)dataOffset);
            WriteBigEndian(w, 0ul);
            w.Write(meta.ToArray());
            while (stream.Position < dataOffset)
                w.Write((byte)0);
            foreach (var o in objects)
            {
                w.Write(o.Data);
                while ((stream.Position - dataOffset) % 8 != 0)
                    w.Write((byte)0);
            }
            w.Flush();
            stream.Position = 0;

            var manager = new AssetsManager { Game = game, Silent = true, ResolveDependencies = false };
            return new SerializedFile(new FileReader($"synth_{game.Name}_{classID}", stream), manager);
        }

        private static void WriteBigEndian(BinaryWriter w, uint value) => w.Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value));
        private static void WriteBigEndian(BinaryWriter w, ulong value) => w.Write(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value));

        // small counts, short strings and exact floats, so objects stay small and give the same values on every machine
        private sealed class Generator
        {
            private static readonly float[] Floats = { 0f, 1f, -1f, 0.5f, 2.25f, -3.75f, 100f, 0.125f };

            private readonly LayoutPlan plan;
            private readonly Random rng;
            private readonly MemoryStream stream = new();
            private readonly BinaryWriter w;

            public Generator(LayoutPlan plan, Random rng)
            {
                this.plan = plan;
                this.rng = rng;
                w = new BinaryWriter(stream);
            }

            public byte[] Object()
            {
                Value(0);
                w.Flush();
                return stream.ToArray();
            }

            private void Value(int index)
            {
                var node = plan.Nodes[index];
                switch (node.Kind)
                {
                    case FieldKind.Primitive:
                        Primitive(index);
                        break;
                    case FieldKind.Array:
                        Array(node);
                        break;
                    default:
                        foreach (var child in plan.ChildrenOf(index))
                            Value(child);
                        break;
                }
                if (node.Align)
                    while (stream.Position % 4 != 0)
                        w.Write((byte)0);
            }

            private void Array(LayoutPlan.Node node)
            {
                var element = plan.Nodes[node.Element];
                if (element.Kind == FieldKind.Primitive && plan.Size(node.Element) == 1)
                {
                    var text = element.Type == "char";
                    var length = rng.Next(text ? 7 : 13);
                    w.Write(length);
                    for (int i = 0; i < length; i++)
                        w.Write(text ? (byte)('a' + rng.Next(26)) : element.Type == "bool" ? (byte)rng.Next(2) : (byte)rng.Next(256));
                    return;
                }
                var roll = rng.Next(10);
                var count = roll < 4 ? 0 : roll < 7 ? 1 : 2;
                w.Write(count);
                for (int i = 0; i < count; i++)
                    Value(node.Element);
            }

            private void Primitive(int index)
            {
                var node = plan.Nodes[index];
                var size = plan.Size(index);
                if (node.Name == "m_FileID")
                {
                    w.Write(0);
                    return;
                }
                switch (node.Type)
                {
                    case "bool":
                        w.Write((byte)rng.Next(2));
                        return;
                    case "float":
                        w.Write(Floats[rng.Next(Floats.Length)]);
                        return;
                    case "double":
                        w.Write((double)Floats[rng.Next(Floats.Length)]);
                        return;
                }
                long value = rng.Next(10) < 8 ? rng.Next(4) : rng.Next(300);
                switch (size)
                {
                    case 1: w.Write((byte)value); break;
                    case 2: w.Write((short)value); break;
                    case 4: w.Write((int)value); break;
                    case 8: w.Write(value); break;
                    default:
                        for (int i = 0; i < size; i++)
                            w.Write((byte)rng.Next(4));
                        break;
                }
            }
        }

        private static int StableHash(string text)
        {
            unchecked
            {
                var hash = (int)2166136261;
                foreach (var c in text)
                    hash = (hash ^ c) * 16777619;
                return hash;
            }
        }

        private static string FirstTextDifference(string a, string b)
        {
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i])
                i++;
            var from = Math.Max(0, i - 60);
            return $"char {i}: old \"{Snip(a, from, i)}\" new \"{Snip(b, from, i)}\"";
        }

        private static string Snip(string s, int from, int at) => s.Length <= from ? "" : s.Substring(from, Math.Min(s.Length - from, at - from + 40));

        private static string Option(string[] args, string name, string fallback)
        {
            var i = System.Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine(message);
            return 2;
        }
    }
}
