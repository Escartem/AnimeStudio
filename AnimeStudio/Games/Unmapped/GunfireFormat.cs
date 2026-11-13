using System;
using System.Linq;

namespace AnimeStudio
{
    // UnityFS behind a 0x32 bytes header, unknown game
    public sealed class GunfireFormat : FileFormat
    {
        private static readonly byte[] gunfireMagic = { 0x7C, 0x6D, 0x79, 0x72, 0x27, 0x7A, 0x73, 0x78, 0x3F };

        public override FormatStage Stage => FormatStage.Late;

        public override FileType? Detect(FileReader reader, string signature)
        {
            var magic = reader.ReadBytes(9);
            reader.Position = 0;
            Logger.Verbose($"Parsed signature is {Convert.ToHexString(magic)}");
            if (gunfireMagic.SequenceEqual(magic))
            {
                reader.Position = 0x32;
                return FileType.BundleFile;
            }
            Logger.Verbose($"Parsed signature does not match with expected signature {Convert.ToHexString(gunfireMagic)}");
            return null;
        }
    }
}
