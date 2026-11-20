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

        // BinaryReader reads these straight from the stream, a misread object would run through the whole file
        private void Need(int count)
        {
            if (count > Remaining)
            {
                throw new EndOfStreamException("Unable to read beyond the end of the object.");
            }
        }

        public override bool ReadBoolean() { Need(1); return base.ReadBoolean(); }
        public override byte ReadByte() { Need(1); return base.ReadByte(); }
        public override sbyte ReadSByte() { Need(1); return base.ReadSByte(); }
        public override short ReadInt16() { Need(2); return base.ReadInt16(); }
        public override ushort ReadUInt16() { Need(2); return base.ReadUInt16(); }
        public override int ReadInt32() { Need(4); return base.ReadInt32(); }
        public override uint ReadUInt32() { Need(4); return base.ReadUInt32(); }
        public override long ReadInt64() { Need(8); return base.ReadInt64(); }
        public override ulong ReadUInt64() { Need(8); return base.ReadUInt64(); }
        public override float ReadSingle() { Need(4); return base.ReadSingle(); }
        public override double ReadDouble() { Need(8); return base.ReadDouble(); }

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

        public XForm ReadXForm4()
        {
            var t = ReadVector4();
            var q = ReadQuaternion();
            var s = ReadVector4();

            return new XForm(t, q, s);
        }
    }
}
