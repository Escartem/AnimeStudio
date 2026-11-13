namespace AnimeStudio
{
    // the blocks info sizes count 0xCA extra bytes
    public sealed class NarakaGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("Naraka.layout");
            registry.AddFormat(new NarakaFormat());
            registry.Add(new Game(GameType.Naraka, "Naraka") { Hooks = this });
        }

        public override bool IsDisguisedUnityFS(string signature) => true;

        public override void FixArchiveHeader(BundleFile.Header header)
        {
            header.compressedBlocksInfoSize -= 0xCA;
            header.uncompressedBlocksInfoSize -= 0xCA;
        }
    }
}
