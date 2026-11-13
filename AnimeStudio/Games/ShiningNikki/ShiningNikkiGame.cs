namespace AnimeStudio
{
    public sealed class ShiningNikkiGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.ShiningNikki, "Shining Nikki") { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game) => FakeHeaderGame.ParseFakeHeader(reader);
    }
}
