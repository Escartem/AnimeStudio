using System;
using System.Collections.Generic;

namespace AnimeStudio
{
    // FileID 0 is the file itself, the others index its externals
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
        public FileRef GameObject;
        // father of a Transform, mesh of a MeshFilter or SkinnedMeshRenderer
        public FileRef Target;
        // GameObject: its components. Transform: its children.
        internal int ListStart;
        internal int ListCount;

        public bool IsTransform => Type is ClassIDType.Transform or ClassIDType.RectTransform;

        // False for objects that aren't part of the scene.
        public static bool Describe(Object obj, List<FileRef> list, out SceneObject record)
        {
            record = new SceneObject { Type = obj.type, PathID = obj.m_PathID, ListStart = list.Count };
            switch (obj)
            {
                case GameObject m_GameObject:
                    record.Name = m_GameObject.m_Name;
                    foreach (var pptr in m_GameObject.m_Components)
                        list.Add(FileRef.Of(pptr));
                    break;
                case Transform m_Transform:
                    record.GameObject = FileRef.Of(m_Transform.m_GameObject);
                    record.Target = FileRef.Of(m_Transform.m_Father);
                    foreach (var pptr in m_Transform.m_Children)
                        list.Add(FileRef.Of(pptr));
                    break;
                case MeshFilter m_MeshFilter:
                    record.GameObject = FileRef.Of(m_MeshFilter.m_GameObject);
                    record.Target = FileRef.Of(m_MeshFilter.m_Mesh);
                    break;
                case SkinnedMeshRenderer m_SkinnedMeshRenderer:
                    record.GameObject = FileRef.Of(m_SkinnedMeshRenderer.m_GameObject);
                    record.Target = FileRef.Of(m_SkinnedMeshRenderer.m_Mesh);
                    break;
                case MeshRenderer m_MeshRenderer:
                    record.GameObject = FileRef.Of(m_MeshRenderer.m_GameObject);
                    break;
                default:
                    return false;
            }
            record.ListCount = list.Count - record.ListStart;
            return true;
        }
    }

    // The scene objects of a file when they aren't kept, dropped once the tree is built. A record takes about 60 bytes,
    // a GameObject or Transform a few hundred.
    internal sealed class SceneRecords
    {
        private List<SceneObject> recording = new();
        private List<FileRef> recordingLists = new();
        private SceneObject[] objects;
        private FileRef[] lists;
        // Null when already in PathID order.
        private int[] byPathID;

        public void Add(Object obj)
        {
            if (SceneObject.Describe(obj, recordingLists, out var record))
                recording.Add(record);
        }

        public void Seal()
        {
            objects = recording.ToArray();
            lists = recordingLists.ToArray();
            recording = null;
            recordingLists = null;
            for (int i = 1; i < objects.Length; i++)
            {
                if (objects[i - 1].PathID >= objects[i].PathID)
                {
                    byPathID = new int[objects.Length];
                    for (int j = 0; j < byPathID.Length; j++)
                        byPathID[j] = j;
                    Array.Sort(byPathID, (a, b) => objects[a].PathID.CompareTo(objects[b].PathID));
                    break;
                }
            }
        }

        public bool TryGet(long pathID, out SceneObject record, List<FileRef> list)
        {
            int lo = 0, hi = objects.Length - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var index = byPathID != null ? byPathID[mid] : mid;
                var midID = objects[index].PathID;
                if (midID == pathID)
                {
                    record = objects[index];
                    if (list != null)
                    {
                        list.Clear();
                        list.AddRange(new ArraySegment<FileRef>(lists, record.ListStart, record.ListCount));
                    }
                    return true;
                }
                if (midID < pathID)
                    lo = mid + 1;
                else
                    hi = mid - 1;
            }
            record = default;
            return false;
        }

        public void Write(System.IO.BinaryWriter writer)
        {
            writer.Write(objects.Length);
            foreach (var record in objects)
            {
                writer.Write((int)record.Type);
                writer.Write(record.PathID);
                writer.Write(record.Name != null);
                if (record.Name != null)
                    writer.Write(record.Name);
                Write(writer, record.GameObject);
                Write(writer, record.Target);
                writer.Write(record.ListStart);
                writer.Write(record.ListCount);
            }
            writer.Write(lists.Length);
            foreach (var reference in lists)
                Write(writer, reference);
        }

        public static SceneRecords Read(System.IO.BinaryReader reader, Func<string, string> intern)
        {
            var records = new SceneRecords();
            var count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                records.recording.Add(new SceneObject
                {
                    Type = (ClassIDType)reader.ReadInt32(),
                    PathID = reader.ReadInt64(),
                    Name = reader.ReadBoolean() ? intern(reader.ReadString()) : null,
                    GameObject = ReadRef(reader),
                    Target = ReadRef(reader),
                    ListStart = reader.ReadInt32(),
                    ListCount = reader.ReadInt32(),
                });
            }
            count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
                records.recordingLists.Add(ReadRef(reader));
            records.Seal();
            return records;
        }

        private static void Write(System.IO.BinaryWriter writer, FileRef reference)
        {
            writer.Write(reference.FileID);
            writer.Write(reference.PathID);
        }

        private static FileRef ReadRef(System.IO.BinaryReader reader) => new(reader.ReadInt32(), reader.ReadInt64());

        public IEnumerable<long> GameObjects()
        {
            foreach (var record in objects)
            {
                if (record.Type == ClassIDType.GameObject)
                    yield return record.PathID;
            }
        }
    }
}
