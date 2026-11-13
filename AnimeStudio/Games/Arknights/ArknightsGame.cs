namespace AnimeStudio
{
    public sealed class ArknightsGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.Arknights, "Arknights") { Hooks = this });

        public override BlockCodec GetCodec(CompressionType type) => type == CompressionType.Lz4Lit4 ? BlockCodec.Lz4Ak : base.GetCodec(type);
    }
}
