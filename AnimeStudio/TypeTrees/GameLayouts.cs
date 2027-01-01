using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeStudio
{
    // What a game changes in the Unity layouts, read from a .layout file:
    //
    //   # comment
    //   game GI GI_CB1 GI_CB2             games the file is for
    //   unity 2017.4.30f1                 Unity version of the game, only used by LayoutCheck
    //   versions GI 1.0 1.1 1.2 ...       game versions, oldest first, also the choices of the Game panel
    //   class Renderer [when ...]         changes a class and the ones deriving from it
    //   class Texture2D only [when ...]   changes this class alone
    //   when GI 1.5..                     condition on the next operations, "when" alone clears it
    //   hash <type hash> [when ...]       expected hash of the class, only used by LayoutCheck
    //   after m_SortingOrder              inserts the nodes below after a field (m_A.m_B for nested ones)
    //   	unsigned int RenderFlag        one tab for a field, two for its children
    //   	float m_StreamingMipmapBias // align
    //   before <path> / end <path>        inserts before a field / at the end of a struct ("end" alone: the object)
    //   replace <path>                    replaces a field with the nodes below
    //   remove <path>
    //   set <path> align noalign version=2 type=UInt16 name=m_X   changes the node itself ("set Base ..." for the root)
    //   class 69 MeshColliderEx : Collider [when ...]   adds a class, whole tree below
    //   struct SerializedSubProgram [when ...]   changes a struct everywhere, paths start at it
    //
    // Conditions: games, "not" and games, versions (1.5, 1.5.., ..1.4, 1.0..1.4), unity>=2019.3, unity<2020,
    // unity=2017.4. All of them have to hold, "or" separates groups: "SR 2.2.. or SR_CB2".
    //
    // Nodes: "type name", then after "//" either the suffix of the type tree dumps (ByteSize{..}, Index{..}, ...) or
    // align, array, version=N, size=N. Sizes are computed when left out. "string name" and "PPtr<T> name" get their
    // usual children, a vector or map its Array node. "// like m_A.m_B" copies the shape of an existing field.
    public sealed class GameLayout
    {
        public string Name { get; }
        public IReadOnlyList<string> Games => games;
        public string UnityBase { get; private set; }
        public IReadOnlyList<HashAssertion> Assertions => assertions;
        private readonly List<string> games = new();
        private readonly Dictionary<string, List<string>> versions = new();
        private readonly List<ClassPatch> patches = new();
        private readonly List<HashAssertion> assertions = new();

        private GameLayout(string name)
        {
            Name = name;
        }

        public sealed class ClassPatch
        {
            public string ClassName;
            public bool Only;
            public bool IsStruct;
            public Condition Condition = Condition.Always;
            public int? NewClassID;
            public string NewBaseName;
            public Spec NewTree;
            public List<Operation> Operations = new();
            public int Line;
        }

        public sealed class HashAssertion
        {
            public string ClassName;
            public Condition Condition;
            public string Hash;
            public int Line;
        }

        public enum OperationKind { After, Before, End, Replace, Remove, Set }

        public sealed class Operation
        {
            public OperationKind Kind;
            public string Path;
            public Condition Condition = Condition.Always;
            public List<Spec> Nodes = new();
            public Dictionary<string, string> Settings = new();
            public int Line;
        }

        public sealed class Spec
        {
            public string Type, Name;
            public int? ByteSize, Version, TypeFlags, MetaFlag;
            public bool? Align;
            public string Like;
            public List<Spec> Children = new();
        }

        // "versions * ..." is for every game
        public sealed record Axis(string Owner, IReadOnlyList<string> Labels);

        public readonly record struct Context(string Game, Axis[] Axes, int[] Index, string Unity)
        {
            private int Primary
            {
                get
                {
                    for (int i = 0; i < Axes.Length; i++)
                        if (Axes[i].Owner == Game)
                            return i;
                    return -1;
                }
            }

            public string Version => Primary is var p && p >= 0 ? Axes[p].Labels[Index[p]] : null;

            public bool IsDefault
            {
                get
                {
                    var p = Primary;
                    for (int i = 0; i < Axes.Length; i++)
                        if (i != p && Index[i] != 0)
                            return false;
                    return true;
                }
            }

            public string VersionLabel
            {
                get
                {
                    var p = Primary;
                    var parts = new List<string>();
                    for (int i = 0; i < Axes.Length; i++)
                        if (i == p || Index[i] != 0)
                            parts.Add(Axes[i].Labels[Index[i]]);
                    return string.Join(" ", parts);
                }
            }

            public string Label => VersionLabel.Length == 0 ? Game : $"{Game} {VersionLabel}";

            internal int Rank
            {
                get
                {
                    var p = Primary;
                    var rank = p >= 0 ? Index[p] * 1000 : 0;
                    for (int i = 0; i < Axes.Length; i++)
                        if (i != p)
                            rank -= Index[i];
                    return rank;
                }
            }
        }

        public static Context[] ContextsFor(IReadOnlyList<GameLayout> layouts, string game, string unity)
        {
            var axes = new List<Axis>();
            foreach (var owner in new[] { game, "*" })
            {
                var lists = layouts.Select(l => l.VersionsOf(owner)).Where(v => v != null);
                // a game's versions come from one file, the variants of "*" add up, the first one stays the default
                var labels = (owner == "*" ? lists : lists.Take(1)).SelectMany(v => v).Distinct().ToList();
                if (labels.Count > 0)
                    axes.Add(new Axis(owner, labels));
            }
            var contexts = new List<Context>();
            var index = new int[axes.Count];
            var axisArray = axes.ToArray();
            while (true)
            {
                contexts.Add(new Context(game, axisArray, (int[])index.Clone(), unity));
                var i = 0;
                while (i < index.Length && ++index[i] == axisArray[i].Labels.Count)
                    index[i++] = 0;
                if (i == index.Length)
                    break;
            }
            return contexts.ToArray();
        }

        public sealed class Condition
        {
            public static readonly Condition Always = new(new[] { Array.Empty<Clause>() }, "");

            private readonly Clause[][] alternatives;
            public string Text { get; }

            private Condition(Clause[][] alternatives, string text)
            {
                this.alternatives = alternatives;
                Text = text;
            }

            private bool IsAlways => alternatives.Length == 1 && alternatives[0].Length == 0;

            public bool Holds(in Context context)
            {
                foreach (var clauses in alternatives)
                {
                    var all = true;
                    foreach (var clause in clauses)
                        if (!clause.Holds(context))
                        {
                            all = false;
                            break;
                        }
                    if (all)
                        return true;
                }
                return false;
            }

            public Condition And(Condition other) =>
                other.IsAlways ? this : IsAlways ? other
                : new(alternatives.SelectMany(a => other.alternatives.Select(b => a.Concat(b).ToArray())).ToArray(), $"({Text}) ({other.Text})");

            public IEnumerable<string> VersionLabels => alternatives.SelectMany(a => a).SelectMany(c => c.Labels);

            public static Condition Parse(string text, string where)
            {
                var parts = text.Split(" or ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length == 0)
                    return Always;
                return new Condition(parts.Select(p => ParseClauses(p, where)).ToArray(), text);
            }

            private static Clause[] ParseClauses(string text, string where)
            {
                var list = new List<Clause>();
                Clause current = null;
                var negate = false;
                foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token == "not")
                    {
                        negate = true;
                        current = null;
                        continue;
                    }
                    if (GameManager.GetGame(token) != null)
                    {
                        var kind = negate ? ClauseKind.NotGames : ClauseKind.Games;
                        if (current?.Kind != kind)
                            list.Add(current = new Clause { Kind = kind });
                        current.Games.Add(token);
                        continue;
                    }
                    negate = false;
                    if (token.StartsWith("unity", StringComparison.Ordinal))
                    {
                        var m = Regex.Match(token, @"^unity(>=|<=|>|<|=)(\d+(?:\.\d+){0,2})$");
                        if (!m.Success)
                            throw new InvalidDataException($"{where}: bad Unity condition '{token}'");
                        list.Add(new Clause { Kind = ClauseKind.Unity, UnityOperator = m.Groups[1].Value, UnityVersion = m.Groups[2].Value.Split('.').Select(int.Parse).ToArray() });
                        current = null;
                        continue;
                    }
                    var dots = token.IndexOf("..", StringComparison.Ordinal);
                    var range = dots < 0 ? (token, token) : (token[..dots], token[(dots + 2)..]);
                    if (current?.Kind != ClauseKind.Versions)
                        list.Add(current = new Clause { Kind = ClauseKind.Versions });
                    current.Ranges.Add((range.Item1.Length == 0 ? null : range.Item1, range.Item2.Length == 0 ? null : range.Item2));
                }
                return list.ToArray();
            }

            public override string ToString() => Text;
        }

        public enum ClauseKind { Games, NotGames, Versions, Unity }

        public sealed class Clause
        {
            public ClauseKind Kind;
            public HashSet<string> Games = new();
            public List<(string From, string To)> Ranges = new();
            public string UnityOperator;
            public int[] UnityVersion;

            public IEnumerable<string> Labels => Ranges.SelectMany(r => new[] { r.From, r.To }).Where(l => l != null);

            public bool Holds(in Context context)
            {
                switch (Kind)
                {
                    case ClauseKind.Games:
                        return Games.Contains(context.Game);
                    case ClauseKind.NotGames:
                        return !Games.Contains(context.Game);
                    case ClauseKind.Unity:
                        var c = CompareUnity(context.Unity, UnityVersion);
                        return UnityOperator switch
                        {
                            ">=" => c >= 0,
                            "<=" => c <= 0,
                            ">" => c > 0,
                            "<" => c < 0,
                            _ => c == 0,
                        };
                    default:
                        foreach (var (from, to) in Ranges)
                        {
                            var axis = Array.FindIndex(context.Axes, a => IndexOf(a.Labels, from ?? to) >= 0);
                            if (axis < 0)
                                continue;
                            var labels = context.Axes[axis].Labels;
                            var lo = from == null ? 0 : IndexOf(labels, from);
                            var hi = to == null ? labels.Count - 1 : IndexOf(labels, to);
                            var at = context.Index[axis];
                            if (lo >= 0 && hi >= 0 && at >= lo && at <= hi)
                                return true;
                        }
                        return false;
                }
            }

            private static int IndexOf(IReadOnlyList<string> list, string label)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i] == label)
                        return i;
                return -1;
            }
        }

        private static readonly Regex UnityNumbers = new(@"^(\d+)\.(\d+)\.(\d+)", RegexOptions.Compiled);

        private static int CompareUnity(string version, int[] parts)
        {
            var m = UnityNumbers.Match(version ?? "");
            if (!m.Success)
                return -1;
            for (int i = 0; i < parts.Length; i++)
            {
                var c = int.Parse(m.Groups[i + 1].Value, CultureInfo.InvariantCulture).CompareTo(parts[i]);
                if (c != 0)
                    return c;
            }
            return 0;
        }

        public IReadOnlyList<string> VersionsOf(string game) => versions.TryGetValue(game, out var list) ? list : null;

        public IEnumerable<string> Patched => patches.Where(p => p.NewClassID == null && !p.IsStruct).Select(p => p.ClassName).Distinct();

        public IEnumerable<string> PatchedStructs => patches.Where(p => p.IsStruct).Select(p => p.ClassName).Distinct();

        public IEnumerable<(int ClassID, string Name, string BaseName)> NewClasses =>
            patches.Where(p => p.NewClassID != null).Select(p => (p.NewClassID.Value, p.ClassName, p.NewBaseName)).Distinct();

        public static GameLayout Parse(string text, string name)
        {
            var layout = new GameLayout(name);
            ClassPatch patch = null;
            List<Spec> target = null;
            var when = Condition.Always;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var raw = lines[i];
                var trimmed = raw.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                    continue;
                string Where() => $"{name}:{i + 1}";

                if (raw.StartsWith('\t'))
                {
                    if (target == null)
                        throw new InvalidDataException($"{Where()}: a node line outside of a block");
                    var tabs = raw.Length - raw.TrimStart('\t').Length;
                    AddNode(target, tabs - 1, ParseNode(raw.TrimStart('\t'), Where()), Where());
                    continue;
                }

                target = null;
                var space = trimmed.IndexOf(' ');
                var word = space < 0 ? trimmed : trimmed[..space];
                var rest = space < 0 ? "" : trimmed[(space + 1)..].Trim();
                switch (word)
                {
                    case "game":
                        layout.games.AddRange(rest.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                        break;
                    case "unity":
                        layout.UnityBase = rest.Length == 0 ? null : rest;
                        break;
                    case "versions":
                        {
                            var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                            if (parts.Length < 2)
                                throw new InvalidDataException($"{Where()}: versions needs a game and its versions");
                            if (!layout.versions.TryGetValue(parts[0], out var list))
                                layout.versions[parts[0]] = list = new List<string>();
                            list.AddRange(parts.Skip(1));
                            break;
                        }
                    case "struct":
                        {
                            when = Condition.Always;
                            var structCondition = Condition.Always;
                            var structWhen = rest.IndexOf(" when ", StringComparison.Ordinal);
                            if (structWhen >= 0)
                            {
                                structCondition = Condition.Parse(rest[(structWhen + 6)..], Where());
                                rest = rest[..structWhen].Trim();
                            }
                            patch = new ClassPatch { Line = i + 1, Condition = structCondition, ClassName = rest, IsStruct = true };
                            layout.patches.Add(patch);
                            break;
                        }
                    case "class":
                        {
                            when = Condition.Always;
                            var classCondition = Condition.Always;
                            var whenAt = rest.IndexOf(" when ", StringComparison.Ordinal);
                            if (whenAt >= 0)
                            {
                                classCondition = Condition.Parse(rest[(whenAt + 6)..], Where());
                                rest = rest[..whenAt].Trim();
                            }
                            patch = new ClassPatch { Line = i + 1, Condition = classCondition };
                            var colon = rest.IndexOf(':');
                            if (colon >= 0)
                            {
                                var head = rest[..colon].Trim().Split(' ', 2);
                                patch.NewClassID = int.Parse(head[0], CultureInfo.InvariantCulture);
                                patch.ClassName = head[1].Trim();
                                patch.NewBaseName = rest[(colon + 1)..].Trim();
                                layout.patches.Add(patch);
                                var root = new List<Spec>();
                                var start = i + 1;
                                while (start < lines.Length && (lines[start].StartsWith('\t') || lines[start].Trim().Length == 0))
                                {
                                    if (lines[start].Trim().Length > 0 && !lines[start].TrimStart('\t').StartsWith('#'))
                                    {
                                        var tabs = lines[start].Length - lines[start].TrimStart('\t').Length;
                                        AddNode(root, tabs - 1, ParseNode(lines[start].TrimStart('\t'), $"{name}:{start + 1}"), $"{name}:{start + 1}");
                                    }
                                    start++;
                                }
                                if (root.Count != 1)
                                    throw new InvalidDataException($"{Where()}: new class {patch.ClassName} needs one root node, has {root.Count}");
                                patch.NewTree = root[0];
                                i = start - 1;
                            }
                            else
                            {
                                patch.Only = rest.EndsWith(" only", StringComparison.Ordinal);
                                patch.ClassName = patch.Only ? rest[..^5].Trim() : rest;
                                layout.patches.Add(patch);
                            }
                            break;
                        }
                    case "when":
                        Require(patch, Where());
                        when = Condition.Parse(rest, Where());
                        break;
                    case "hash":
                        {
                            var p = Require(patch, Where());
                            var condition = p.Condition.And(when);
                            var hashWhen = rest.IndexOf(" when ", StringComparison.Ordinal);
                            if (hashWhen >= 0)
                            {
                                condition = condition.And(Condition.Parse(rest[(hashWhen + 6)..], Where()));
                                rest = rest[..hashWhen].Trim();
                            }
                            layout.assertions.Add(new HashAssertion { ClassName = p.ClassName, Condition = condition, Hash = rest.ToUpperInvariant(), Line = i + 1 });
                            break;
                        }
                    case "after":
                    case "before":
                    case "end":
                    case "replace":
                    case "remove":
                    case "set":
                        {
                            var p = Require(patch, Where());
                            if (p.NewClassID != null)
                                throw new InvalidDataException($"{Where()}: {word} in a new class, give its whole tree instead");
                            var operation = new Operation { Line = i + 1, Condition = when };
                            operation.Kind = word switch
                            {
                                "after" => OperationKind.After,
                                "before" => OperationKind.Before,
                                "end" => OperationKind.End,
                                "replace" => OperationKind.Replace,
                                "remove" => OperationKind.Remove,
                                _ => OperationKind.Set,
                            };
                            if (operation.Kind == OperationKind.Set)
                            {
                                var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                                if (parts.Length < 2)
                                    throw new InvalidDataException($"{Where()}: set needs a path and at least one change");
                                operation.Path = parts[0];
                                foreach (var setting in parts.Skip(1))
                                {
                                    var eq = setting.IndexOf('=');
                                    operation.Settings[eq < 0 ? setting : setting[..eq]] = eq < 0 ? "" : setting[(eq + 1)..];
                                }
                            }
                            else
                            {
                                operation.Path = rest;
                                if (operation.Kind != OperationKind.Remove)
                                    target = operation.Nodes;
                            }
                            p.Operations.Add(operation);
                            break;
                        }
                    default:
                        throw new InvalidDataException($"{Where()}: unknown line '{trimmed}'");
                }
            }
            foreach (var p in layout.patches)
                foreach (var op in p.Operations)
                    if (op.Kind is OperationKind.After or OperationKind.Before or OperationKind.End or OperationKind.Replace && op.Nodes.Count == 0)
                        throw new InvalidDataException($"{name}:{op.Line}: {op.Kind} without nodes");
            var known = layout.versions.Values.SelectMany(v => v).ToHashSet();
            foreach (var (condition, line) in layout.patches.SelectMany(p => p.Operations.Select(o => (p.Condition.And(o.Condition), o.Line)).Prepend((p.Condition, p.Line)))
                .Concat(layout.assertions.Select(a => (a.Condition, a.Line))))
                foreach (var label in condition.VersionLabels)
                    if (!known.Contains(label))
                        throw new InvalidDataException($"{name}:{line}: no game has a version {label}");
            return layout;
        }

        private static ClassPatch Require(ClassPatch patch, string where) =>
            patch ?? throw new InvalidDataException($"{where}: needs a class line before it");

        private static void AddNode(List<Spec> roots, int level, Spec spec, string where)
        {
            if (level < 0)
                throw new InvalidDataException($"{where}: a node line needs at least one tab");
            var list = roots;
            for (int l = 0; l < level; l++)
            {
                if (list.Count == 0)
                    throw new InvalidDataException($"{where}: indented more than its parent");
                list = list[^1].Children;
            }
            list.Add(spec);
        }

        private static readonly string[] MultiWordTypes = { "unsigned long long", "unsigned int", "unsigned short", "unsigned char", "long long" };

        private static Spec ParseNode(string line, string where)
        {
            var spec = new Spec();
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            var text = (comment < 0 ? line : line[..comment]).Trim();
            var type = MultiWordTypes.FirstOrDefault(t => text.StartsWith(t + " ", StringComparison.Ordinal));
            if (type == null)
            {
                var space = text.IndexOf(' ');
                if (space < 0)
                    throw new InvalidDataException($"{where}: a node needs a type and a name");
                type = text[..space];
            }
            spec.Type = type;
            spec.Name = text[(type.Length + 1)..].Trim();
            if (comment < 0)
                return spec;

            var suffix = line[(comment + 2)..].Trim();
            if (suffix.Contains('{'))
            {
                foreach (var part in suffix.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var open = part.IndexOf('{');
                    var key = part[..open];
                    var value = uint.Parse(part[(open + 1)..^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    switch (key)
                    {
                        case "ByteSize": spec.ByteSize = unchecked((int)value); break;
                        case "Version": spec.Version = (int)value; break;
                        case "IsArray": spec.TypeFlags = (int)value; break;
                        case "MetaFlag": spec.MetaFlag = (int)value; break;
                    }
                }
                return spec;
            }
            foreach (var word in suffix.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = word.IndexOf('=');
                var key = eq < 0 ? word : word[..eq];
                var value = eq < 0 ? null : word[(eq + 1)..];
                switch (key)
                {
                    case "align": spec.Align = true; break;
                    case "array": spec.TypeFlags = 1; break;
                    case "version": spec.Version = int.Parse(value, CultureInfo.InvariantCulture); break;
                    case "size": spec.ByteSize = int.Parse(value, CultureInfo.InvariantCulture); break;
                    case "like": spec.Like = value; break;
                    default: throw new InvalidDataException($"{where}: unknown node option '{word}'");
                }
            }
            return spec;
        }

        public sealed class Candidate
        {
            public TypeTree Tree;
            public List<string> Versions = new();
            public bool Changed;
            internal int Newest;

            // labels can have more after the version ("4.6 noblob")
            public bool IsFor(string version) => Versions.Exists(v => v == version || v.StartsWith(version + " ", StringComparison.Ordinal));

            public string VersionText => Versions.Count == 0 ? "" : Versions.Count == 1 ? Versions[0] : $"{Versions[0]}..{Versions[^1]}" + (Versions.Count > 2 ? $" ({Versions.Count})" : "");
        }

        private static readonly ConcurrentDictionary<(string Game, string Unity, int ClassID), Candidate[]> candidates = new();

        public static Candidate[] CandidatesFor(Game game, string unityVersion, int classID) =>
            candidates.GetOrAdd(((game ?? GameManager.Default).Name, unityVersion, classID), key => BuildCandidates(key.Game, key.Unity, key.ClassID));

        private static Candidate[] BuildCandidates(string game, string unityVersion, int classID)
        {
            var layouts = For(game);
            if (layouts.Length == 0)
                return Array.Empty<Candidate>();
            var unity = UnityTypeTrees.Bundled.GetClasses(unityVersion);
            var byHash = new Dictionary<string, Candidate>();
            var anyChanged = false;
            foreach (var context in ContextsFor(layouts, game, unityVersion))
            {
                var (tree, changed) = Build(layouts, unity, classID, context);
                if (tree == null)
                    continue;
                anyChanged |= changed;
                var hash = Convert.ToHexString(TypeTreeHash.Of(tree));
                if (!byHash.TryGetValue(hash, out var candidate))
                    byHash[hash] = candidate = new Candidate { Tree = tree, Changed = changed, Newest = int.MinValue };
                if (context.VersionLabel.Length > 0)
                    candidate.Versions.Add(context.VersionLabel);
                candidate.Newest = Math.Max(candidate.Newest, context.Rank);
            }
            if (!anyChanged)
                return Array.Empty<Candidate>();
            return byHash.Values.OrderByDescending(c => c.Newest).ToArray();
        }

        public static (TypeTree Tree, bool Changed) Build(IReadOnlyList<GameLayout> layouts, UnityClassTable unity, int classID, in Context context)
        {
            foreach (var layout in layouts)
                foreach (var p in layout.patches)
                    if (p.NewClassID == classID && p.Condition.Holds(context))
                        return (Flatten(Materialize(p.NewTree)), true);

            if (unity == null || !unity.TryGet(classID, out var unityClass) || unityClass.Tree == null || unityClass.IsAbstract)
                return (null, false);

            // base first, their changes come before the class's own
            var chain = new List<string>();
            var byName = unity.Classes.ToDictionary(c => c.Name);
            for (var c = unityClass; c != null; c = c.BaseName != null && byName.TryGetValue(c.BaseName, out var b) ? b : null)
                chain.Insert(0, c.Name);

            Edit root = null;

            // structs first, class changes may build on them
            List<string> types = null;
            foreach (var layout in layouts)
                foreach (var p in layout.patches)
                {
                    if (!p.IsStruct || !p.Condition.Holds(context))
                        continue;
                    types ??= unityClass.Tree.m_Nodes.Select(n => n.m_Type).Distinct().ToList();
                    if (!types.Contains(p.ClassName))
                        continue;
                    root ??= FromTree(unityClass.Tree.m_Nodes);
                    var targets = new List<Edit>();
                    CollectOfType(root, p.ClassName, targets);
                    foreach (var target in targets)
                        foreach (var op in p.Operations)
                            if (op.Condition.Holds(context))
                                Apply(target, op, p, layout);
                }

            foreach (var name in chain)
                foreach (var layout in layouts)
                    foreach (var p in layout.patches)
                    {
                        if (p.NewClassID != null || p.IsStruct || p.ClassName != name || (p.Only && name != unityClass.Name) || !p.Condition.Holds(context))
                            continue;
                        foreach (var op in p.Operations)
                        {
                            if (!op.Condition.Holds(context))
                                continue;
                            root ??= FromTree(unityClass.Tree.m_Nodes);
                            Apply(root, op, p, layout);
                        }
                    }
            return root == null ? (unityClass.Tree, false) : (Flatten(root), true);
        }

        private static void CollectOfType(Edit e, string type, List<Edit> found)
        {
            if (e.Type == type)
                found.Add(e);
            foreach (var c in e.Children)
                CollectOfType(c, type, found);
        }

        private sealed class Edit
        {
            public string Type, Name;
            public int ByteSize, Version, TypeFlags, MetaFlag;
            public List<Edit> Children = new();
        }

        private static Edit FromTree(List<TypeTreeNode> nodes)
        {
            var stack = new Stack<(Edit, int)>();
            Edit root = null;
            foreach (var n in nodes)
            {
                var e = new Edit { Type = n.m_Type, Name = n.m_Name, ByteSize = n.m_ByteSize, Version = n.m_Version, TypeFlags = n.m_TypeFlags, MetaFlag = n.m_MetaFlag };
                while (stack.Count > 0 && stack.Peek().Item2 >= n.m_Level)
                    stack.Pop();
                if (stack.Count == 0)
                    root = e;
                else
                    stack.Peek().Item1.Children.Add(e);
                stack.Push((e, n.m_Level));
            }
            return root;
        }

        private static readonly Dictionary<string, int> PrimitiveSizes = new()
        {
            ["bool"] = 1, ["char"] = 1, ["SInt8"] = 1, ["UInt8"] = 1, ["unsigned char"] = 1,
            ["SInt16"] = 2, ["UInt16"] = 2, ["short"] = 2, ["unsigned short"] = 2,
            ["int"] = 4, ["SInt32"] = 4, ["UInt32"] = 4, ["unsigned int"] = 4, ["float"] = 4, ["Type*"] = 4,
            ["SInt64"] = 8, ["UInt64"] = 8, ["long long"] = 8, ["unsigned long long"] = 8, ["double"] = 8, ["FileSize"] = 8,
        };

        private static Edit Clone(Edit e) => new Edit
        {
            Type = e.Type, Name = e.Name, ByteSize = e.ByteSize, Version = e.Version, TypeFlags = e.TypeFlags, MetaFlag = e.MetaFlag,
            Children = e.Children.Select(Clone).ToList(),
        };

        private static Edit Materialize(Spec spec, Edit root = null)
        {
            if (spec.Like != null)
            {
                var (likeParent, likeIndex) = (root == null ? null : Find(root, spec.Like)) ?? throw new InvalidDataException($"{spec.Type} {spec.Name}: no field {spec.Like} to copy");
                var copy = Clone(likeParent.Children[likeIndex]);
                copy.Type = spec.Type;
                copy.Name = spec.Name;
                if (spec.Align == true)
                    copy.MetaFlag |= LayoutPlan.AlignFlag;
                if (spec.Version != null)
                    copy.Version = spec.Version.Value;
                return copy;
            }

            var e = new Edit
            {
                Type = spec.Type,
                Name = spec.Name,
                Version = spec.Version ?? 1,
                TypeFlags = spec.TypeFlags ?? 0,
                MetaFlag = spec.MetaFlag ?? 0,
            };
            if (spec.Align == true)
                e.MetaFlag |= LayoutPlan.AlignFlag;
            foreach (var child in spec.Children)
                e.Children.Add(Materialize(child, root));

            if (e.Children.Count == 0 && spec.Type == "string")
            {
                e.Children.Add(ArrayOf(new Edit { Type = "char", Name = "data", ByteSize = 1, Version = 1 }, align: true));
            }
            else if (e.Children.Count == 0 && spec.Type.StartsWith("PPtr<", StringComparison.Ordinal))
            {
                e.Children.Add(new Edit { Type = "int", Name = "m_FileID", ByteSize = 4, Version = 1 });
                e.Children.Add(new Edit { Type = "SInt64", Name = "m_PathID", ByteSize = 8, Version = 1 });
            }
            else if ((spec.Type is "vector" or "map" or "staticvector") && e.Children.Count == 1 && e.Children[0].Type != "Array")
            {
                // unity puts the alignment on the Array node
                e.Children[0] = ArrayOf(e.Children[0], align: spec.Align == true);
                e.MetaFlag &= ~LayoutPlan.AlignFlag;
            }
            e.ByteSize = spec.ByteSize ?? (e.Children.Count == 0 && PrimitiveSizes.TryGetValue(e.Type, out var size) ? size : 0);
            if (e.Children.Count == 0 && spec.ByteSize == null && !PrimitiveSizes.ContainsKey(e.Type))
                throw new InvalidDataException($"{spec.Type} {spec.Name}: unknown primitive type, give its size (// size=N)");
            return e;
        }

        private static Edit ArrayOf(Edit element, bool align)
        {
            var array = new Edit { Type = "Array", Name = "Array", ByteSize = -1, Version = 1, TypeFlags = 1, MetaFlag = align ? LayoutPlan.AlignFlag : 0 };
            array.Children.Add(new Edit { Type = "int", Name = "size", ByteSize = 4, Version = 1 });
            array.Children.Add(element);
            return array;
        }

        public static readonly ConcurrentDictionary<(string File, int Line), string> MissingAnchors = new();

        private static void Apply(Edit root, Operation op, ClassPatch patch, GameLayout layout)
        {
            string Where() => $"line {op.Line} ({patch.ClassName})";
            if (op.Kind == OperationKind.End && op.Path.Length == 0)
            {
                root.Children.AddRange(op.Nodes.Select(n => Materialize(n, root)));
                return;
            }
            if (op.Kind == OperationKind.Set && op.Path == "Base")
            {
                Set(root, op, Where());
                return;
            }
            if (Find(root, op.Path) is not var (parent, index))
            {
                if (MissingAnchors.TryAdd((layout.Name, op.Line), $"{patch.ClassName}: no field {op.Path}"))
                    Logger.Verbose($"Layout {layout.Name} {Where()}: no field {op.Path}, skipped.");
                return;
            }
            var node = parent.Children[index];
            switch (op.Kind)
            {
                case OperationKind.After:
                    parent.Children.InsertRange(index + 1, op.Nodes.Select(n => Materialize(n, root)));
                    break;
                case OperationKind.Before:
                    parent.Children.InsertRange(index, op.Nodes.Select(n => Materialize(n, root)));
                    break;
                case OperationKind.End:
                    var into = node.Children.Count == 1 && node.Children[0].TypeFlags == 1 && node.Children[0].Children.Count == 2 ? node.Children[0].Children[1]
                        : node.TypeFlags == 1 && node.Children.Count == 2 ? node.Children[1] : node;
                    into.Children.AddRange(op.Nodes.Select(n => Materialize(n, root)));
                    break;
                case OperationKind.Replace:
                    parent.Children.RemoveAt(index);
                    parent.Children.InsertRange(index, op.Nodes.Select(n => Materialize(n, root)));
                    break;
                case OperationKind.Remove:
                    parent.Children.RemoveAt(index);
                    break;
                case OperationKind.Set:
                    Set(node, op, Where());
                    break;
            }
        }

        private static void Set(Edit node, Operation op, string where)
        {
            foreach (var (key, value) in op.Settings)
            {
                switch (key)
                {
                    case "align": node.MetaFlag |= LayoutPlan.AlignFlag; break;
                    case "noalign": node.MetaFlag &= ~LayoutPlan.AlignFlag; break;
                    case "version": node.Version = int.Parse(value, CultureInfo.InvariantCulture); break;
                    case "type": node.Type = value; if (PrimitiveSizes.TryGetValue(value, out var size) && node.Children.Count == 0) node.ByteSize = size; break;
                    case "name": node.Name = value; break;
                    case "size": node.ByteSize = int.Parse(value, CultureInfo.InvariantCulture); break;
                    default: throw new InvalidDataException($"{where}: unknown setting {key}");
                }
            }
        }

        // array nodes can be left out, "m_Curve.data.time" and "m_Curve.time" are the same
        private static (Edit Parent, int Index)? Find(Edit root, string path)
        {
            var parent = root;
            var names = path.Split('.');
            for (int i = 0; i < names.Length; i++)
            {
                var index = parent.Children.FindIndex(c => c.Name == names[i]);
                if (index < 0)
                {
                    var array = parent.Children.Count == 1 && parent.Children[0].TypeFlags == 1 ? parent.Children[0] : parent.TypeFlags == 1 ? parent : null;
                    if (array != null && array.Children.Count == 2)
                    {
                        parent = array.Children[1];
                        i--;
                        if (parent.Children.Count == 0)
                            return null;
                        continue;
                    }
                    return null;
                }
                if (i == names.Length - 1)
                    return (parent, index);
                parent = parent.Children[index];
            }
            return null;
        }

        private static TypeTree Flatten(Edit root)
        {
            ComputeSize(root);
            var nodes = new List<TypeTreeNode>();
            void Add(Edit e, int level)
            {
                nodes.Add(new TypeTreeNode
                {
                    m_Type = e.Type,
                    m_Name = e.Name,
                    m_ByteSize = e.ByteSize,
                    m_Index = nodes.Count,
                    m_TypeFlags = e.TypeFlags,
                    m_Version = e.Version,
                    m_MetaFlag = e.MetaFlag,
                    m_Level = level,
                });
                foreach (var c in e.Children)
                    Add(c, level + 1);
            }
            Add(root, 0);
            return new TypeTree { m_Nodes = nodes };
        }

        private static int ComputeSize(Edit e)
        {
            if (e.Children.Count == 0)
                return e.ByteSize;
            var sizes = e.Children.Select(ComputeSize).ToList();
            if ((e.TypeFlags & 1) != 0)
                return e.ByteSize = -1;
            return e.ByteSize = sizes.Any(s => s < 0) ? -1 : sizes.Sum();
        }

        // a file in Folder replaces the one with the same name
        private static readonly Lazy<List<GameLayout>> all = new(LoadAll);

        public static IReadOnlyList<GameLayout> All => all.Value;

        // before All is read
        public static string Folder { get; set; } = Path.Combine(AppContext.BaseDirectory, "layouts");

        private static List<GameLayout> LoadAll()
        {
            var byName = new Dictionary<string, GameLayout>(StringComparer.OrdinalIgnoreCase);
            const string common = "common.layout";
            byName[common] = Parse(LayoutFile.ReadEmbedded(common), common);
            foreach (var source in GameManager.Layouts)
            {
                byName[source.Name] = Parse(source.Read(), source.Name);
            }
            if (Directory.Exists(Folder))
            {
                foreach (var file in Directory.EnumerateFiles(Folder, "*.layout"))
                {
                    try
                    {
                        byName[Path.GetFileName(file)] = Parse(File.ReadAllText(file), Path.GetFileName(file));
                    }
                    catch (Exception e)
                    {
                        Logger.Warning($"Layout file {file} skipped: {e.Message}");
                    }
                }
            }
            return Order(byName.Values);
        }

        public static List<GameLayout> Order(IEnumerable<GameLayout> layouts) =>
            layouts.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();

        private static readonly ConcurrentDictionary<string, GameLayout[]> byGame = new();

        public static GameLayout[] For(string game) => byGame.GetOrAdd(game, type => All.Where(l => l.games.Contains(type) || l.games.Contains("*")).ToArray());

        public static IReadOnlyList<string> VersionsOf(Game game) =>
            For(game).Select(l => l.VersionsOf(game.Name)).FirstOrDefault(v => v != null) ?? Array.Empty<string>();

        public static GameLayout[] For(Game game) => game == null ? Array.Empty<GameLayout>() : For(game.Name);
    }
}
