using System;

namespace AnimeStudio
{
    // the key is static, one block at a time
    public class UnityCNHooks : GameHooks
    {
        public override bool ParallelBlockDecode => false;

        public override void OpenArchive(BundleFile bundle, FileReader reader) => ReadUnityCN(bundle, reader);

        protected static void ReadUnityCN(BundleFile bundle, FileReader reader)
        {
            Logger.Verbose($"Attempting to decrypt file {reader.FileName} with UnityCN encryption");
            ArchiveFlags mask;

            var version = bundle.ParseVersion();
            //Flag changed it in these versions
            if (version[0] < 2020 || //2020 and earlier
                (version[0] == 2020 && version[1] == 3 && version[2] <= 34) || //2020.3.34 and earlier
                (version[0] == 2021 && version[1] == 3 && version[2] <= 2) || //2021.3.2 and earlier
                (version[0] == 2022 && version[1] == 3 && version[2] <= 1)) //2022.3.1 and earlier
            {
                mask = ArchiveFlags.BlockInfoNeedPaddingAtStart;
                bundle.HasBlockInfoNeedPaddingAtStart = false;
            }
            else
            {
                mask = ArchiveFlags.UnityCNEncryption;
                bundle.HasBlockInfoNeedPaddingAtStart = true;
            }

            Logger.Verbose($"Mask set to {mask}");

            if ((bundle.m_Header.flags & mask) != 0 || (bundle.m_Header.flags & ArchiveFlags.UnityCNEncryption2) != 0)
            {
                Logger.Verbose($"Encryption flag exist, file is encrypted, attempting to decrypt");
                bundle.CryptoState = new UnityCN(reader);
            }
        }

        public override Span<byte> DecryptBlock(BundleFile bundle, in BundleBlock block, Span<byte> data)
        {
            if (block.Codec == BlockCodec.Lz4 && ((int)block.Info.flags & 0x100) != 0)
            {
                Logger.Verbose($"Decrypting block with UnityCN...");
                ((UnityCN)bundle.CryptoState).DecryptBlock(block.Buffer, (int)block.Info.compressedSize, block.Index);
            }
            return data;
        }
    }
}
