using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AnimeStudio
{
    public partial class SerializedFile
    {
        public FileReader reader
        {
            get
            {
                EnsureOpen();
                return openReader;
            }
        }
        private FileReader openReader;
        // null when the file never parks
        internal ArchiveRange? reopen;
        internal LinkedListNode<SerializedFile> openNode;
        public string SourcePath;
        internal bool Restored;

        public bool IsOpen => openReader != null;

        public void Park()
        {
            if (reopen == null)
                return;
            if (!Monitor.TryEnter(gate))
                return;
            try
            {
                if (openReader == null)
                    return;
                openReader = null;
                m_Types = null;
                m_RefTypes = null;
                m_ScriptTypes = null;
                if (cachedObjects != null)
                    DropCollected();
                if (assetsManager.ReleaseObjectTables)
                    table = null;
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        public TypeTree FindRefType(string name, string ns, string assembly)
        {
            lock (gate)
            {
                EnsureOpen();
                return m_RefTypes?.Find(x => x.m_KlassName == name && x.m_NameSpace == ns && x.m_AsmName == assembly)?.m_Type;
            }
        }

        public bool ReleaseObjectTable()
        {
            if ((reopen == null && !tableSpill.HasValue) || !Monitor.TryEnter(gate))
                return false;
            try
            {
                if (openReader != null && !tableSpill.HasValue)
                    return false;
                table = null;
                return true;
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        private void EnsureOpen()
        {
            if (openReader != null)
                return;
            lock (gate)
            {
                if (openReader != null)
                    return;
                FileReader reader;
                if (reopen == null && Restored)
                {
                    var located = assetsManager.Locate(this);
                    reopen = located.Range;
                    reader = located.Range.HasValue ? new FileReader(fullName, located.Range.Value.Open(), FileType.AssetsFile) : located.Reader;
                    reader.Position = 0;
                }
                else
                {
                    reader = new FileReader(fullName, reopen.Value.Open(), FileType.AssetsFile);
                }
                ReadMetadata(reader, reopening: true);
                openReader = reader;
            }
            assetsManager.OpenFiles.Touch(this);
            if (tableSpill.HasValue)
                assetsManager.SpilledFiles.Touch(this);
        }

        public void Close()
        {
            lock (gate)
            {
                openReader?.Close();
                openReader = null;
            }
        }

        #region Disk cache

        private DiskCache.Entry? tableSpill;
        private DiskCache.Entry? sceneSpill;
        private long[] cachedBytesIDs;
        private DiskCache.Entry[] cachedBytes;
        private EndianType dataEndian;
        internal LinkedListNode<SerializedFile> spilledNode;

        internal void SpillToDisk()
        {
            var cache = assetsManager.DiskCache;
            if (cache == null)
                return;
            lock (gate)
            {
                if (pendingObjects != null)
                    return;
                var current = table;
                if (current != null)
                {
                    tableSpill = cache.Append(writer => current.Write(writer, cache));
                    table = null;
                }
                if (sceneRecords != null && !sceneSpill.HasValue)
                {
                    var records = sceneRecords;
                    sceneSpill = cache.Append(records.Write);
                }
                if (sceneSpill.HasValue)
                    sceneRecords = null;
            }
        }

        internal void DropSpilled()
        {
            if (!Monitor.TryEnter(gate))
                return;
            try
            {
                if (tableSpill.HasValue)
                    table = null;
                if (sceneSpill.HasValue)
                    sceneRecords = null;
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        // under gate
        private ObjectTable ReadSpilledTable()
        {
            using var reader = assetsManager.DiskCache.OpenReader(tableSpill.Value);
            return ObjectTable.Read(reader, this, assetsManager.DiskCache);
        }

        private ObjectTable LoadTable()
        {
            if (!tableSpill.HasValue)
            {
                EnsureOpen();
                return table;
            }
            ObjectTable current;
            lock (gate)
                current = table ??= ReadSpilledTable();
            assetsManager.SpilledFiles.Touch(this);
            return current;
        }

        private SceneRecords ReadSpilledRecords()
        {
            SceneRecords records;
            // outside the lock, it can touch other files
            var current = Table;
            lock (gate)
            {
                if (sceneRecords == null && sceneSpill.HasValue)
                {
                    using var reader = assetsManager.DiskCache.OpenReader(sceneSpill.Value);
                    sceneRecords = SceneRecords.Read(reader, current);
                }
                records = sceneRecords;
            }
            assetsManager.SpilledFiles.Touch(this);
            return records;
        }

        private void CacheObjectBytes(ObjectInfo info)
        {
            lock (gate)
            {
                var fileReader = reader;
                byte[] bytes;
                lock (fileReader.BaseStream)
                {
                    fileReader.Position = info.byteStart;
                    bytes = fileReader.ReadBytes((int)info.byteSize);
                }
                var entry = assetsManager.DiskCache.Append(bytes);
                var count = cachedBytesIDs?.Length ?? 0;
                Array.Resize(ref cachedBytesIDs, count + 1);
                Array.Resize(ref cachedBytes, count + 1);
                cachedBytesIDs[count] = info.m_PathID;
                cachedBytes[count] = entry;
            }
        }

        // under gate
        private ObjectReader CachedObjectReader(ObjectInfo info)
        {
            var index = cachedBytesIDs == null ? -1 : Array.IndexOf(cachedBytesIDs, info.m_PathID);
            if (index < 0)
                return null;
            var data = assetsManager.DiskCache.Read(cachedBytes[index]);
            return new ObjectReader(new EndianBinaryReader(new PlacedBytesStream(data, info.byteStart), dataEndian), this, info, game);
        }
        #endregion

        #region Saved states
        private SerializedFile(AssetsManager assetsManager)
        {
            this.assetsManager = assetsManager;
            game = assetsManager.Game;
            gameVersion = assetsManager.SpecifyGameVersion;
            header = new SerializedFileHeader();
            Restored = true;
        }

        internal void WriteState(BinaryWriter writer)
        {
            writer.Write(SourcePath ?? fullName);
            writer.Write(fullName);
            writer.Write(fileName);
            writer.Write(originalPath != null);
            if (originalPath != null)
                writer.Write(originalPath);
            writer.Write(offset);
            writer.Write(unityVersion ?? string.Empty);
            writer.Write((int)m_TargetPlatform);
            var externals = m_Externals ?? new List<FileIdentifier>();
            writer.Write(externals.Count);
            foreach (var external in externals)
            {
                writer.Write(external.fileName ?? string.Empty);
                writer.Write(external.guid.ToByteArray());
                writer.Write(external.type);
            }
        }

        internal static SerializedFile ReadState(BinaryReader reader, AssetsManager assetsManager)
        {
            var file = new SerializedFile(assetsManager);
            file.SourcePath = assetsManager.Intern(reader.ReadString());
            var fullPath = reader.ReadString();
            file.fileName = assetsManager.Intern(reader.ReadString());
            file.SetFullName(fullPath);
            file.originalPath = reader.ReadBoolean() ? assetsManager.Intern(reader.ReadString()) : null;
            file.offset = reader.ReadInt64();
            var version = reader.ReadString();
            if (version.Length > 0)
                file.SetVersion(assetsManager.Intern(version));
            file.m_TargetPlatform = (BuildTarget)reader.ReadInt32();
            var count = reader.ReadInt32();
            file.m_Externals = new List<FileIdentifier>(count);
            for (int i = 0; i < count; i++)
            {
                file.m_Externals.Add(assetsManager.Share(new FileIdentifier(reader.ReadString(), new Guid(reader.ReadBytes(16)), reader.ReadInt32())));
            }
            return file;
        }
        #endregion
    }
}
