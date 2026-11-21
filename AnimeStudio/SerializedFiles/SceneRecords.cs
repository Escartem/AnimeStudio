using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace AnimeStudio
{
    // FileID 0 is the file itself, the others index its externals
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public readonly record struct FileRef(int FileID, long PathID)
    {
        public static FileRef Of<T>(PPtr<T> pptr) where T : Object => new(pptr.m_FileID, pptr.m_PathID);

        public PPtr<T> In<T>(SerializedFile file) where T : Object => new(FileID, PathID, file);
    }

    public struct SceneObject
    {
        public ClassIDType Type;
        public long PathID;
        public string Name;
        public int Ordinal;
        public FileRef GameObject;
        // father of a Transform, mesh of a MeshFilter or SkinnedMeshRenderer
        public FileRef Target;

        public bool IsTransform => Type is ClassIDType.Transform or ClassIDType.RectTransform;
    }

    // 4 bytes per reference, a kept Transform takes a few hundred
    internal sealed class SceneRecords
    {
        private struct Record
        {
            public int Object;
            public int Owner;
            public int Target;
            public int ListEnd;
        }

        private const int Null = -1;

        private readonly ObjectTable table;
        private readonly List<Record> records = new();
        private readonly List<string> names = new();
        private readonly List<int> lists = new();
        private readonly List<FileRef> others = new();

        public SceneRecords(ObjectTable table)
        {
            this.table = table;
        }

        public int GameObjectCount => names.Count;

        public void Add(int index, Object obj)
        {
            var record = new Record { Object = index, Owner = Null, Target = Null };
            switch (obj)
            {
                case GameObject m_GameObject:
                    record.Owner = names.Count;
                    names.Add(m_GameObject.m_Name);
                    foreach (var pptr in m_GameObject.m_Components)
                        lists.Add(Pack(FileRef.Of(pptr)));
                    break;
                case Transform m_Transform:
                    record.Owner = Pack(FileRef.Of(m_Transform.m_GameObject));
                    record.Target = Pack(FileRef.Of(m_Transform.m_Father));
                    foreach (var pptr in m_Transform.m_Children)
                        lists.Add(Pack(FileRef.Of(pptr)));
                    break;
                case MeshFilter m_MeshFilter:
                    record.Owner = Pack(FileRef.Of(m_MeshFilter.m_GameObject));
                    record.Target = Pack(FileRef.Of(m_MeshFilter.m_Mesh));
                    break;
                case SkinnedMeshRenderer m_SkinnedMeshRenderer:
                    record.Owner = Pack(FileRef.Of(m_SkinnedMeshRenderer.m_GameObject));
                    record.Target = Pack(FileRef.Of(m_SkinnedMeshRenderer.m_Mesh));
                    break;
                case MeshRenderer m_MeshRenderer:
                    record.Owner = Pack(FileRef.Of(m_MeshRenderer.m_GameObject));
                    break;
                default:
                    return;
            }
            record.ListEnd = lists.Count;
            records.Add(record);
        }

        public void Seal()
        {
            records.TrimExcess();
            names.TrimExcess();
            lists.TrimExcess();
            others.TrimExcess();
        }

        private int Pack(FileRef reference)
        {
            if (reference.PathID == 0)
                return Null;
            var index = reference.FileID == 0 ? table.IndexOf(reference.PathID) : -1;
            if (index >= 0)
                return index;
            others.Add(reference);
            return Null - others.Count;
        }

        private FileRef Unpack(int reference) => reference switch
        {
            >= 0 => new FileRef(0, table.PathIDAt(reference)),
            Null => default,
            _ => others[Null - 1 - reference],
        };

        public bool TryGet(long pathID, out SceneObject result, List<FileRef> list)
        {
            var index = table.IndexOf(pathID);
            int lo = index < 0 ? 1 : 0, hi = index < 0 ? 0 : records.Count - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var record = records[mid];
                if (record.Object == index)
                {
                    var type = table.TypeAt(index);
                    var isGameObject = type == ClassIDType.GameObject;
                    result = new SceneObject
                    {
                        Type = type,
                        PathID = pathID,
                        Name = isGameObject ? names[record.Owner] : null,
                        Ordinal = isGameObject ? record.Owner : -1,
                        GameObject = isGameObject ? default : Unpack(record.Owner),
                        Target = Unpack(record.Target),
                    };
                    if (list != null)
                    {
                        list.Clear();
                        for (int i = mid > 0 ? records[mid - 1].ListEnd : 0; i < record.ListEnd; i++)
                            list.Add(Unpack(lists[i]));
                    }
                    return true;
                }
                if (record.Object < index)
                    lo = mid + 1;
                else
                    hi = mid - 1;
            }
            result = default;
            list?.Clear();
            return false;
        }

        public IEnumerable<long> GameObjects()
        {
            foreach (var record in records)
            {
                if (table.TypeAt(record.Object) == ClassIDType.GameObject)
                    yield return table.PathIDAt(record.Object);
            }
        }

        public void Write(BinaryWriter writer)
        {
            Write(writer, records);
            Write(writer, lists);
            Write(writer, others);
            writer.Write(names.Count);
            foreach (var name in names)
                writer.Write(name ?? string.Empty);
        }

        public static SceneRecords Read(BinaryReader reader, ObjectTable table)
        {
            var result = new SceneRecords(table);
            Read(reader, result.records);
            Read(reader, result.lists);
            Read(reader, result.others);
            var count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
                result.names.Add(reader.ReadString());
            return result;
        }

        private static void Write<T>(BinaryWriter writer, List<T> values) where T : unmanaged
        {
            writer.Write(values.Count);
            writer.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values)));
        }

        private static void Read<T>(BinaryReader reader, List<T> values) where T : unmanaged
        {
            CollectionsMarshal.SetCount(values, reader.ReadInt32());
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values)));
        }
    }
}
