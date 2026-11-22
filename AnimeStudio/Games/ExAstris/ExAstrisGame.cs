namespace AnimeStudio
{
    public sealed class ExAstrisGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("ExAstris.layout");
            registry.Add(new Game("ExAstris", "ExAstris") { Hooks = this });
        }

        public override BlockCodec GetCodec(CompressionType type) =>
            type is CompressionType.Lz4Lit4 or CompressionType.Lz4Lit5 ? BlockCodec.Lz4Lit : base.GetCodec(type);
    }
}
