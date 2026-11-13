namespace AnimeStudio
{
    // UnityFS with its own signature and header, many in one .block
    public sealed class EncrFormat : FileFormat
    {
        public override FormatStage Stage => FormatStage.Signature;
        public override FileType? Type => FileType.ENCRFile;

        public override FileType? Detect(FileReader reader, string signature) => signature == "ENCR" ? FileType.ENCRFile : null;

        public override ArchiveFile Open(FileReader reader, Game game) => new BundleFile(reader, game);

        public override bool MayHoldManyArchives => true;
    }
}
