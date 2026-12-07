using System;

namespace AnimeStudio
{
    public enum EndfieldVersion { CB1, CB2, CB3, Live }

    public sealed class ArknightsEndfieldGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("akef.layout");
            registry.AddLayout("akef.dumps.layout");
            registry.AddFormat(new VfsFormat());
            registry.Add(new Game("ArknightsEndfield", "Arknights Endfield") { Hooks = new EndfieldHooks(EndfieldVersion.Live, null, manualOffsets: true, bundlesInBlocks: false) });
            registry.Add(new Game("ArknightsEndfieldCB3", "Arknights Endfield CBT3") { Hooks = new EndfieldHooks(EndfieldVersion.CB3, null, manualOffsets: true, bundlesInBlocks: false) });
            registry.Add(new Game("ArknightsEndfieldCB2", "Arknights Endfield CBT2") { Hooks = new EndfieldHooks(EndfieldVersion.CB2, BlockCodec.Lz4Inv, manualOffsets: true, bundlesInBlocks: true) });
            registry.Add(new Game("ArknightsEndfieldCB1", "Arknights Endfield CBT1") { Hooks = new EndfieldHooks(EndfieldVersion.CB1, BlockCodec.Lz4Ak, manualOffsets: false, bundlesInBlocks: false) });
        }

        internal static EndfieldVersion? VersionOf(Game game) => (game.Hooks as EndfieldHooks)?.Version;

        // the first block is encrypted when it starts with several 0xA6
        private sealed class EndfieldHooks : GameHooks
        {
            private readonly BlockCodec? fairGuard;
            private readonly bool manualOffsets;
            private readonly bool bundlesInBlocks;

            public EndfieldVersion Version { get; }

            public EndfieldHooks(EndfieldVersion version, BlockCodec? fairGuard, bool manualOffsets, bool bundlesInBlocks)
            {
                Version = version;
                this.fairGuard = fairGuard;
                this.manualOffsets = manualOffsets;
                this.bundlesInBlocks = bundlesInBlocks;
            }

            public override bool UsesManualOffsets => manualOffsets;

            public override bool MayHoldManyArchives(FileReader reader) => bundlesInBlocks && reader.FileType == FileType.BundleFile;

            public override BlockCodec GetCodec(CompressionType type) => fairGuard != null && type == CompressionType.Lz4Inv ? fairGuard.Value : base.GetCodec(type);

            public override Span<byte> DecryptBlock(BundleFile bundle, in BundleBlock block, Span<byte> data)
            {
                if (fairGuard != null && block.Codec is BlockCodec.Lz4 or BlockCodec.Lz4Inv or BlockCodec.Lz4Ak && block.Index == 0 && data.Length >= 32 && data[..32].Count((byte)0xa6) > 5)
                {
                    FairGuardUtils.Decrypt(data, Version);
                }
                return data;
            }
        }
    }
}
