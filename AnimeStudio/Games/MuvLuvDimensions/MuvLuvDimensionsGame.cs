using System.IO;

namespace AnimeStudio
{
    public sealed class MuvLuvDimensionsGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.MuvLuvDimensions, "Muv-Luv Dimensions") { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game) => DecryptMuvLuvDimensions(reader);

        public static FileReader DecryptMuvLuvDimensions(FileReader reader)
        {
            Logger.Verbose($"Attempting to decrypt file {reader.FileName} with Muv Luv Dimensions encryption");

            var key = new byte[] { 0xFD, 0x13, 0x7B, 0xEE, 0xC5, 0xFE, 0x50, 0x12, 0x4D, 0x38 };

            var data = reader.ReadBytes((int)reader.Remaining);
            for (int i = 0; i < data.Length; i++)
            {
                data[i] ^= key[i % key.Length];
            }

            Logger.Verbose("Decrypted Muv Luv Dimensions file successfully !!");

            MemoryStream ms = new();
            ms.Write(data);
            ms.Position = 0;
            return new FileReader(reader.FullPath, ms);
        }
    }
}
