using System;
using System.Linq;

namespace AnimeStudio
{
    public sealed class NarakaFormat : FileFormat
    {
        private static readonly byte[] narakaMagic = { 0x15, 0x1E, 0x1C, 0x0D, 0x0D, 0x23, 0x21 };

        public override FormatStage Stage => FormatStage.Late;

        public override FileType? Detect(FileReader reader, string signature)
        {
            var magic = reader.ReadBytes(7);
            reader.Position = 0;
            Logger.Verbose($"Parsed signature is {Convert.ToHexString(magic)}");
            if (narakaMagic.SequenceEqual(magic))
            {
                return FileType.BundleFile;
            }
            Logger.Verbose($"Parsed signature does not match with expected signature {Convert.ToHexString(narakaMagic)}");
            return null;
        }
    }
}
