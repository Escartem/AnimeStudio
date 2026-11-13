using static AnimeStudio.CryptoHelper;

namespace AnimeStudio
{
    public sealed class Honkai3rdGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("bh3.layout");
            registry.AddLayout("bh3.dumps.layout");
            var hooks = new Honkai3rdHooks();
            registry.Add(new Mr0k(GameType.BH3, "Live", BH3ExpansionKey, BH3SBox, BH3InitVector, BH3BlockKey) { Hooks = hooks, Family = "Honkai Impact 3rd" });
            registry.Add(new Mr0k(GameType.BH3Pre, "Pre", PackExpansionKey, blockKey: PackBlockKey) { Hooks = hooks, Family = "Honkai Impact 3rd" });
            registry.Add(new Mr0k(GameType.BH3PrePre, "Pre Pre", PackExpansionKey, blockKey: PackBlockKey) { Hooks = new PrePreHooks(), Family = "Honkai Impact 3rd" });
        }

        // a key above 11 after the signature means the header is encrypted
        private sealed class Honkai3rdHooks : MihoyoHooks
        {
            public Honkai3rdHooks() : base(bundlesInBlocks: true) { }

            public override bool ReadBundleHeader(FileReader reader, BundleFile.Header header)
            {
                var key = reader.ReadUInt32();
                if (key <= 11)
                {
                    reader.Position -= 4;
                    return false;
                }
                Logger.Verbose($"Encrypted bundle header with key {key}");
                XORShift128.InitSeed(key);

                header.version = 6;
                header.unityVersion = "5.x.x";
                header.unityRevision = "2017.4.18f1";
                return true;
            }

            public override bool ReadArchiveHeader(FileReader reader, BundleFile.Header header)
            {
                if (!XORShift128.Init)
                {
                    return false;
                }

                header.flags = (ArchiveFlags)(reader.ReadUInt32() ^ XORShift128.NextDecryptInt());
                header.size = reader.ReadInt64() ^ XORShift128.NextDecryptLong();
                header.uncompressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();
                header.compressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();

                XORShift128.Init = false;
                Logger.Verbose($"Bundle header decrypted");

                var encUnityVersion = reader.ReadStringToNull();
                var encUnityRevision = reader.ReadStringToNull();
                return true;
            }
        }

        // seeded with the file length, fields in another order
        private sealed class PrePreHooks : MihoyoHooks
        {
            public override bool ReadBundleHeader(FileReader reader, BundleFile.Header header)
            {
                Logger.Verbose($"Encrypted bundle header with key {reader.Length}");
                XORShift128.InitSeed((uint)reader.Length);

                header.version = 6;
                header.unityVersion = "5.x.x";
                header.unityRevision = "2017.4.18f1";
                return true;
            }

            public override bool ReadArchiveHeader(FileReader reader, BundleFile.Header header)
            {
                if (!XORShift128.Init)
                {
                    return false;
                }

                header.uncompressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();
                header.compressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();
                header.flags = (ArchiveFlags)(reader.ReadUInt32() ^ XORShift128.NextDecryptInt());
                header.size = reader.ReadInt64() ^ XORShift128.NextDecryptLong();
                reader.ReadUInt32(); // version

                XORShift128.Init = false;
                Logger.Verbose($"Bundle header decrypted");

                var encUnityVersion = reader.ReadStringToNull();
                var encUnityRevision = reader.ReadStringToNull();
                return true;
            }
        }
    }
}
