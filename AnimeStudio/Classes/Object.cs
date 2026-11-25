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

        public ObjectReader OpenReader() => assetsFile.CreateObjectReader(info);

        public string GetHash(bool overrides = false)
        {
            if (type == ClassIDType.Texture2D && overrides)
            {
                var texture = ObjectFactory.Create(OpenReader()) as Texture2D;
                if (texture != null)
                    return Texture2DExtensions.GetImageHash(texture);
            }

            return ComputeRawHash(OpenReader()).ToString("x");
        }

        internal static ulong ComputeRawHash(ObjectReader reader)
        {
            Logger.Verbose($"Hashing raw bytes of the object with {reader.m_PathID} in file {reader.assetsFile.fileName}...");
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
            }
        }

        public OrderedDictionary ToType() => ToType(serializedType?.m_Type);

        public OrderedDictionary ToType(TypeTree tree) => tree != null ? TypeTreeHelper.ReadType(tree, OpenReader()) : null;

        public byte[] GetRawData()
        {
            Logger.Verbose($"Dumping raw bytes of the object with {m_PathID} in file {assetsFile.fileName}...");
            var reader = OpenReader();
            reader.Reset();
            return reader.ReadBytes((int)byteSize);
        }
    }
}
