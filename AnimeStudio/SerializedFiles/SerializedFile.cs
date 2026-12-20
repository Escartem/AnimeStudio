using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnimeStudio
{
    public partial class SerializedFile
    {
        public AssetsManager assetsManager;
        public Game game;
        public string gameVersion;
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
        private List<LocalSerializedObjectIdentifier> m_ScriptTypes;
        public List<FileIdentifier> m_Externals;
        public List<SerializedType> m_RefTypes;
        public string userInformation;
        public List<(int Key, TypeTree Tree)> ClassTrees;
        internal System.Collections.Concurrent.ConcurrentDictionary<int, LayoutPlan> LayoutPlans;

        public SerializedFile(FileReader reader, AssetsManager assetsManager)
        {
            this.assetsManager = assetsManager;
            openReader = reader;
            game = assetsManager.Game;
            gameVersion = assetsManager.SpecifyGameVersion;
            fileName = assetsManager.Intern(reader.FileName);
            SetFullName(reader.FullPath);
            ReadMetadata(reader, reopening: false);
        }

        private void SetFullName(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (directory != null && Path.Combine(directory, fileName) == path)
                fullNameDirectory = assetsManager.Intern(directory);
            else
                fullNamePath = path;
        }

        // a parked file keeps its object table, version and externals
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
                    else if (m_TargetPlatform == BuildTarget.NoTarget && game.Hooks.DefaultTargetPlatform is { } platform)
                    {
                        Logger.Verbose($"Selected game {game.Name} forces target format {platform}");
                        m_TargetPlatform = platform;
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
            var newTable = existingTable == null ? new ObjectTable(this, objectCount) : null;
            if (header.m_Version >= SerializedFileFormatVersion.RefactoredClassId)
                newTable?.SetTypes(types);
            Logger.Verbose($"Found {objectCount} objects");
            for (int i = 0; i < objectCount; i++)
            {
                long pathID;
                if (bigIDEnabled != 0)
                {
                    pathID = reader.ReadInt64();
                }
                else if (header.m_Version < SerializedFileFormatVersion.Unknown_14)
                {
                    pathID = reader.ReadInt32();
                }
                else
                {
                    reader.AlignStream();
                    pathID = reader.ReadInt64();
                }

                var byteStart = header.m_DataOffset + (header.m_Version >= SerializedFileFormatVersion.LargeFilesSupport ? reader.ReadInt64() : reader.ReadUInt32());
                var byteSize = reader.ReadUInt32();
                var typeID = reader.ReadInt32();
                int classID;
                if (header.m_Version < SerializedFileFormatVersion.RefactoredClassId)
                    classID = reader.ReadUInt16();
                else
                    classID = types[typeID].classID;
                if (header.m_Version < SerializedFileFormatVersion.HasScriptTypeIndex)
                {
                    reader.ReadUInt16(); // isDestroyed
                }
                if (header.m_Version >= SerializedFileFormatVersion.HasScriptTypeIndex && header.m_Version < SerializedFileFormatVersion.RefactorTypeData)
                {
                    var m_ScriptTypeIndex = reader.ReadInt16();
                    if (TypeFor(typeID) is { } type)
                        type.m_ScriptTypeIndex = m_ScriptTypeIndex;
                }
                if (header.m_Version == SerializedFileFormatVersion.SupportsStrippedObject || header.m_Version == SerializedFileFormatVersion.RefactoredClassId)
                {
                    reader.ReadByte(); // stripped
                }
                Logger.Verbose($"Object {pathID}: class {classID}, type {typeID}, {byteSize} bytes at 0x{byteStart:X8}");
                if (existingTable == null)
                    newTable.Set(i, pathID, byteStart, byteSize, typeID, classID);
                else if (!existingTable.IsAt(i, pathID, byteStart))
                    throw new InvalidDataException($"{fileName} changed since it was loaded");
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
                var guid = Guid.Empty;
                var type = 0;
                if (header.m_Version >= SerializedFileFormatVersion.Unknown_6)
                {
                    var tempEmpty = reader.ReadStringToNull();
                }
                if (header.m_Version >= SerializedFileFormatVersion.Unknown_5)
                {
                    guid = new Guid(reader.ReadBytes(16));
                    type = reader.ReadInt32();
                }
                var m_External = assetsManager.Share(new FileIdentifier(Path.GetFileName(reader.ReadStringToNull()), guid, type));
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
                newTable.BuildIndex();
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
                    var numbers = versionSplit.Select(x => int.TryParse(x, out var number) ? number : 0).ToList();
                    if (numbers.Count == 0)
                        throw new InvalidDataException($"\"{value}\" isn't a Unity version, it should look like 2019.4.39f1");
                    // "2019.4" is enough when it's typed by the user
                    while (numbers.Count < 4)
                        numbers.Add(0);
                    return (numbers.ToArray(), new BuildType(buildSplit.Length > 0 ? buildSplit[0] : "f"));
                });
            }
        }

        private SerializedType ReadSerializedType(FileReader reader, bool isRefType)
        {
            Logger.Verbose($"Attempting to parse serialized" + (isRefType ? " reference" : " ") + "type");
            var type = new SerializedType();

            type.classID = game.Hooks.ReadClassID(reader.ReadInt32(), header);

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
                if (header.m_Version >= SerializedFileFormatVersion.TypeTreeWithHeader)
                {
                    type.m_Type = ReadTypeTreeWithHeader(reader);
                }
                else if (header.m_Version >= SerializedFileFormatVersion.Unknown_12 || header.m_Version == SerializedFileFormatVersion.Unknown_10)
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

        private TypeTree ReadTypeTreeWithHeader(FileReader reader)
        {
            reader.ReadBytes(16); // hash of the tree
            var size = reader.ReadInt32();
            if (size == 0)
                return null;
            var end = reader.Position + size;
            var magic = reader.ReadUInt32();
            if (magic != TypeTreeMagic)
                throw new InvalidDataException($"Unknown type tree header 0x{magic:X8}");
            reader.ReadUInt32(); // file version
            var tree = TypeTreeBlobRead(reader);
            reader.Position = end;
            return tree;
        }

        private const uint TypeTreeMagic = 0x7474686D; // mhtt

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

        public bool IsVersionStripped => unityVersion == strippedVersion;

        private const string strippedVersion = "0.0.0";
    }
}
