using System;
using System.IO;

namespace AnimeStudio
{
    public sealed class HelixWaltz2Game : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.HelixWaltz2, "Helix Waltz 2") { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game) => ParseHelixWaltz2(reader);

        public static FileReader ParseHelixWaltz2(FileReader reader)
        {
            Logger.Verbose($"Attempting to decrypt file {reader.FileName} with Helix Waltz 2 encryption");

            var originalHeader = new byte[] { 0x55, 0x6E, 0x69, 0x74, 0x79, 0x46, 0x53, 0x00, 0x00, 0x00, 0x00, 0x07, 0x35, 0x2E, 0x78, 0x2E };

            var signature = reader.ReadStringToNull();
            reader.AlignStream();

            if (signature != "SzxFS")
            {
                Logger.Verbose($"Expected signature SzxFS, found {signature} instead, aborting...");
                reader.Position = 0;
                return reader;
            }

            var seed = reader.ReadInt32();
            reader.Position = 0x10;
            var data = reader.ReadBytes((int)reader.Remaining);

            var sbox = new byte[0x100];
            for (int i = 0; i < sbox.Length; i++)
            {
                sbox[i] = (byte)i;
            }

            var key = new byte[0x100];
            var random = new Random(seed);
            for (int i = 0; i < key.Length; i++)
            {
                var idx = random.Next(i, 0x100);
                var b = sbox[idx];
                sbox[idx] = sbox[i];
                sbox[i] = b;
                key[b] = (byte)i;
            }

            for (int i = 0; i < data.Length; i++)
            {
                var idx = data[i];
                data[i] = key[idx]; 
            }

            Logger.Verbose("Decrypted Helix Waltz 2 file successfully !!");
            MemoryStream ms = new();
            ms.Write(originalHeader);
            ms.Write(data);
            ms.Position = 0;

            return new FileReader(reader.FullPath, ms);
        }
    }
}
