using System.IO;
using AnimeStudio;

namespace ExamplePlugin
{
    // A game whose files are XORed with one byte.
    public sealed class XorGame : GameHooks, IGameModule
    {
        private const byte Key = 0x5A;

        public void Register(GameRegistry registry) => registry.Add(new Game("Example.Xor", "Example XOR game") { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game)
        {
            // Files that aren't encrypted are left alone.
            var stream = reader.BaseStream;
            stream.Position = 0;
            var encrypted = stream.ReadByte() == ('U' ^ Key);
            stream.Position = 0;
            if (!encrypted)
                return reader;

            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            for (var i = 0; i < data.Length; i++)
                data[i] ^= Key;
            reader.Dispose();
            return new FileReader(reader.FullPath, new MemoryStream(data));
        }
    }
}
