using System;
using System.Linq;

namespace AnimeStudio
{
    public sealed class HygFormat : FileFormat
    {
        private static readonly byte[] hygMagic = { 0xC3, 0x9C, 0xC3, 0xA3, 0xC3, 0x8A, 0x00 };

        public override FormatStage Stage => FormatStage.Late;
        public override FileType? Type => FileType.HygFile;

        public override FileType? Detect(FileReader reader, string signature)
        {
            var magic = reader.ReadBytes(7);
            reader.Position = 0;
            Logger.Verbose($"Parsed signature is {Convert.ToHexString(magic)}");
            if (hygMagic.SequenceEqual(magic))
            {
                return FileType.HygFile;
            }
            Logger.Verbose($"Parsed signature does not match with expected signature {Convert.ToHexString(hygMagic)}");
            return null;
        }

        public override ArchiveFile Open(FileReader reader, Game game) => new HygFile(reader, reader.FullPath);

        public override bool MayHoldManyArchives => true;

        public override string ExpectedGameClass => nameof(HygFile);
    }
}
