namespace AnimeStudio
{
    public sealed class BlkFormat : FileFormat
    {
        public override FormatStage Stage => FormatStage.Signature;
        public override FileType? Type => FileType.BlkFile;

        public override FileType? Detect(FileReader reader, string signature) => signature == "blk" ? FileType.BlkFile : null;

        public override OffsetStream OpenBlocks(FileReader reader, Game game) => BlkUtils.Decrypt(reader, (Blk)game);
    }
}
