using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AnimeStudio
{
    // Little endian, varint is unsigned LEB128, each distinct tree is stored once:
    //   "ASTT", u32 format version, u32 compressed size, u32 body size, brotli(body)
    // body:
    //   varint string count, each: varint byte length, utf-8
    //   varint tree count, each: varint byte length of the rest, varint node count, then per node:
    //     u8 level, varint type, varint name, varint byte size + 1 (0 = variable), varint zigzag(index - position), varint version, u8 type flags, varint meta flag
    //   varint class table count, each: varint class count, then per class, sorted by id:
    //     varint class id, varint name, varint base name + 1 (0 = none), varint (tree + 1) << 1 | abstract (tree + 1 = 0: no tree)
    //   varint version count, oldest first, each: varint name, varint class table
    // Types and names are indices of strings. An abstract class has the tree of its first concrete base.
    public sealed class UnityTypeTrees
    {
        private const string ResourceName = "AnimeStudio.TypeTrees.unity.astt";
        private const uint FormatVersion = 1;

        private static readonly Lazy<UnityTypeTrees> bundled = new(LoadBundled, LazyThreadSafetyMode.ExecutionAndPublication);

        public static UnityTypeTrees Bundled => bundled.Value;

        private readonly byte[] body;
        private readonly string[] strings;
        private readonly int[] treeOffsets;
        private readonly TypeTree[] trees;
        private readonly UnityClassTable[] tables;
        private readonly string[] versionNames;
        private readonly VersionKey[] versionKeys;
        private readonly int[] versionTables;
        private readonly Dictionary<string, int> versionIndex;

        public IReadOnlyList<string> Versions => versionNames;

        private static UnityTypeTrees LoadBundled()
        {
            using var stream = typeof(UnityTypeTrees).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"The type tree bundle {ResourceName} isn't embedded in AnimeStudio.");
            var trees = Load(stream);
            Logger.Verbose($"Loaded {trees.versionNames.Length} Unity versions of type trees ({trees.trees.Length} trees).");
            return trees;
        }

        public static UnityTypeTrees Load(Stream stream)
        {
            Span<byte> header = stackalloc byte[16];
            stream.ReadExactly(header);
            if (!header[..4].SequenceEqual("ASTT"u8))
                throw new InvalidDataException("Not a type tree bundle.");
            var format = BitConverter.ToUInt32(header[4..]);
            if (format != FormatVersion)
                throw new InvalidDataException($"Type tree bundle format {format} isn't supported, expected {FormatVersion}.");
            var compressedSize = BitConverter.ToInt32(header[8..]);
            var size = BitConverter.ToInt32(header[12..]);

            var compressed = new byte[compressedSize];
            stream.ReadExactly(compressed);
            var body = new byte[size];
            if (!BrotliDecoder.TryDecompress(compressed, body, out var written) || written != size)
                throw new InvalidDataException("The type tree bundle body doesn't decompress to its size.");
            return new UnityTypeTrees(body);
        }

        private UnityTypeTrees(byte[] body)
        {
            this.body = body;
            var r = new VarReader(body);

            strings = new string[r.Varint()];
            for (int i = 0; i < strings.Length; i++)
            {
                var length = r.Varint();
                // interned, so comparing with a literal is a reference check
                strings[i] = string.Intern(Encoding.UTF8.GetString(body, r.Position, length));
                r.Position += length;
            }

            treeOffsets = new int[r.Varint()];
            trees = new TypeTree[treeOffsets.Length];
            for (int i = 0; i < treeOffsets.Length; i++)
            {
                var length = r.Varint();
                treeOffsets[i] = r.Position;
                r.Position += length;
            }

            tables = new UnityClassTable[r.Varint()];
            for (int i = 0; i < tables.Length; i++)
            {
                var classes = new UnityClass[r.Varint()];
                for (int j = 0; j < classes.Length; j++)
                {
                    var classID = r.Varint();
                    var name = strings[r.Varint()];
                    var baseName = r.Varint();
                    var packed = r.Varint();
                    classes[j] = new UnityClass(this, classID, name, baseName == 0 ? null : strings[baseName - 1], (packed & 1) != 0, (packed >> 1) - 1);
                }
                tables[i] = new UnityClassTable(classes);
            }

            var versionCount = r.Varint();
            versionNames = new string[versionCount];
            versionKeys = new VersionKey[versionCount];
            versionTables = new int[versionCount];
            versionIndex = new Dictionary<string, int>(versionCount, StringComparer.Ordinal);
            for (int i = 0; i < versionCount; i++)
            {
                versionNames[i] = strings[r.Varint()];
                versionTables[i] = r.Varint();
                if (versionKeys != null && VersionKey.Parse(versionNames[i]) is { } key)
                    versionKeys[i] = key;
                else
                    versionKeys = null;
                versionIndex[versionNames[i]] = i;
            }

            if (r.Position != body.Length)
                throw new InvalidDataException("The type tree bundle has data after its versions.");
        }

        // same version, else the closest older one of the same major.minor, else the closest older one, else the oldest
        public string ResolveVersion(string unityVersion)
        {
            var index = ResolveIndex(unityVersion);
            return index < 0 ? null : versionNames[index];
        }

        public UnityClassTable GetTablesOfVersion(string version) =>
            versionIndex.TryGetValue(version, out var index) ? tables[versionTables[index]] : null;

        public UnityClassTable GetClasses(string unityVersion)
        {
            var index = ResolveIndex(unityVersion);
            return index < 0 ? null : tables[versionTables[index]];
        }

        public TypeTree GetTree(string unityVersion, int classID)
        {
            var classes = GetClasses(unityVersion);
            return classes != null && classes.TryGet(classID, out var unityClass) && !unityClass.IsAbstract ? unityClass.Tree : null;
        }

        private int ResolveIndex(string unityVersion)
        {
            if (unityVersion == null)
                return -1;
            if (versionIndex.TryGetValue(unityVersion, out var exact))
                return exact;
            if (versionKeys == null || VersionKey.Parse(unityVersion) is not { } key)
                return -1;

            int older = -1;
            for (int i = 0; i < versionKeys.Length && versionKeys[i].CompareTo(key) <= 0; i++)
                older = i;
            if (older >= 0 && versionKeys[older].SameMinor(key))
                return older;
            if (older + 1 < versionKeys.Length && versionKeys[older + 1].SameMinor(key))
                return older + 1;
            return older >= 0 ? older : 0;
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TypeTree[]> treesOf = new();

        public TypeTree[] TreesOf(int classID) => treesOf.GetOrAdd(classID, id =>
        {
            var seen = new HashSet<int>();
            var result = new List<TypeTree>();
            for (int v = versionNames.Length - 1; v >= 0; v--)
            {
                if (tables[versionTables[v]].TryGet(id, out var c) && !c.IsAbstract && c.TreeIndex >= 0 && seen.Add(c.TreeIndex))
                    result.Add(c.Tree);
            }
            return result.ToArray();
        });

        internal TypeTree DecodeTree(int index)
        {
            var tree = Volatile.Read(ref trees[index]);
            if (tree != null)
                return tree;

            var r = new VarReader(body) { Position = treeOffsets[index] };
            var count = r.Varint();
            var nodes = new List<TypeTreeNode>(count);
            for (int position = 0; position < count; position++)
            {
                var level = body[r.Position++];
                var type = strings[r.Varint()];
                var name = strings[r.Varint()];
                var byteSize = r.Varint() - 1;
                var zigzag = r.Varint();
                var nodeIndex = position + ((zigzag & 1) == 0 ? zigzag >> 1 : -(zigzag >> 1) - 1);
                var version = r.Varint();
                var typeFlags = body[r.Position++];
                var metaFlag = r.Varint();
                nodes.Add(new TypeTreeNode
                {
                    m_Level = level,
                    m_Type = type,
                    m_Name = name,
                    m_ByteSize = byteSize,
                    m_Index = nodeIndex,
                    m_Version = version,
                    m_TypeFlags = typeFlags,
                    m_MetaFlag = metaFlag,
                });
            }
            return Interlocked.CompareExchange(ref trees[index], new TypeTree { m_Nodes = nodes }, null) ?? trees[index];
        }

        private ref struct VarReader
        {
            private readonly byte[] data;
            public int Position;

            public VarReader(byte[] data)
            {
                this.data = data;
                Position = 0;
            }

            public int Varint()
            {
                uint value = 0;
                int shift = 0;
                while (true)
                {
                    var b = data[Position++];
                    value |= (uint)(b & 0x7F) << shift;
                    if ((b & 0x80) == 0)
                        return (int)value;
                    shift += 7;
                    if (shift > 28)
                        throw new InvalidDataException("Varint too long in the type tree bundle.");
                }
            }
        }

        // major.minor.patch, release type (alpha < beta < none < final < patch < x), build number, the rest is a game's suffix
        private readonly struct VersionKey : IComparable<VersionKey>
        {
            private static readonly Regex Pattern = new(@"^(\d+)\.(\d+)\.(\d+)(?:([abfpx])(\d+))?", RegexOptions.Compiled);

            private readonly int major, minor, patch, release, build;

            private VersionKey(int major, int minor, int patch, int release, int build)
            {
                this.major = major;
                this.minor = minor;
                this.patch = patch;
                this.release = release;
                this.build = build;
            }

            public static VersionKey? Parse(string version)
            {
                var m = Pattern.Match(version);
                if (!m.Success)
                    return null;
                var release = m.Groups[4].Success ? m.Groups[4].Value[0] switch
                {
                    'a' => 0,
                    'b' => 1,
                    'f' => 3,
                    'p' => 4,
                    _ => 5,
                } : 2;
                return new VersionKey(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                    release, m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : 0);
            }

            public bool SameMinor(VersionKey other) => major == other.major && minor == other.minor;

            public int CompareTo(VersionKey other)
            {
                var c = major.CompareTo(other.major);
                if (c == 0) c = minor.CompareTo(other.minor);
                if (c == 0) c = patch.CompareTo(other.patch);
                if (c == 0) c = release.CompareTo(other.release);
                if (c == 0) c = build.CompareTo(other.build);
                return c;
            }
        }
    }

    public sealed class UnityClassTable
    {
        private readonly UnityClass[] classes;

        internal UnityClassTable(UnityClass[] classes)
        {
            this.classes = classes;
        }

        public IReadOnlyList<UnityClass> Classes => classes;

        public bool TryGet(int classID, out UnityClass unityClass)
        {
            int lo = 0, hi = classes.Length - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var id = classes[mid].ClassID;
                if (id == classID)
                {
                    unityClass = classes[mid];
                    return true;
                }
                if (id < classID) lo = mid + 1; else hi = mid - 1;
            }
            unityClass = null;
            return false;
        }
    }

    public sealed class UnityClass
    {
        private readonly UnityTypeTrees owner;
        private readonly int treeIndex;

        internal int TreeIndex => treeIndex;

        public int ClassID { get; }
        public string Name { get; }
        public string BaseName { get; }
        public bool IsAbstract { get; }

        internal UnityClass(UnityTypeTrees owner, int classID, string name, string baseName, bool isAbstract, int treeIndex)
        {
            this.owner = owner;
            ClassID = classID;
            Name = name;
            BaseName = baseName;
            IsAbstract = isAbstract;
            this.treeIndex = treeIndex;
        }

        // shared between versions, don't modify it
        public TypeTree Tree => treeIndex < 0 ? null : owner.DecodeTree(treeIndex);

        public override string ToString() => $"{ClassID}: {Name}" + (BaseName != null ? $" <- {BaseName}" : "") + (IsAbstract ? " (abstract)" : "");
    }
}
