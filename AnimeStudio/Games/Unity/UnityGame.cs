namespace AnimeStudio
{
    public sealed class UnityGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.Add(new Game("Normal", "Unity", GameCategory.Unity) { Hooks = new GameHooks { LoadsFilesInParallel = true } });
            registry.Add(new Game("UnityCN", "Unity CN", GameCategory.Hidden) { Hooks = new UnityCNHooks() });
        }
    }
}
