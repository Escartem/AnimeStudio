using System;
using System.Linq;

namespace AnimeStudio
{
    // mhy0 and mhy1, GI and ZZZ
    public sealed class MhyFormat : FileFormat
    {
        private static readonly byte[] mhy0Magic = { 0x6D, 0x68, 0x79, 0x30 };
        private static readonly byte[] mhy1Magic = { 0x6D, 0x68, 0x79, 0x31 };

        public override FormatStage Stage => FormatStage.Late;
        public override FileType? Type => FileType.MhyFile;

        public override FileType? Detect(FileReader reader, string signature)
        {
            var magic = reader.ReadBytes(4);
            reader.Position = 0;
            Logger.Verbose($"Parsed signature is {Convert.ToHexString(magic)}");
            if (mhy0Magic.SequenceEqual(magic) || mhy1Magic.SequenceEqual(magic))
            {
                return FileType.MhyFile;
            }
            Logger.Verbose($"Parsed signature does not match with expected signature {Convert.ToHexString(mhy0Magic)} or {Convert.ToHexString(mhy1Magic)}");
            return null;
        }

        public override ArchiveFile Open(FileReader reader, Game game) => new MhyFile(reader, (Mhy)game);

        public override string ExpectedGameClass => nameof(Mhy);
    }
}
