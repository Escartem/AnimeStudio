namespace AnimeStudio
{
    public sealed class FakeHeaderGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.FakeHeader, "Fake Header", GameCategory.Unity) { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game) => ParseFakeHeader(reader);

        public static FileReader ParseFakeHeader(FileReader reader)
        {
            Logger.Verbose($"Attempting to parse file {reader.FileName} with fake header");

            var stream = reader.BaseStream;
            var data = reader.ReadBytes(0x1000);
            var idx = data.Search("UnityFS");
            if (idx != -1)
            {
                Logger.Verbose($"Found fake header at offset 0x{idx:X8}");
                var idx2 = data[(idx + 1)..].Search("UnityFS");
                if (idx2 != -1)
                {
                    Logger.Verbose($"Found real header at offset 0x{idx + idx2 + 1:X8}");
                    stream = new OffsetStream(stream, idx + idx2 + 1);
                }
                else
                {
                    Logger.Verbose("Real header was not found, assuming fake header is the real one");
                    stream = new OffsetStream(stream, idx);
                }
            }

            Logger.Verbose("Parsed fake header file successfully !!");
            return new FileReader(reader.FullPath, stream);
        }
    }
}
