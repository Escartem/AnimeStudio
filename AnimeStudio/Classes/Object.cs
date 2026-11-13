using K4os.Hash.xxHash;
using Newtonsoft.Json;
using System;
using System.Buffers;
using System.Collections.Specialized;

namespace AnimeStudio
{
    public class Object
    {
        [JsonIgnore]
        public SerializedFile assetsFile;
        [JsonIgnore]
        public ObjectInfo info;
        // Recreated on demand, keeping one per loaded object takes gigabytes.
        [JsonIgnore]
        public ObjectReader reader => _reader ??= assetsFile.CreateObjectReader(info);
        private ObjectReader _reader;
        [JsonIgnore]
        public long m_PathID;
        [JsonIgnore]
        public int[] version;
        [JsonIgnore]
        protected BuildType buildType;
        [JsonIgnore]
        public BuildTarget platform;
        [JsonIgnore]
        public ClassIDType type;
        [JsonIgnore]
        public SerializedType serializedType;
        [JsonIgnore]
        public uint byteSize;

        public virtual string Name => string.Empty;

        public Object(ObjectReader reader)
        {
            _reader = reader;
            reader.Reset();
            assetsFile = reader.assetsFile;
            info = reader.info;
            type = reader.type;
            m_PathID = reader.m_PathID;
            version = reader.version;
            buildType = reader.buildType;
            platform = reader.platform;
            serializedType = reader.serializedType;
            byteSize = reader.byteSize;

            Logger.Verbose($"Attempting to read object {type} with {m_PathID} in file {assetsFile.fileName}, starting from offset 0x{reader.byteStart:X8} with size of 0x{byteSize:X8} !!");

            Layouts.Begin(reader);
            if (!reader.Fields.IsActive && platform == BuildTarget.NoTarget)
            {
                var m_ObjectHideFlags = reader.ReadUInt32();
            }
        }

        public void ReleaseReader() => _reader = null;

        public string GetHash(bool overrides = false)
        {
            if (type == ClassIDType.Texture2D && overrides)
            {
                var pos = reader.Position;
                reader.Reset();
                var texture = ObjectFactory.Create(reader) as Texture2D;
                reader.Position = pos;
                if (texture != null)
                    return Texture2DExtensions.GetImageHash(texture);
            }

            return ComputeRawHash(reader).ToString("x");
        }

        internal static ulong ComputeRawHash(ObjectReader reader)
        {
            Logger.Verbose($"Hashing raw bytes of the object with {reader.m_PathID} in file {reader.assetsFile.fileName}...");
            long pos = reader.Position;
            reader.Reset();

            var hasher = new XXH64();
            int remaining = (int)reader.byteSize;
            // in chunks, some objects are over 100MB
            byte[] buffer = ArrayPool<byte>.Shared.Rent(0x10000);
            try
            {
                while (remaining > 0)
                {
                    int toRead = Math.Min(remaining, buffer.Length);
                    int read = reader.Read(buffer, 0, toRead);
                    if (read <= 0)
                    {
                        break;
                    }
                    hasher.Update(buffer, 0, read);
                    remaining -= read;
                }
                return hasher.Digest();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                reader.Position = pos;
            }
        }

        public string Dump()
        {
            if (serializedType?.m_Type != null)
            {
                return TypeTreeHelper.ReadTypeString(serializedType.m_Type, reader);
            }
            return null;
        }

        public string Dump(TypeTree m_Type)
        {
            if (m_Type != null)
            {
                return TypeTreeHelper.ReadTypeString(m_Type, reader);
            }
            return null;
        }

        public OrderedDictionary ToType()
        {
            if (serializedType?.m_Type != null)
            {
                return TypeTreeHelper.ReadType(serializedType.m_Type, reader);
            }
            return null;
        }

        public OrderedDictionary ToType(TypeTree m_Type)
        {
            if (m_Type != null)
            {
                return TypeTreeHelper.ReadType(m_Type, reader);
            }
            return null;
        }

        public byte[] GetRawData()
        {
            Logger.Verbose($"Dumping raw bytes of the object with {m_PathID} in file {assetsFile.fileName}...");
            long pos = reader.Position;
            reader.Reset();
            byte[] data = reader.ReadBytes((int)byteSize);
            reader.Position = pos;
            return data;
        }
    }
}
