using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace AnimeStudio
{
    // packed, a big game has tens of millions of objects
    internal sealed class ObjectTable : IReadOnlyList<ObjectInfo>
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Entry
        {
            public long PathID;
            public uint Start;
            public uint Size;
            public ushort Type;
        }

        private readonly record struct TypeIDs(int TypeID, int ClassID);

        private readonly SerializedFile file;
        private readonly Entry[] entries;
        private TypeIDs[] types = Array.Empty<TypeIDs>();
        // only for files over 4 GB
        private uint[] startsHigh;
        // null when the file is already in PathID order, unity writes them that way
        private int[] byPathID;
        private HashSet<int> repeated;
        private List<int> summarized;
        private List<ObjectSummary> summaries;

        public ObjectTable(SerializedFile file, int count)
        {
            this.file = file;
            entries = new Entry[count];
        }

        // old files store a type ID instead of a position in the list of types
        internal void SetTypes(List<SerializedType> list)
        {
            types = new TypeIDs[list.Count];
            for (int i = 0; i < types.Length; i++)
                types[i] = new TypeIDs(i, list[i].classID);
        }

        public int Count => entries.Length;

        public ObjectInfo this[int index]
        {
            get
            {
                ref readonly var entry = ref entries[index];
                var (typeID, classID) = types[entry.Type];
                return new ObjectInfo(index, entry.PathID, StartAt(index), entry.Size, typeID, classID, file.TypeFor(typeID));
            }
        }

        public long PathIDAt(int index) => entries[index].PathID;

        public ClassIDType TypeAt(int index) => SerializedFile.TypeOf(types[entries[index].Type].ClassID);

        private long StartAt(int index) => entries[index].Start | (startsHigh != null ? (long)startsHigh[index] << 32 : 0);

        public void Set(int index, long pathID, long start, uint size, int typeID, int classID)
        {
            if (start > uint.MaxValue)
                (startsHigh ??= new uint[entries.Length])[index] = (uint)(start >> 32);
            entries[index] = new Entry { PathID = pathID, Start = (uint)start, Size = size, Type = TypeIndex(new TypeIDs(typeID, classID)) };
        }

        private ushort TypeIndex(TypeIDs type)
        {
            var index = type.TypeID;
            if ((uint)index < (uint)types.Length && types[index] == type)
                return (ushort)index;
            index = Array.IndexOf(types, type);
            if (index < 0)
            {
                index = types.Length;
                if (index > ushort.MaxValue)
                    throw new InvalidDataException($"{file.fileName} has too many types");
                Array.Resize(ref types, index + 1);
                types[index] = type;
            }
            return (ushort)index;
        }

        public bool IsAt(int index, long pathID, long start) => entries[index].PathID == pathID && StartAt(index) == start;

        public void BuildIndex()
        {
            var sorted = true;
            for (int i = 1; i < entries.Length && sorted; i++)
                sorted = entries[i - 1].PathID < entries[i].PathID;
            if (sorted)
                return;

            var order = new int[entries.Length];
            for (int i = 0; i < order.Length; i++)
                order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                var c = entries[a].PathID.CompareTo(entries[b].PathID);
                return c != 0 ? c : a.CompareTo(b);
            });
            var unique = new List<int>(order.Length);
            foreach (var i in order)
            {
                if (unique.Count > 0 && entries[unique[^1]].PathID == entries[i].PathID)
                    (repeated ??= new HashSet<int>()).Add(i);
                else
                    unique.Add(i);
            }
            byPathID = unique.ToArray();
        }

        public bool IsRepeated(int index) => repeated != null && repeated.Contains(index);

        public int IndexOf(long pathID)
        {
            int lo = 0, hi = (byPathID?.Length ?? entries.Length) - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var index = byPathID != null ? byPathID[mid] : mid;
                var midID = entries[index].PathID;
                if (midID == pathID)
                    return index;
                if (midID < pathID)
                    lo = mid + 1;
                else
                    hi = mid - 1;
            }
            return -1;
        }

        #region Summaries
        public void Summarize(int index, ObjectSummary summary)
        {
            summarized ??= new List<int>();
            summaries ??= new List<ObjectSummary>();
            var at = summarized.Count;
            if (at > 0 && summarized[at - 1] >= index)
            {
                at = summarized.BinarySearch(index);
                if (at >= 0)
                {
                    summaries[at] = summary;
                    return;
                }
                at = ~at;
            }
            summarized.Insert(at, index);
            summaries.Insert(at, summary);
        }

        public ObjectSummary? SummaryAt(int index)
        {
            var at = summarized?.BinarySearch(index) ?? -1;
            return at >= 0 ? summaries[at] : null;
        }

        public void TrimSummaries()
        {
            summarized?.TrimExcess();
            summaries?.TrimExcess();
        }
        #endregion

        #region Disk cache
        public void Write(BinaryWriter writer, DiskCache cache)
        {
            writer.Write(entries.Length);
            writer.Write(MemoryMarshal.AsBytes<Entry>(entries));
            writer.Write(types.Length);
            writer.Write(MemoryMarshal.AsBytes<TypeIDs>(types));
            writer.Write(startsHigh != null);
            if (startsHigh != null)
                writer.Write(MemoryMarshal.AsBytes<uint>(startsHigh));
            writer.Write(summarized?.Count ?? 0);
            for (int i = 0; i < (summarized?.Count ?? 0); i++)
            {
                var summary = summaries[i];
                writer.Write(summarized[i]);
                writer.Write(summary.Name != null);
                if (summary.Name != null)
                    writer.Write(summary.Name);
                writer.Write(summary.FullSize);
                writer.Write(cache.ClassIndex(summary.ParsedType));
                writer.Write(summary.Script.FileID);
                writer.Write(summary.Script.PathID);
            }
        }

        public static ObjectTable Read(BinaryReader reader, SerializedFile file, DiskCache cache)
        {
            var table = new ObjectTable(file, reader.ReadInt32());
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(table.entries.AsSpan()));
            table.types = new TypeIDs[reader.ReadInt32()];
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(table.types.AsSpan()));
            if (reader.ReadBoolean())
            {
                table.startsHigh = new uint[table.entries.Length];
                reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(table.startsHigh.AsSpan()));
            }
            var count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                table.Summarize(reader.ReadInt32(), new ObjectSummary
                {
                    Name = reader.ReadBoolean() ? file.assetsManager.Intern(reader.ReadString()) : null,
                    FullSize = reader.ReadInt64(),
                    ParsedType = cache.ClassAt(reader.ReadInt32()),
                    Script = new FileRef(reader.ReadInt32(), reader.ReadInt64()),
                });
            }
            table.BuildIndex();
            return table;
        }
        #endregion

        public IEnumerator<ObjectInfo> GetEnumerator()
        {
            for (int i = 0; i < entries.Length; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
