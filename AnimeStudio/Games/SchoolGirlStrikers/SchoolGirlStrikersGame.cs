using System.IO;

namespace AnimeStudio
{
    public sealed class SchoolGirlStrikersGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.SchoolGirlStrikers, "Schoolgirl Strikers") { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game) => DecryptSchoolGirlStrikers(reader);

        public static FileReader DecryptSchoolGirlStrikers(FileReader reader)
        {
            Logger.Verbose($"Attempting to decrypt file {reader.FileName} with School Girl Strikers encryption");

            var data = reader.ReadBytes((int)reader.Remaining);

            byte key = 0xFF;
            var stride = data.Length % 7 + 3;
            for (int i = 1; i < data.Length; i++)
            {
                if (i % stride != 0)
                {
                    data[i] ^= key;
                }
                else
                {
                    key = (byte)~key;
                }
            }

            Logger.Verbose("Decrypted School Girl Strikers file successfully !!");

            MemoryStream ms = new();
            ms.Write(data);
            ms.Position = 0;
            return new FileReader(reader.FullPath, ms);
        }
    }
}
