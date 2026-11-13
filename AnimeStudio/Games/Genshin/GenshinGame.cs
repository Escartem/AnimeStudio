using System;
using static AnimeStudio.CryptoHelper;

namespace AnimeStudio
{
    public sealed class GenshinGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("hk4e.layout");
            registry.AddLayout("hk4e.dumps.layout");
            registry.AddFormat(new BlkFormat());
            registry.AddFormat(new MhyFormat());
            var hooks = new GenshinHooks { UsesAssetIndex = true, StoresRawShaderBlobs = true };
            registry.Add(new Mhy(GameType.GI, "Live", GIMhyShiftRow, GIMhyKey, GIMhyMul, GIExpansionKey, GISBox, GIInitVector, GIInitSeed) { Hooks = new GenshinHooks { LoadsFilesInParallel = true, UsesAssetIndex = true, StoresRawShaderBlobs = true, MayHaveUpdatedGpuPrograms = true }, Family = "Genshin Impact" });
            registry.Add(new Mr0k(GameType.GI_Pack, "Pack", PackExpansionKey, blockKey: PackBlockKey) { Hooks = new PackHooks(), Family = "Genshin Impact" });
            registry.Add(new Mr0k(GameType.GI_CB1, "CBT 1") { Hooks = new MarkHooks(), Family = "Genshin Impact" });
            registry.Add(new Blk(GameType.GI_CB2, "CBT 2", GI_CBXExpansionKey, initVector: GI_CBXInitVector, initSeed: GI_CBXInitSeed) { Hooks = hooks, Family = "Genshin Impact" });
            registry.Add(new Blk(GameType.GI_CB3, "CBT 3", GI_CBXExpansionKey, initVector: GI_CBXInitVector, initSeed: GI_CBXInitSeed) { Hooks = hooks, Family = "Genshin Impact" });
            registry.Add(new Mhy(GameType.GI_CB3Pre, "CBT 3 Pre", GI_CBXMhyShiftRow, GI_CBXMhyKey, GI_CBXMhyMul, GI_CBXExpansionKey, GI_CBXSBox, GI_CBXInitVector, GI_CBXInitSeed) { Hooks = hooks, Family = "Genshin Impact" });
        }

        // the reserved bytes of the header tell when class IDs are encoded
        private static int ReadClassID(int classID, SerializedFileHeader header)
        {
            if (BitConverter.ToBoolean(header.m_Reserved))
            {
                Logger.Verbose($"Encoded class ID {classID}, decoding...");
                classID = DecodeClassID(classID);
            }
            return classID;
        }

        private static int DecodeClassID(int value)
        {
            var bytes = BitConverter.GetBytes(value);
            Array.Reverse(bytes);
            value = BitConverter.ToInt32(bytes, 0);
            return (value ^ 0x23746FBE) - 3;
        }

        private sealed class GenshinHooks : MihoyoHooks
        {
            public override int ReadClassID(int classID, SerializedFileHeader header) => GenshinGame.ReadClassID(classID, header);
        }

        private sealed class PackHooks : MihoyoHooks
        {
            public PackHooks() : base(bundlesInBlocks: true) { }

            public override int ReadClassID(int classID, SerializedFileHeader header) => GenshinGame.ReadClassID(classID, header);

            public override FileReader TransformFile(FileReader reader, Game game) => GenshinFiles.DecryptPack(reader, game);
        }

        private sealed class MarkHooks : MihoyoHooks
        {
            public override int ReadClassID(int classID, SerializedFileHeader header) => GenshinGame.ReadClassID(classID, header);

            public override FileReader TransformFile(FileReader reader, Game game) => GenshinFiles.DecryptMark(reader);
        }
    }
}
