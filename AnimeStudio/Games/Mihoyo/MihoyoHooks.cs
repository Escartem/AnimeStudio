using System;

namespace AnimeStudio
{
    // casts to Mr0k fail on purpose when the selected game doesn't match, the user gets told
    public class MihoyoHooks : GameHooks
    {
        private readonly bool bundlesInBlocks;

        public MihoyoHooks(bool bundlesInBlocks = false) => this.bundlesInBlocks = bundlesInBlocks;

        public override bool MayHoldManyArchives(FileReader reader) => bundlesInBlocks && reader.FileType == FileType.BundleFile;

        public override BuildTarget? DefaultTargetPlatform => BuildTarget.StandaloneWindows64;

        public override BlockCodec GetCodec(CompressionType type) => type == CompressionType.Lz4Mr0k ? BlockCodec.Lz4 : base.GetCodec(type);

        public override Span<byte> DecryptBlocksInfo(BundleFile bundle, Span<byte> data, CompressionType type)
        {
            if (type == CompressionType.Lz4Mr0k && Mr0kUtils.IsMr0k(data))
            {
                Logger.Verbose($"Header encrypted with mr0k, decrypting...");
                data = Mr0kUtils.Decrypt(data, (Mr0k)bundle.Game).ToArray();
            }
            return data;
        }

        public override Span<byte> DecryptBlock(BundleFile bundle, in BundleBlock block, Span<byte> data)
        {
            switch (block.Codec)
            {
                case BlockCodec.Oodle:
                    if (block.Type == CompressionType.OodleMr0k && Mr0kUtils.IsMr0k(data))
                    {
                        Logger.Verbose($"Block encrypted with mr0k, decrypting...");
                        data = Mr0kUtils.Decrypt(data, (Mr0k)bundle.Game);
                    }
                    break;
                case BlockCodec.Lz4:
                    if (block.Type == CompressionType.Lz4Mr0k && Mr0kUtils.IsMr0k(data))
                    {
                        Logger.Verbose($"Block encrypted with mr0k, decrypting...");
                        data = Mr0kUtils.Decrypt(data, (Mr0k)bundle.Game);
                    }
                    break;
            }
            return data;
        }
    }
}
