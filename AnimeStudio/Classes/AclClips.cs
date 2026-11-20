using System;
using System.IO;
using System.Runtime.InteropServices;

namespace AnimeStudio
{
    public abstract class ACLClip
    {
        public virtual bool IsSet => false;
        public virtual uint CurveCount => 0;

        public static ACLClip Read(ref FieldReader f)
        {
            // Star Rail
            if (f.Has("m_AclClip"))
                return f.Struct<ACLClip>("m_AclClip", static (ref FieldReader s) => new MHYACLClip(ref s));
            // Genshin, Honkai 3rd, Zenless Zone Zero
            if (f.Has("m_aclClip"))
                return f.Struct<ACLClip>("m_aclClip", static (ref FieldReader s) => s.Has("m_databaseData") ? new ZZZACLClip(ref s) : new MHYACLClip(ref s));
            // Love and Deepspace
            if (f.Has("m_ACLClip"))
                return f.Struct<ACLClip>("m_ACLClip", static (ref FieldReader s) => new LnDACLClip(ref s));
            return new EmptyACLClip();
        }
    }

    public class EmptyACLClip : ACLClip
    {
    }

    public class MHYACLClip : ACLClip
    {
        public uint m_CurveCount;
        public uint m_ConstCurveCount;

        public byte[] m_ClipData;
        public byte[] m_databaseData;

        public override bool IsSet => !m_ClipData.IsNullOrEmpty();
        public override uint CurveCount => m_CurveCount;

        public MHYACLClip()
        {
            m_CurveCount = 0;
            m_ConstCurveCount = 0;
            m_ClipData = Array.Empty<byte>();
            m_databaseData = Array.Empty<byte>();
        }

        public MHYACLClip(ref FieldReader f) : this()
        {
            if (f.Has("m_clipData"))
            {
                m_ClipData = f.Bytes("m_clipData");
                m_CurveCount = f.UInt32("m_CurveCount");
            }
            else
            {
                m_ClipData = MemoryMarshal.AsBytes(f.Array<uint>("data").AsSpan()).ToArray();
                m_CurveCount = f.UInt32("curveCount");
                m_ConstCurveCount = f.UInt32("constCurveCount");
            }
            if (f.Has("m_databaseData"))
            {
                m_databaseData = f.Bytes("m_databaseData");
                if (m_databaseData.Length > 0)
                {
                    var database_header_sz = BitConverter.ToUInt32(m_databaseData);
                    if (m_databaseData.Length != (int)database_header_sz)
                        Logger.Warning($"m_databaseData buffer/header size mismatch: {m_databaseData.Length} != {database_header_sz}");
                }
            }
        }
    }

    public class LnDACLClip : ACLClip
    {
        public uint m_CurveCount;
        public byte[] m_ClipData;

        public override bool IsSet => !m_ClipData.IsNullOrEmpty();
        public override uint CurveCount => m_CurveCount;

        public LnDACLClip(ref FieldReader f)
        {
            m_CurveCount = f.UInt32("m_CurveCount");
        }
    }

    public class GIACLClip : ACLClip
    {
        public uint m_CurveCount;
        public uint m_ConstCurveCount;

        public byte[] m_ClipData;
        public byte[] m_DatabaseData;

        public override bool IsSet => !m_ClipData.IsNullOrEmpty() && !m_DatabaseData.IsNullOrEmpty();
        public override uint CurveCount => m_CurveCount;

        public GIACLClip()
        {
            m_CurveCount = 0;
            m_ConstCurveCount = 0;
            m_ClipData = Array.Empty<byte>();
            m_DatabaseData = Array.Empty<byte>();
        }

        public void Read(ObjectReader reader)
        {
            var aclTracksCount = (int)reader.ReadUInt64();
            var aclTracksOffset = reader.Position + reader.ReadInt64();
            var aclTracksCurveCount = reader.ReadUInt32();
            if (aclTracksOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            var pos = reader.Position;
            reader.Position = aclTracksOffset;

            var tracksBytes = reader.ReadBytes(aclTracksCount);
            reader.AlignStream();

            using var tracksMS = new MemoryStream();
            tracksMS.Write(tracksBytes);
            tracksMS.AlignStream();
            m_CurveCount = aclTracksCurveCount;
            m_ClipData = tracksMS.ToArray();

            reader.Position = pos;

            var aclDatabaseCount = reader.ReadInt32();
            var aclDatabaseOffset = reader.Position + reader.ReadInt64();
            var aclDatabaseCurveCount = (uint)reader.ReadUInt64();
            if (aclDatabaseOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            pos = reader.Position;
            reader.Position = aclDatabaseOffset;

            var databaseBytes = reader.ReadBytes(aclDatabaseCount);
            reader.AlignStream();

            using var databaseMS = new MemoryStream();
            databaseMS.Write(databaseBytes);
            databaseMS.AlignStream();

            m_ConstCurveCount = aclDatabaseCurveCount;
            m_DatabaseData = databaseMS.ToArray();

            reader.Position = pos;
        }
    }

    public class ZZZACLClip : MHYACLClip
    {
        // the database is in m_databaseData, its streamed bulk data in the StreamingInfo of the clip
        public byte[] m_DatabaseData = Array.Empty<byte>();

        public ZZZACLClip(ref FieldReader f) : base(ref f) { }

        public byte[] m_TransformData
        {
            get
            {
                if (m_ClipData == null || m_ClipData.Length < sizeof(uint))
                    throw new InvalidDataException("ZZZ ACL transform header is truncated.");
                var transformSize = checked((int)BitConverter.ToUInt32(m_ClipData, 0));
                if (transformSize < 32 || transformSize > m_ClipData.Length)
                    throw new InvalidDataException("ZZZ ACL transform size is invalid.");
                return m_ClipData.AsSpan(0, transformSize).ToArray();
            }
        }

        public byte[] m_ScalarData
        {
            get
            {
                if (m_ClipData == null || m_ClipData.Length < sizeof(uint))
                    throw new InvalidDataException("ZZZ ACL transform header is truncated.");
                var transformSize = checked((int)BitConverter.ToUInt32(m_ClipData, 0));
                var scalarOffset = checked(16 * ((transformSize + 15) / 16));
                if (transformSize < 32 || scalarOffset > m_ClipData.Length)
                    throw new InvalidDataException("ZZZ ACL scalar offset is invalid.");
                if (scalarOffset == m_ClipData.Length)
                    return Array.Empty<byte>();
                if (m_ClipData.Length - scalarOffset < sizeof(uint))
                    throw new InvalidDataException("ZZZ ACL scalar header is truncated.");
                var scalarSize = checked((int)BitConverter.ToUInt32(m_ClipData, scalarOffset));
                if (scalarSize < 32 || scalarSize > m_ClipData.Length - scalarOffset)
                    throw new InvalidDataException("ZZZ ACL scalar size is invalid.");
                return m_ClipData.AsSpan(scalarOffset, scalarSize).ToArray();
            }
        }
    }

    public class AnimClipAclCompressedBuffer
    {
        public int Version;
        public byte[] TransformBufferData;
        public byte[] RootMotionBufferData;
        public byte[] FloatBufferData;
        public byte[] TransformSubTrackMasks;
        public byte[] TransformSubTrackConstantMasks;
        public ushort OutputTrackCount;
        public ushort RootPosIndex;
        public ushort RootRotIndex;
        public ushort RootScaleIndex;
        public ushort RootTrackCount;
        public ushort FloatCurveCount;
        public ushort[] m_DefaultIndexs;
        public ushort[] m_ConstantIndexs;
        public float[] m_ConstantValues;

        // ACL compressed tracks (0xac11ac11)
        public AnimClipAclCompressedBuffer(ref FieldReader f)
        {
            Version = f.Struct("Header", static (ref FieldReader s) => (int)s.UInt32("Version"));
            TransformBufferData = f.Bytes("TransformBufferData");
            RootMotionBufferData = f.Bytes("RootMotionBufferData");
            FloatBufferData = f.Bytes("FloatBufferData");
            TransformSubTrackMasks = f.Bytes("TransformSubTrackMasks");
            TransformSubTrackConstantMasks = f.Bytes("TransformSubTrackConstantMasks");
            OutputTrackCount = f.UInt16("OutputTrackCount");
            RootPosIndex = f.UInt16("RootPosIndex");
            RootRotIndex = f.UInt16("RootRotIndex");
            RootScaleIndex = f.UInt16("RootScaleIndex");
            RootTrackCount = f.UInt16("RootTrackCount");
            FloatCurveCount = f.UInt16("FloatCurveCount");
            m_DefaultIndexs = f.Array<ushort>("m_DefaultIndexs");
            m_ConstantIndexs = f.Array<ushort>("m_ConstantIndexs");
            m_ConstantValues = f.Array<float>("m_ConstantValues");
        }
    }
}
