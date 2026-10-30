using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace AnimeStudio
{
    public class SerializedFile
    {
        public AssetsManager assetsManager;
        public Game game;
        public long offset = 0;
        // files of a container share their directory
        public string fullName => fullNameDirectory != null ? Path.Combine(fullNameDirectory, fileName) : fullNamePath;
        private string fullNameDirectory;
        private string fullNamePath;
        public string originalPath;
        public string fileName;
        public int[] version = { 0, 0, 0, 0 };
        public BuildType buildType;

        public SerializedFileHeader header;
        private byte m_FileEndianess;
        public string unityVersion = "2.5.0f5";
        public BuildTarget m_TargetPlatform = BuildTarget.UnknownPlatform;
        private bool m_EnableTypeTree = true;
        public List<SerializedType> m_Types;
        public int bigIDEnabled = 0;
        // Read again after ReleaseObjectTable.
        public List<ObjectInfo> m_Objects => Table;
        private List<LocalSerializedObjectIdentifier> m_ScriptTypes;
        public List<FileIdentifier> m_Externals;
        public List<SerializedType> m_RefTypes;
        public string userInformation;
        public List<(int Key, TypeTree Tree)> ClassTrees;

        // Opens the file again when it was parked.
        public FileReader reader
        {
            get
            {
                EnsureOpen();
                return openReader;
            }
        }
        private FileReader openReader;
        // Where to reopen from, null when the file never parks.
        internal ArchiveRange? reopen;
        internal LinkedListNode<SerializedFile> openNode;
        // The path given to AssetsManager.
        public string SourcePath;
        // Comes from a saved state, located in SourcePath on first use.
        internal bool Restored;

        public SerializedFile(FileReader reader, AssetsManager assetsManager)
        {
            this.assetsManager = assetsManager;
            openReader = reader;
            game = assetsManager.Game;
            fileName = assetsManager.Intern(reader.FileName);
            var directory = Path.GetDirectoryName(reader.FullPath);
            if (directory != null && Path.Combine(directory, fileName) == reader.FullPath)
                fullNameDirectory = assetsManager.Intern(directory);
            else
                fullNamePath = reader.FullPath;
            ReadMetadata(reader, reopening: false);
        }

        private SerializedFile(AssetsManager assetsManager)
        {
            this.assetsManager = assetsManager;
            game = assetsManager.Game;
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
            file.fullNamePath = reader.ReadString();
            file.fileName = assetsManager.Intern(reader.ReadString());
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
                file.m_Externals.Add(new FileIdentifier
                {
                    fileName = assetsManager.Intern(reader.ReadString()),
                    guid = new Guid(reader.ReadBytes(16)),
                    type = reader.ReadInt32(),
                });
            }
            return file;
        }

        // Reopening a parked file keeps its ObjectInfos, version and externals and gives the infos their types back.
        private void ReadMetadata(FileReader reader, bool reopening)
        {
            // ReadHeader
            header = new SerializedFileHeader();
            header.m_MetadataSize = reader.ReadUInt32();
            header.m_FileSize = reader.ReadUInt32();
            header.m_Version = (SerializedFileFormatVersion)reader.ReadUInt32();
            header.m_DataOffset = reader.ReadUInt32();

            if (header.m_Version >= SerializedFileFormatVersion.Unknown_9)
            {
                header.m_Endianess = reader.ReadByte();
                header.m_Reserved = reader.ReadBytes(3);
                m_FileEndianess = header.m_Endianess;
            }
            else
            {
                reader.Position = header.m_FileSize - header.m_MetadataSize;
                m_FileEndianess = reader.ReadByte();
            }

            if (header.m_Version >= SerializedFileFormatVersion.LargeFilesSupport)
            {
                header.m_MetadataSize = reader.ReadUInt32();
                header.m_FileSize = reader.ReadInt64();
                header.m_DataOffset = reader.ReadInt64();
                reader.ReadInt64(); // unknown

            }

            Logger.Verbose($"File {fileName} Info: {header}");

            // ReadMetadata
            if (m_FileEndianess == 0)
            {
                reader.Endian = EndianType.LittleEndian;
                Logger.Verbose($"Endianness {reader.Endian}");
            }
            dataEndian = reader.Endian;
            if (header.m_Version >= SerializedFileFormatVersion.Unknown_7)
            {
                var fileVersion = reader.ReadStringToNull();
                if (!reopening)
                {
                    unityVersion = assetsManager.Intern(fileVersion);
                    Logger.Verbose($"Unity version {unityVersion}");
                    SetVersion(unityVersion);
                }
            }
            if (header.m_Version >= SerializedFileFormatVersion.Unknown_8)
            {
                var targetPlatform = (BuildTarget)reader.ReadInt32();
                if (!reopening)
                {
                    m_TargetPlatform = targetPlatform;
                    if (!Enum.IsDefined(typeof(BuildTarget), m_TargetPlatform))
                    {
                        Logger.Verbose($"Parsed target format {m_TargetPlatform} doesn't match any of supported formats, defaulting to {BuildTarget.UnknownPlatform}");
                        m_TargetPlatform = BuildTarget.UnknownPlatform;
                    }
                    else if (m_TargetPlatform == BuildTarget.NoTarget && game.Type.IsMhyGroup())
                    {
                        Logger.Verbose($"Selected game {game.Name} is a mhy game, forcing target format {BuildTarget.StandaloneWindows64}");
                        m_TargetPlatform = BuildTarget.StandaloneWindows64;
                    }
                    Logger.Verbose($"Target format {m_TargetPlatform}");
                }
            }
            if (header.m_Version >= SerializedFileFormatVersion.HasTypeTreeHashes)
            {
                m_EnableTypeTree = reader.ReadBoolean();
            }

            // Read Types
            int typeCount = reader.ReadInt32();
            var types = new List<SerializedType>(typeCount);
            Logger.Verbose($"Found {typeCount} serialized types");
            // before RefactorTypeData the object table changes the script index of the types, those can't be shared
            var shareTypes = header.m_Version >= SerializedFileFormatVersion.RefactorTypeData;
            for (int i = 0; i < typeCount; i++)
            {
                var type = ReadSerializedType(reader, false);
                types.Add(shareTypes ? assetsManager.SerializedTypes.GetOrAdd(type, type) : type);
            }
            m_Types = types;

            if (header.m_Version >= SerializedFileFormatVersion.Unknown_7 && header.m_Version < SerializedFileFormatVersion.Unknown_14)
            {
                bigIDEnabled = reader.ReadInt32();
            }

            // Read Objects
            int objectCount = reader.ReadInt32();
            var existingTable = reopening ? table ?? (tableSpill.HasValue ? table = ReadSpilledTable() : null) : null;
            if (existingTable != null && objectCount != existingTable.Count)
            {
                throw new InvalidDataException($"{fileName} changed since it was loaded");
            }
            var newTable = existingTable == null ? new ObjectTable(objectCount) : null;
            Logger.Verbose($"Found {objectCount} objects");
            for (int i = 0; i < objectCount; i++)
            {
                var objectInfo = new ObjectInfo();
                if (bigIDEnabled != 0)
                {
                    objectInfo.m_PathID = reader.ReadInt64();
                }
                else if (header.m_Version < SerializedFileFormatVersion.Unknown_14)
                {
                    objectInfo.m_PathID = reader.ReadInt32();
                }
                else
                {
                    reader.AlignStream();
                    objectInfo.m_PathID = reader.ReadInt64();
                }

                if (header.m_Version >= SerializedFileFormatVersion.LargeFilesSupport)
                    objectInfo.byteStart = reader.ReadInt64();
                else
                    objectInfo.byteStart = reader.ReadUInt32();

                objectInfo.byteStart += header.m_DataOffset;
                objectInfo.byteSize = reader.ReadUInt32();
                objectInfo.typeID = reader.ReadInt32();
                if (header.m_Version < SerializedFileFormatVersion.RefactoredClassId)
                {
                    objectInfo.classID = reader.ReadUInt16();
                    objectInfo.serializedType = types.Find(x => x.classID == objectInfo.typeID);
                }
                else
                {
                    var type = types[objectInfo.typeID];
                    objectInfo.serializedType = type;
                    objectInfo.classID = type.classID;
                }
                if (header.m_Version < SerializedFileFormatVersion.HasScriptTypeIndex)
                {
                    objectInfo.isDestroyed = reader.ReadUInt16();
                }
                if (header.m_Version >= SerializedFileFormatVersion.HasScriptTypeIndex && header.m_Version < SerializedFileFormatVersion.RefactorTypeData)
                {
                    var m_ScriptTypeIndex = reader.ReadInt16();
                    if (objectInfo.serializedType != null)
                        objectInfo.serializedType.m_ScriptTypeIndex = m_ScriptTypeIndex;
                }
                if (header.m_Version == SerializedFileFormatVersion.SupportsStrippedObject || header.m_Version == SerializedFileFormatVersion.RefactoredClassId)
                {
                    objectInfo.stripped = reader.ReadByte();
                }
                Logger.Verbose($"Object Info: {objectInfo}");
                if (existingTable != null)
                {
                    var existing = existingTable[i];
                    if (existing.m_PathID != objectInfo.m_PathID || existing.byteStart != objectInfo.byteStart)
                    {
                        throw new InvalidDataException($"{fileName} changed since it was loaded");
                    }
                    existing.serializedType = objectInfo.serializedType;
                }
                else
                {
                    newTable.Add(objectInfo);
                }
            }

            if (header.m_Version >= SerializedFileFormatVersion.HasScriptTypeIndex)
            {
                int scriptCount = reader.ReadInt32();
                Logger.Verbose($"Found {scriptCount} scripts");
                m_ScriptTypes = new List<LocalSerializedObjectIdentifier>();
                for (int i = 0; i < scriptCount; i++)
                {
                    var m_ScriptType = new LocalSerializedObjectIdentifier();
                    m_ScriptType.localSerializedFileIndex = reader.ReadInt32();
                    if (header.m_Version < SerializedFileFormatVersion.Unknown_14)
                    {
                        m_ScriptType.localIdentifierInFile = reader.ReadInt32();
                    }
                    else
                    {
                        reader.AlignStream();
                        m_ScriptType.localIdentifierInFile = reader.ReadInt64();
                    }
                    Logger.Verbose($"Script Info: {m_ScriptType}");
                    m_ScriptTypes.Add(m_ScriptType);
                }
            }

            int externalsCount = reader.ReadInt32();
            var externals = new List<FileIdentifier>(externalsCount);
            Logger.Verbose($"Found {externalsCount} externals");
            for (int i = 0; i < externalsCount; i++)
            {
                var m_External = new FileIdentifier();
                if (header.m_Version >= SerializedFileFormatVersion.Unknown_6)
                {
                    var tempEmpty = reader.ReadStringToNull();
                }
                if (header.m_Version >= SerializedFileFormatVersion.Unknown_5)
                {
                    m_External.guid = new Guid(reader.ReadBytes(16));
                    m_External.type = reader.ReadInt32();
                }
                m_External.fileName = assetsManager.Intern(Path.GetFileName(reader.ReadStringToNull()));
                Logger.Verbose($"External Info: {m_External}");
                externals.Add(m_External);
            }
            if (!reopening)
            {
                m_Externals = externals;
            }

            if (header.m_Version >= SerializedFileFormatVersion.SupportsRefObject)
            {
                int refTypesCount = reader.ReadInt32();
                m_RefTypes = new List<SerializedType>();
                Logger.Verbose($"Found {refTypesCount} reference types");
                for (int i = 0; i < refTypesCount; i++)
                {
                    m_RefTypes.Add(ReadSerializedType(reader, true));
                }
            }

            if (header.m_Version >= SerializedFileFormatVersion.Unknown_5)
            {
                userInformation = reader.ReadStringToNull();
            }

            if (newTable != null)
            {
                newTable.TrimExcess();
                BuildObjectIndex(newTable);
                table = newTable;
            }
            if (!reopening)
            {
                foreach (var type in types)
                {
                    if (type.m_Type != null)
                        (ClassTrees ??= new List<(int, TypeTree)>()).Add((type.m_ScriptTypeIndex >= 0 ? -1 - type.m_ScriptTypeIndex : type.classID, type.m_Type));
                }
            }

            //reader.AlignStream(16);
        }

        // shared by files of the same version, never modified
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int[] Version, BuildType BuildType)> parsedVersions = new();

        public void SetVersion(string stringVersion)
        {
            if (stringVersion != strippedVersion)
            {
                unityVersion = stringVersion;
                (version, buildType) = parsedVersions.GetOrAdd(stringVersion, static value =>
                {
                    var buildSplit = Regex.Replace(value, @"\d", "").Split(new[] { "." }, StringSplitOptions.RemoveEmptyEntries);
                    var versionSplit = Regex.Replace(value, @"\D", ".").Split(new[] { "." }, StringSplitOptions.RemoveEmptyEntries);
                    return (versionSplit.Select(int.Parse).ToArray(), new BuildType(buildSplit[0]));
                });
            }
        }

        private SerializedType ReadSerializedType(FileReader reader, bool isRefType)
        {
            Logger.Verbose($"Attempting to parse serialized" + (isRefType ? " reference" : " ") + "type");
            var type = new SerializedType();

            type.classID = reader.ReadInt32();

            if (game.Type.IsGIGroup() && BitConverter.ToBoolean(header.m_Reserved))
            {
                Logger.Verbose($"Encoded class ID {type.classID}, decoding...");
                type.classID = DecodeClassID(type.classID);
            }

            if (header.m_Version >= SerializedFileFormatVersion.RefactoredClassId)
            {
                type.m_IsStrippedType = reader.ReadBoolean();
            }

            if (header.m_Version >= SerializedFileFormatVersion.RefactorTypeData)
            {
                type.m_ScriptTypeIndex = reader.ReadInt16();
            }

            if (header.m_Version >= SerializedFileFormatVersion.HasTypeTreeHashes)
            {
                if (isRefType && type.m_ScriptTypeIndex >= 0)
                {
                    type.m_ScriptID = reader.ReadBytes(16);
                }
                else if ((header.m_Version < SerializedFileFormatVersion.RefactoredClassId && type.classID < 0) || (header.m_Version >= SerializedFileFormatVersion.RefactoredClassId && type.classID == 114))
                {
                    type.m_ScriptID = reader.ReadBytes(16);
                }
                type.m_OldTypeHash = reader.ReadBytes(16);
            }

            if (m_EnableTypeTree)
            {
                Logger.Verbose($"File has type tree enabled !!");
                if (header.m_Version >= SerializedFileFormatVersion.Unknown_12 || header.m_Version == SerializedFileFormatVersion.Unknown_10)
                {
                    type.m_Type = TypeTreeBlobRead(reader);
                }
                else
                {
                    type.m_Type = new TypeTree { m_Nodes = new List<TypeTreeNode>() };
                    ReadTypeTree(reader, type.m_Type);
                }
                if (header.m_Version >= SerializedFileFormatVersion.StoresTypeDependencies)
                {
                    if (isRefType)
                    {
                        type.m_KlassName = reader.ReadStringToNull();
                        type.m_NameSpace = reader.ReadStringToNull();
                        type.m_AsmName = reader.ReadStringToNull();
                    }
                    else
                    {
                        type.m_TypeDependencies = reader.ReadInt32Array();
                    }
                }
            }

            Logger.Verbose($"Serialized type info: {type}");
            return type;
        }

        private void ReadTypeTree(FileReader reader, TypeTree m_Type, int level = 0)
        {
            Logger.Verbose($"Attempting to parse type tree...");
            var typeTreeNode = new TypeTreeNode();
            m_Type.m_Nodes.Add(typeTreeNode);
            typeTreeNode.m_Level = level;
            typeTreeNode.m_Type = reader.ReadStringToNull();
            typeTreeNode.m_Name = reader.ReadStringToNull();
            typeTreeNode.m_ByteSize = reader.ReadInt32();
            if (header.m_Version == SerializedFileFormatVersion.Unknown_2)
            {
                var variableCount = reader.ReadInt32();
            }
            if (header.m_Version != SerializedFileFormatVersion.Unknown_3)
            {
                typeTreeNode.m_Index = reader.ReadInt32();
            }
            typeTreeNode.m_TypeFlags = reader.ReadInt32();
            typeTreeNode.m_Version = reader.ReadInt32();
            if (header.m_Version != SerializedFileFormatVersion.Unknown_3)
            {
                typeTreeNode.m_MetaFlag = reader.ReadInt32();
            }

            int childrenCount = reader.ReadInt32();
            for (int i = 0; i < childrenCount; i++)
            {
                ReadTypeTree(reader, m_Type, level + 1);
            }

            Logger.Verbose($"Type Tree Info: {m_Type}");
        }

        // every CAB repeats the type trees of its scripts
        private TypeTree TypeTreeBlobRead(FileReader reader)
        {
            Logger.Verbose($"Attempting to parse blob type tree...");
            int numberOfNodes = reader.ReadInt32();
            int stringBufferSize = reader.ReadInt32();
            Logger.Verbose($"Found {numberOfNodes} nodes and {stringBufferSize} strings");
            var hasRefTypeHash = header.m_Version >= SerializedFileFormatVersion.TypeTreeNodeWithTypeFlags;
            var nodeSize = hasRefTypeHash ? 32 : 24;
            var blob = reader.ReadBytes(checked(numberOfNodes * nodeSize + stringBufferSize));
            if (blob.Length != numberOfNodes * nodeSize + stringBufferSize)
            {
                throw new EndOfStreamException("Type tree goes past the end of the file");
            }

            var key = new TypeTreeKey(blob, reader.Endian, hasRefTypeHash);
            return assetsManager.TypeTrees.GetOrAdd(key, static (key, count) => ParseTypeTreeBlob(key, count), numberOfNodes);
        }

        private static TypeTree ParseTypeTreeBlob(TypeTreeKey key, int numberOfNodes)
        {
            var m_Type = new TypeTree { m_Nodes = new List<TypeTreeNode>(numberOfNodes) };
            using var blobReader = new EndianBinaryReader(new MemoryStream(key.Blob), key.Endian);
            for (int i = 0; i < numberOfNodes; i++)
            {
                m_Type.m_Nodes.Add(new TypeTreeNode
                {
                    m_Version = blobReader.ReadUInt16(),
                    m_Level = blobReader.ReadByte(),
                    m_TypeFlags = blobReader.ReadByte(),
                    m_TypeStrOffset = blobReader.ReadUInt32(),
                    m_NameStrOffset = blobReader.ReadUInt32(),
                    m_ByteSize = blobReader.ReadInt32(),
                    m_Index = blobReader.ReadInt32(),
                    m_MetaFlag = blobReader.ReadInt32(),
                    m_RefTypeHash = key.HasRefTypeHash ? blobReader.ReadUInt64() : 0,
                });
            }
            m_Type.m_StringBuffer = blobReader.ReadBytes((int)blobReader.Remaining);

            using (var stringBufferReader = new EndianBinaryReader(new MemoryStream(m_Type.m_StringBuffer), EndianType.LittleEndian))
            {
                foreach (var m_Node in m_Type.m_Nodes)
                {
                    m_Node.m_Type = ReadString(stringBufferReader, m_Node.m_TypeStrOffset);
                    m_Node.m_Name = ReadString(stringBufferReader, m_Node.m_NameStrOffset);
                }
            }
            return m_Type;

            string ReadString(EndianBinaryReader stringBufferReader, uint value)
            {
                var isOffset = (value & 0x80000000) == 0;
                if (isOffset)
                {
                    stringBufferReader.BaseStream.Position = value;
                    return stringBufferReader.ReadStringToNull();
                }
                var offset = value & 0x7FFFFFFF;
                if (CommonString.StringBuffer.TryGetValue(offset, out var str))
                {
                    return str;
                }
                return offset.ToString();
            }
        }

        #region Open and parked
        // A parked file keeps its table, externals and kept objects but not its reader and types. AssetsManager parks the
        // least recently used ones.

        public bool IsOpen => openReader != null;

        public void Park()
        {
            if (reopen == null)
                return;
            // A busy file is parked another time.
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
                if (assetsManager.ReleaseObjectTables)
                {
                    table = null;
                    return;
                }
                var current = table;
                if (current != null)
                {
                    foreach (var info in current)
                        info.serializedType = null;
                }
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        // Drops the object table and its summaries. False when the file is open or busy.
        public bool ReleaseObjectTable()
        {
            if ((reopen == null && !tableSpill.HasValue) || !Monitor.TryEnter(gate))
                return false;
            try
            {
                // A table in the disk cache can go even with the file open.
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

        #region Disk cache
        // MemoryStrategy.Disk: tables, scene records and raw bytes live in DiskCache, the most recently used in memory.

        private DiskCache.Entry? tableSpill;
        private DiskCache.Entry? sceneSpill;
        // Objects with their bytes in the disk cache.
        private long[] cachedBytesIDs;
        private DiskCache.Entry[] cachedBytes;
        private EndianType dataEndian;
        internal LinkedListNode<SerializedFile> spilledNode;

        // After the load pass. Files with pending objects wait for ReadPendingObjects.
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
                    tableSpill = cache.Append(writer => WriteTable(writer, current, cache));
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

        // Called when the file is the least recently used.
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

        private static void WriteTable(BinaryWriter writer, ObjectTable current, DiskCache cache)
        {
            writer.Write(current.Count);
            foreach (var info in current)
            {
                writer.Write(info.m_PathID);
                writer.Write(info.byteStart);
                writer.Write(info.byteSize);
                writer.Write(info.typeID);
                writer.Write(info.classID);
                writer.Write(info.isDestroyed);
                writer.Write(info.stripped);
                var summary = info.summary;
                writer.Write(summary != null);
                if (summary == null)
                    continue;
                writer.Write(summary.Name != null);
                if (summary.Name != null)
                    writer.Write(summary.Name);
                writer.Write(summary.FullSize);
                writer.Write(cache.ClassIndex(summary.ParsedType));
                writer.Write(summary.NameScript != null);
                if (summary.NameScript != null)
                {
                    writer.Write(summary.NameScript.m_FileID);
                    writer.Write(summary.NameScript.m_PathID);
                }
            }
        }

        // Under gate.
        private ObjectTable ReadSpilledTable()
        {
            var cache = assetsManager.DiskCache;
            using var reader = cache.OpenReader(tableSpill.Value);
            var count = reader.ReadInt32();
            var current = new ObjectTable(count);
            var types = m_Types;
            for (int i = 0; i < count; i++)
            {
                var info = new ObjectInfo
                {
                    m_PathID = reader.ReadInt64(),
                    byteStart = reader.ReadInt64(),
                    byteSize = reader.ReadUInt32(),
                    typeID = reader.ReadInt32(),
                    classID = reader.ReadInt32(),
                    isDestroyed = reader.ReadUInt16(),
                    stripped = reader.ReadByte(),
                };
                if (reader.ReadBoolean())
                {
                    var summary = new ObjectSummary();
                    if (reader.ReadBoolean())
                        summary.Name = reader.ReadString();
                    summary.FullSize = reader.ReadInt64();
                    summary.ParsedType = cache.ClassAt(reader.ReadInt32());
                    if (reader.ReadBoolean())
                        summary.NameScript = new PPtr<MonoScript>(reader.ReadInt32(), reader.ReadInt64(), this);
                    info.summary = summary;
                }
                if (types != null)
                    info.serializedType = header.m_Version < SerializedFileFormatVersion.RefactoredClassId
                        ? types.Find(x => x.classID == info.typeID)
                        : info.typeID >= 0 && info.typeID < types.Count ? types[info.typeID] : null;
                current.Add(info);
            }
            BuildObjectIndex(current);
            return current;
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

        private SceneRecords Records
        {
            get
            {
                var records = sceneRecords;
                if (records != null || !sceneSpill.HasValue)
                    return records;
                lock (gate)
                {
                    if (sceneRecords == null && sceneSpill.HasValue)
                    {
                        using var reader = assetsManager.DiskCache.OpenReader(sceneSpill.Value);
                        sceneRecords = SceneRecords.Read(reader, x => x);
                    }
                    records = sceneRecords;
                }
                assetsManager.SpilledFiles.Touch(this);
                return records;
            }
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

        // Under gate. Null when the bytes aren't cached.
        private ObjectReader CachedObjectReader(ObjectInfo info)
        {
            var index = cachedBytesIDs == null ? -1 : Array.IndexOf(cachedBytesIDs, info.m_PathID);
            if (index < 0)
                return null;
            var data = assetsManager.DiskCache.Read(cachedBytes[index]);
            return new ObjectReader(new EndianBinaryReader(new PlacedBytesStream(data, info.byteStart), dataEndian), this, info, game);
        }
        #endregion

        public void Close()
        {
            lock (gate)
            {
                openReader?.Close();
                openReader = null;
            }
        }
        #endregion

        #region Objects
        // Types accepted by ObjectFactory.IsKept are read at load and stay, the others are read on demand and cached weakly.

        // Not lock (this): files are dictionary keys, and an object with a hash code takes the slow lock path.
        private readonly object gate = new();
        // A single reference, so it can be swapped while other threads look objects up.
        private sealed class ObjectTable : List<ObjectInfo>
        {
            public ObjectTable(int capacity) : base(capacity) { }

            // Only for files not in PathID order. Arrays, most CABs have a handful of objects.
            public long[] SortedPathIDs;
            public ObjectInfo[] SortedInfos;
            public List<ObjectInfo> UniqueInfos;
        }
        private ObjectTable table;

        private ObjectTable Table
        {
            get
            {
                var current = table;
                while (current == null)
                {
                    // Another thread can drop it again in between.
                    current = LoadTable();
                }
                return current;
            }
        }
        // Allocated on first use, most files need none of these.
        private Dictionary<long, Object> keptObjects;
        private List<Object> keptList;
        private Dictionary<long, WeakReference<Object>> cachedObjects;
        // MemoryStrategy.Ram only.
        private Dictionary<long, Object> retainedObjects;
        // Until the scene tree is built.
        private SceneRecords sceneRecords;
        private HashSet<long> failedObjects;
        private HashSet<int> warnedClasses;
        private int cacheAdds;
        // Waiting for a resource file that isn't loaded yet.
        private List<ObjectInfo> pendingObjects;

        private static void BuildObjectIndex(ObjectTable m_Objects)
        {
            // Unity writes objects in PathID order, the table can be searched directly.
            var sorted = true;
            for (int i = 1; i < m_Objects.Count && sorted; i++)
                sorted = m_Objects[i - 1].m_PathID < m_Objects[i].m_PathID;
            if (sorted)
                return;

            var order = new int[m_Objects.Count];
            for (int i = 0; i < order.Length; i++)
                order[i] = i;
            // File order breaks ties, so the first of a repeated PathID wins.
            Array.Sort(order, (a, b) =>
            {
                var c = m_Objects[a].m_PathID.CompareTo(m_Objects[b].m_PathID);
                return c != 0 ? c : a.CompareTo(b);
            });
            var keys = new List<long>(order.Length);
            var values = new List<ObjectInfo>(order.Length);
            HashSet<ObjectInfo> repeated = null;
            foreach (var i in order)
            {
                var info = m_Objects[i];
                if (keys.Count > 0 && keys[^1] == info.m_PathID)
                {
                    (repeated ??= new HashSet<ObjectInfo>(ReferenceEqualityComparer.Instance)).Add(info);
                    continue;
                }
                keys.Add(info.m_PathID);
                values.Add(info);
            }
            m_Objects.SortedPathIDs = keys.ToArray();
            m_Objects.SortedInfos = values.ToArray();
            m_Objects.UniqueInfos = repeated == null ? null : m_Objects.Where(x => !repeated.Contains(x)).ToList();
        }

        // In file order, repeated PathIDs left out.
        public IReadOnlyList<ObjectInfo> ObjectInfos
        {
            get
            {
                var current = Table;
                return (IReadOnlyList<ObjectInfo>)current.UniqueInfos ?? current;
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
            var m_Objects = Table;
            if (m_Objects.SortedPathIDs != null)
            {
                var index = Array.BinarySearch(m_Objects.SortedPathIDs, pathID);
                info = index >= 0 ? m_Objects.SortedInfos[index] : null;
                return index >= 0;
            }
            // The table is sorted by PathID.
            int lo = 0, hi = m_Objects.Count - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var midID = m_Objects[mid].m_PathID;
                if (midID == pathID)
                {
                    info = m_Objects[mid];
                    return true;
                }
                if (midID < pathID)
                    lo = mid + 1;
                else
                    hi = mid - 1;
            }
            info = null;
            return false;
        }

        public static ClassIDType TypeOf(ObjectInfo info) => Enum.IsDefined(typeof(ClassIDType), info.classID) ? (ClassIDType)info.classID : ClassIDType.UnknownType;

        // The load pass: keeps the kept types, summarizes the ones summarize accepts, skips the rest.
        public void ReadObjects(Func<ClassIDType, bool> summarize, Action progress, CancellationToken token)
        {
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
                // Scene objects that aren't kept are only read for their record.
                var record = !keep && ObjectFactory.IsSceneType(type);
                var summary = !keep && !record && summarize(type);
                if (!keep && !record && !summary)
                    continue;
                if (!keep && !record && ObjectFactory.IsNameOnlySummary(type))
                {
                    SummarizeName(info, type);
                    progress();
                    continue;
                }
                var obj = ReadObject(info, deferMissingResource: true);
                if (obj != null)
                {
                    if (record)
                        (sceneRecords ??= new SceneRecords()).Add(obj);
                    if (keep || summary)
                        Store(info, obj);
                    else
                        obj.ReleaseReader();
                }
                progress();
            }
            sceneRecords?.Seal();
        }

        // Only reads the name, the object itself isn't checked until it is opened.
        private void SummarizeName(ObjectInfo info, ClassIDType type)
        {
            lock (gate)
            {
                try
                {
                    info.summary = new ObjectSummary
                    {
                        Name = ObjectFactory.ReadName(new ObjectReader(reader, this, info, game)),
                        FullSize = info.byteSize,
                        ParsedType = ObjectFactory.ClassOf(type),
                    };
                }
                catch (Exception e)
                {
                    (failedObjects ??= new HashSet<long>()).Add(info.m_PathID);
                    Logger.Error($"Unable to read the name of {type} {info.m_PathID} in {fileName}", e);
                }
            }
        }

        // Second try for pendingObjects, once every file is loaded.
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
                    (keptObjects ??= new Dictionary<long, Object>()).Add(info.m_PathID, obj);
                    (keptList ??= new List<Object>()).Add(obj);
                }
            }
            else
            {
                info.summary = ObjectSummary.From(obj);
            }
        }

        // The object is read again when asked for.
        public void Release(Object obj)
        {
            lock (gate)
            {
                if (keptObjects != null && keptObjects.Remove(obj.m_PathID))
                    keptList.Remove(obj);
                // Most GI CABs only kept their AssetBundle.
                if (keptObjects?.Count == 0)
                {
                    keptObjects = null;
                    keptList = null;
                }
            }
        }

        private bool TryGetKept(long pathID, out Object obj)
        {
            obj = null;
            var kept = keptObjects;
            return kept != null && kept.TryGetValue(pathID, out obj);
        }

        public bool TryGetObject(long pathID, out Object obj)
        {
            if (TryGetKept(pathID, out obj))
                return true;
            if (!TryGetInfo(pathID, out var info) || (!Restored && ObjectFactory.IsAlwaysKept(TypeOf(info))))
            {
                // A kept type missing here failed to parse.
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
            // Outside the lock, the components can be in other files.
            if (obj is GameObject m_GameObject)
                m_GameObject.LinkComponents();
            // Atlas links made by ProcessAssets.
            else if (Restored && obj is Sprite m_Sprite)
                assetsManager.RestoreSpriteAtlas(m_Sprite);
            return true;
        }

        // MemoryStrategy.Ram: objects read on demand stay loaded.
        public static bool RetainReadObjects;

        #region Scene
        // From the kept objects or their records.

        // In load order.
        public IEnumerable<long> GameObjectPathIDs => Records is { } records ? records.GameObjects()
            : KeptObjects.Where(x => x is GameObject).Select(x => x.m_PathID);

        // Components or children go to list when it isn't null.
        public bool TryGetSceneObject(long pathID, out SceneObject record, List<FileRef> list)
        {
            if (Records is { } records)
                return records.TryGet(pathID, out record, list);
            list?.Clear();
            if (TryGetKept(pathID, out var obj) && ObjectFactory.IsSceneType(obj.type))
                return SceneObject.Describe(obj, list ?? new List<FileRef>(), out record);
            record = default;
            return false;
        }

        public void ReleaseSceneRecords()
        {
            sceneRecords = null;
            sceneSpill = null;
        }

        // FileID 0 is this file, the others index m_Externals.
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

        // Doesn't cache what it reads, for passes over every object.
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

        // Under the lock, a park would take the types away.
        public ObjectReader CreateObjectReader(ObjectInfo info)
        {
            lock (gate)
                return NewObjectReader(info);
        }

        // Under gate. An ObjectInfo from before its table was dropped has no type, the one in the new table does.
        private ObjectReader NewObjectReader(ObjectInfo info)
        {
            if (CachedObjectReader(info) is { } cached)
                return cached;
            var fileReader = reader;
            if (info.serializedType == null && TryGetInfo(info.m_PathID, out var current))
                info = current;
            return new ObjectReader(fileReader, this, info, game);
        }

        // Same as Object.GetHash without reading the object.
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
                    // Its .resS may come with a later file.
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
        #endregion

        private static int DecodeClassID(int value)
        {
            var bytes = BitConverter.GetBytes(value);
            Array.Reverse(bytes);
            value = BitConverter.ToInt32(bytes, 0);
            return (value ^ 0x23746FBE) - 3;
        }

        public bool IsVersionStripped => unityVersion == strippedVersion;

        private const string strippedVersion = "0.0.0";
    }
}
