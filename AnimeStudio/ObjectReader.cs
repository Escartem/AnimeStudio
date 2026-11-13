using System;
using System.IO;

namespace AnimeStudio
{
    public class ObjectReader : EndianBinaryReader
    {
        public SerializedFile assetsFile;
        public ObjectInfo info;
        public Game Game;
        public long m_PathID;
        public long byteStart;
        public uint byteSize;
        public ClassIDType type;
        public SerializedType serializedType;
        public BuildTarget platform;
        public SerializedFileFormatVersion m_Version;

        public FieldReader Fields;
        // The layout failed on this object.
        public bool LegacyOnly { get; internal set; }

        public int[] version => assetsFile.version;
        public BuildType buildType => assetsFile.buildType;

        public ObjectReader(EndianBinaryReader reader, SerializedFile assetsFile, ObjectInfo objectInfo, Game game) : base(StreamView.Of(reader.BaseStream, objectInfo.byteStart), reader.Endian)
        {
            this.assetsFile = assetsFile;
            info = objectInfo;
            Game = game;
            m_PathID = objectInfo.m_PathID;
            byteStart = objectInfo.byteStart;
            byteSize = objectInfo.byteSize;
            if (Enum.IsDefined(typeof(ClassIDType), objectInfo.classID))
            {
                type = (ClassIDType)objectInfo.classID;
            }
            else
            {
                // Already logged by SerializedFile, readers are recreated on demand.
                type = ClassIDType.UnknownType;
            }
            serializedType = objectInfo.serializedType;
            platform = assetsFile.m_TargetPlatform;
            m_Version = assetsFile.header.m_Version;

            Logger.Verbose($"Initialized reader for {type} object with {m_PathID} in file {assetsFile.fileName} !!");
        }

        public override int Read(byte[] buffer, int index, int count)
        {
            var pos = Position - byteStart;
            if (pos + count > byteSize)
            {
                throw new EndOfStreamException("Unable to read beyond the end of the stream.");
            }
            return base.Read(buffer, index, count);
        }

        public override byte[] ReadBytes(int count)
        {
            if (count > Remaining)
            {
                throw new EndOfStreamException("Unable to read beyond the end of the stream.");
            }
            return base.ReadBytes(count);
        }

        public void Reset()
        {
            Logger.Verbose($"Resetting reader position to object offset 0x{byteStart:X8}...");
            Position = byteStart;
        }

        public override long Remaining => byteStart + byteSize - Position;

        public int BytesLeft() => (int)Remaining;

        public Vector3 ReadVector3() => new Vector3(ReadSingle(), ReadSingle(), ReadSingle());

        // Mecanim float3 are stored as float4 before 5.4, other Vector3 never are.
        public Vector3 ReadMecanimVector3()
        {
            if (version[0] > 5 || (version[0] == 5 && version[1] >= 4))
            {
                return ReadVector3();
            }
            else
            {
                return new Vector4(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
            }
        }

        public XForm ReadXForm()
        {
            var t = ReadMecanimVector3();
            var q = ReadQuaternion();
            var s = ReadMecanimVector3();

            return new XForm(t, q, s);
        }

        public XForm ReadXForm4()
        {
            var t = ReadVector4();
            var q = ReadQuaternion();
            var s = ReadVector4();

            return new XForm(t, q, s);
        }

        public Vector3[] ReadVector3Array(int length = 0)
        {
            if (length == 0)
            {
                length = ReadInt32();
            }
            return ReadArray(ReadVector3, length, 12);
        }

        public Vector3[] ReadMecanimVector3Array()
        {
            return ReadArray(ReadMecanimVector3, ReadInt32(), 12);
        }

        public XForm[] ReadXFormArray()
        {
            return ReadArray(ReadXForm, ReadInt32(), 40);
        }
    }
}
