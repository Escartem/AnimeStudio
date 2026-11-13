using System;
using System.Linq;

namespace AnimeStudio
{
    public sealed class Blb3Format : FileFormat
    {
        private static readonly byte[] blb3Magic = { 0x42, 0x6C, 0x62, 0x03 };

        public override FormatStage Stage => FormatStage.Late;
        public override FileType? Type => FileType.Blb3File;

        public override FileType? Detect(FileReader reader, string signature)
        {
            var magic = reader.ReadBytes(4);
            reader.Position = 0;
            if (blb3Magic.SequenceEqual(magic))
            {
                return FileType.Blb3File;
            }
            Logger.Verbose($"Parsed signature does not match with expected signature {Convert.ToHexString(blb3Magic)}");
            return null;
        }

        public override ArchiveFile Open(FileReader reader, Game game) => new Blb3File(reader, reader.FullPath);

        public override bool MayHoldManyArchives => true;

        public override string ExpectedGameClass => nameof(Blb3File);
    }
}
