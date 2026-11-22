namespace AnimeStudio
{
    public sealed class VfsFormat : FileFormat
    {
        public override FormatStage Stage => FormatStage.Early;
        public override FileType? Type => FileType.VFSFile;

        public override FileType? Detect(FileReader reader, string signature)
        {
            if (VFSUtils.IsValidHeader(reader, EndfieldVersion.CB3) || VFSUtils.IsValidHeader(reader, EndfieldVersion.Live))
            {
                Logger.Verbose("File is VFS !!");
                reader.Position = 0;
                return FileType.VFSFile;
            }
            return null;
        }

        public override ArchiveFile Open(FileReader reader, Game game) => new VFSFile(reader, reader.FullPath, ArknightsEndfieldGame.VersionOf(game));

        public override bool MayHoldManyArchives => true;

        public override string ExpectedGameClass => nameof(VFSFile);
    }
}
