using System.IO;
using static AnimeStudio.CryptoHelper;

namespace AnimeStudio
{
    public sealed class EnsembleStarsGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.EnsembleStars, "Ensemble Stars") { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game) => DecryptEnsembleStar(reader);

        public static FileReader DecryptEnsembleStar(FileReader reader)
        {
            Logger.Verbose($"Attempting to decrypt file {reader.FileName} with Ensemble Star encryption");
            using (reader)
            {
                var data = reader.ReadBytes((int)reader.Length);
                var count = data.Length;

                var stride = count % 3 + 1;
                var remaining = count % 7;
                var size = remaining + ~(count % 3) + EnsembleStarKey2.Length;
                for (int i = 0; i < count; i += stride)
                {
                    var offset = i / stride;
                    var k1 = offset % EnsembleStarKey1.Length;
                    var k2 = offset % EnsembleStarKey2.Length;
                    var k3 = offset % EnsembleStarKey3.Length;

                    data[i] = (byte)(EnsembleStarKey1[k1] ^ ((size ^ EnsembleStarKey3[k3] ^ data[i] ^ EnsembleStarKey2[k2]) + remaining));
                }

                Logger.Verbose("Decrypted Ensemble Star file successfully !!");
                return new FileReader(reader.FullPath, new MemoryStream(data));
            }
        }
    }
}
