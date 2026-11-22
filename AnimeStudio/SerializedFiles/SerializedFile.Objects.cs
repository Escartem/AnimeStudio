using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace AnimeStudio
{
    public partial class SerializedFile
    {
        // not lock (this), files are dictionary keys and an object with a hash code takes the slow lock path
        private readonly object gate = new();

        private ObjectTable table;

        private ObjectTable Table
        {
            get
            {
                var current = table;
                while (current == null)
                {
                    current = LoadTable();
                }
                return current;
            }
        }

        private List<Object> keptList;
        private Dictionary<long, Object> keptObjects;
        private const int MaxKeptWithoutIndex = 8;
        private Dictionary<long, WeakReference<Object>> cachedObjects;
        private Dictionary<long, Object> retainedObjects;
        private SceneRecords sceneRecords;
        private HashSet<long> failedObjects;
        private HashSet<int> warnedClasses;
        private int cacheAdds;
        private List<ObjectInfo> pendingObjects;

        public IReadOnlyList<ObjectInfo> m_Objects => Table;

        public IEnumerable<ObjectInfo> ObjectInfos
        {
            get
            {
                var current = Table;
                for (int i = 0; i < current.Count; i++)
                {
                    if (!current.IsRepeated(i))
                        yield return current[i];
                }
            }
        }

        public IReadOnlyList<Object> KeptObjects => (IReadOnlyList<Object>)keptList ?? Array.Empty<Object>();

        public int FailedObjectCount
        {
            get
            {
                lock (gate)
                    return failedObjects?.Count ?? 0;
            }
        }

        public bool TryGetInfo(long pathID, out ObjectInfo info)
        {
            var current = Table;
            var index = current.IndexOf(pathID);
            info = index >= 0 ? current[index] : default;
            return index >= 0;
        }

        internal int IndexOf(long pathID) => Table.IndexOf(pathID);

        internal long PathIDAt(int index) => Table.PathIDAt(index);

        public ObjectSummary? SummaryOf(ObjectInfo info) => Table.SummaryAt(info.Index);

        private static readonly FrozenSet<int> knownClasses = Enum.GetValues<ClassIDType>().Select(x => (int)x).ToFrozenSet();

        public static ClassIDType TypeOf(int classID) => knownClasses.Contains(classID) ? (ClassIDType)classID : ClassIDType.UnknownType;

        public static ClassIDType TypeOf(ObjectInfo info) => TypeOf(info.classID);

        internal SerializedType TypeFor(int typeID)
        {
            var types = m_Types;
            if (types == null)
                return null;
            if (header.m_Version < SerializedFileFormatVersion.RefactoredClassId)
                return types.Find(x => x.classID == typeID);
            return (uint)typeID < (uint)types.Count ? types[typeID] : null;
        }

        public void ReadObjects(Func<ClassIDType, bool> summarize, Action progress, CancellationToken token)
        {
            var current = Table;
            foreach (var info in ObjectInfos)
            {
                if (token.IsCancellationRequested)
                    break;
                var type = TypeOf(info);
                if (!ObjectFactory.KeepCatalogObjects && ObjectFactory.IsCatalogOnly(type) && assetsManager.DiskCache != null)
                {
                    CacheObjectBytes(info);
                    progress();
                    continue;
                }
                var keep = ObjectFactory.IsKept(type);
                var record = !keep && ObjectFactory.IsSceneType(type);
                var summary = !keep && !record && summarize(type);
                if (!keep && !record && !summary)
                    continue;
                if (summary && ObjectFactory.IsNameOnlySummary(type))
                {
                    SummarizeName(info, type);
                    progress();
                    continue;
                }
                var obj = ReadObject(info, deferMissingResource: true);
                if (obj != null)
                {
                    if (record)
                        (sceneRecords ??= new SceneRecords(current)).Add(info.Index, obj);
                    if (keep || summary)
                        Store(info, obj);
                    else
                        obj.ReleaseReader();
                }
                progress();
            }
            sceneRecords?.Seal();
            current.TrimSummaries();
        }

        private void SummarizeName(ObjectInfo info, ClassIDType type)
        {
            lock (gate)
            {
                try
                {
                    Table.Summarize(info.Index, new ObjectSummary
                    {
                        Name = assetsManager.Intern(ObjectFactory.ReadName(new ObjectReader(reader, this, info, game))),
                        FullSize = info.byteSize,
                        ParsedType = ObjectFactory.ClassOf(type),
                    });
                }
                catch (Exception e)
                {
                    (failedObjects ??= new HashSet<long>()).Add(info.m_PathID);
                    Logger.Error($"Unable to read the name of {type} {info.m_PathID} in {fileName}", e);
                }
            }
        }

        public void ReadPendingObjects()
        {
            if (pendingObjects == null)
                return;
            var pending = pendingObjects;
            pendingObjects = null;
            foreach (var info in pending)
            {
                var obj = ReadObject(info);
                if (obj != null)
                    Store(info, obj);
            }
            SpillToDisk();
        }

        private void Store(ObjectInfo info, Object obj)
        {
            obj.ReleaseReader();
            if (ObjectFactory.IsKept(TypeOf(info)))
            {
                lock (gate)
                {
                    keptList ??= new List<Object>(1);
                    if (keptObjects == null && keptList.Count == MaxKeptWithoutIndex)
                        keptObjects = keptList.ToDictionary(x => x.m_PathID);
                    keptObjects?.Add(info.m_PathID, obj);
                    keptList.Add(obj);
                }
            }
            else
            {
                Table.Summarize(info.Index, ObjectSummary.From(obj));
            }
        }

        public void Release(Object obj)
        {
            lock (gate)
            {
                if (keptList == null || !keptList.Remove(obj))
                    return;
                keptObjects?.Remove(obj.m_PathID);
                // most GI CABs only kept their AssetBundle
                if (keptList.Count == 0)
                {
                    keptObjects = null;
                    keptList = null;
                }
            }
        }

        private bool TryGetKept(long pathID, out Object obj)
        {
            obj = null;
            var list = keptList;
            if (list == null)
                return false;
            var index = keptObjects;
            if (index != null)
                return index.TryGetValue(pathID, out obj);
            obj = list.Find(x => x.m_PathID == pathID);
            return obj != null;
        }

        public bool TryGetObject(long pathID, out Object obj)
        {
            if (TryGetKept(pathID, out obj))
                return true;
            if (!TryGetInfo(pathID, out var info) || (!Restored && ObjectFactory.IsAlwaysKept(TypeOf(info))))
            {
                obj = null;
                return false;
            }
            lock (gate)
            {
                if (retainedObjects != null && retainedObjects.TryGetValue(pathID, out obj))
                    return true;
                if (cachedObjects != null && cachedObjects.TryGetValue(pathID, out var weak) && weak.TryGetTarget(out obj))
                    return true;
                obj = ReadObject(info);
                if (obj == null)
                    return false;
                obj.ReleaseReader();
                if (RetainReadObjects)
                {
                    (retainedObjects ??= new Dictionary<long, Object>())[pathID] = obj;
                }
                else
                {
                    (cachedObjects ??= new Dictionary<long, WeakReference<Object>>())[pathID] = new WeakReference<Object>(obj);
                    if (++cacheAdds % 4096 == 0)
                        DropCollected();
                }
            }
            // outside the lock, components can be in other files
            if (obj is GameObject m_GameObject)
                m_GameObject.LinkComponents();
            else if (Restored && obj is Sprite m_Sprite)
                assetsManager.RestoreSpriteAtlas(m_Sprite);
            return true;
        }

        public static bool RetainReadObjects;

        public Object ReadObjectUncached(ObjectInfo info)
        {
            if (TryGetKept(info.m_PathID, out var obj))
                return obj;
            if (!Restored && ObjectFactory.IsAlwaysKept(TypeOf(info)))
                return null;
            lock (gate)
            {
                if (retainedObjects != null && retainedObjects.TryGetValue(info.m_PathID, out obj))
                    return obj;
                if (cachedObjects != null && cachedObjects.TryGetValue(info.m_PathID, out var weak) && weak.TryGetTarget(out obj))
                    return obj;
                obj = ReadObject(info);
                obj?.ReleaseReader();
                return obj;
            }
        }

        public IEnumerable<Object> EnumerateObjects(params ClassIDType[] types)
        {
            foreach (var info in ObjectInfos)
            {
                if (Array.IndexOf(types, TypeOf(info)) >= 0 && TryGetObject(info.m_PathID, out var obj))
                    yield return obj;
            }
        }

        // under the lock, a park would take the types away
        public ObjectReader CreateObjectReader(ObjectInfo info)
        {
            lock (gate)
                return NewObjectReader(info);
        }

        // under gate
        private ObjectReader NewObjectReader(ObjectInfo info)
        {
            if (CachedObjectReader(info) is { } cached)
                return cached;
            var fileReader = reader;
            if (info.serializedType == null)
                info = new ObjectInfo(info.Index, info.m_PathID, info.byteStart, info.byteSize, info.typeID, info.classID, TypeFor(info.typeID));
            return new ObjectReader(fileReader, this, info, game);
        }

        // same as Object.GetHash without reading the object
        public string GetRawHash(ObjectInfo info)
        {
            lock (gate)
                return Object.ComputeRawHash(NewObjectReader(info)).ToString("x");
        }

        private Object ReadObject(ObjectInfo info, bool deferMissingResource = false)
        {
            lock (gate)
            {
                if (failedObjects != null && failedObjects.Contains(info.m_PathID))
                    return null;
                var objectReader = NewObjectReader(info);
                if (objectReader.type == ClassIDType.UnknownType && (warnedClasses ??= new HashSet<int>()).Add(info.classID))
                {
                    Logger.Warning($"Unknown ClassIDType {info.classID} for object with PathID {info.m_PathID} in file {fileName}");
                }
                try
                {
                    return ObjectFactory.Create(objectReader);
                }
                catch (FileNotFoundException) when (deferMissingResource)
                {
                    // its .resS may come with a later file
                    (pendingObjects ??= new List<ObjectInfo>()).Add(info);
                    return null;
                }
                catch (Exception e)
                {
                    (failedObjects ??= new HashSet<long>()).Add(info.m_PathID);
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine("Unable to load object")
                        .AppendLine($"Assets {fileName}")
                        .AppendLine($"Path {originalPath}")
                        .AppendLine($"Type {objectReader.type}")
                        .AppendLine($"PathID {info.m_PathID}")
                        .Append(e);
                    Logger.Error(sb.ToString());
                    return null;
                }
            }
        }

        // under gate
        private void DropCollected()
        {
            List<long> dead = null;
            foreach (var (pathID, weak) in cachedObjects)
            {
                if (!weak.TryGetTarget(out _))
                    (dead ??= new List<long>()).Add(pathID);
            }
            if (dead != null)
            {
                foreach (var pathID in dead)
                    cachedObjects.Remove(pathID);
            }
            if (cachedObjects.Count == 0)
                cachedObjects = null;
        }

        public void ClearObjects()
        {
            lock (gate)
            {
                keptObjects = null;
                keptList = null;
                cachedObjects = null;
                retainedObjects = null;
                sceneRecords = null;
            }
        }

        #region Scene
        private SceneRecords Records
        {
            get
            {
                if (sceneRecords is { } records)
                    return records;
                if (sceneSpill.HasValue)
                    return ReadSpilledRecords();
                if (!ObjectFactory.KeepScene || keptList == null)
                    return null;
                records = new SceneRecords(Table);
                foreach (var (index, obj) in keptList.Where(x => ObjectFactory.IsSceneType(x.type)).Select(x => (x.info.Index, x)).OrderBy(x => x.Index))
                    records.Add(index, obj);
                records.Seal();
                return sceneRecords = records;
            }
        }

        public IEnumerable<long> GameObjectPathIDs => Records?.GameObjects() ?? Array.Empty<long>();

        public int GameObjectCount => Records?.GameObjectCount ?? 0;

        public bool TryGetSceneObject(long pathID, out SceneObject record, List<FileRef> list)
        {
            if (Records is { } records)
                return records.TryGet(pathID, out record, list);
            list?.Clear();
            record = default;
            return false;
        }

        public void ReleaseSceneRecords()
        {
            sceneRecords = null;
            sceneSpill = null;
        }

        public bool TryResolve(int fileID, out SerializedFile file)
        {
            if (fileID == 0)
            {
                file = this;
                return true;
            }
            if (fileID > 0 && fileID - 1 < m_Externals.Count && assetsManager.assetsFileIndexCache.TryGetValue(m_Externals[fileID - 1].fileName, out var index))
            {
                file = assetsManager.assetsFileList[index];
                return true;
            }
            file = null;
            return false;
        }
        #endregion
    }
}
