namespace AnimeStudio
{
    // Petit Planet
    public sealed class HYGGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("HYG_CB1.layout");
            registry.AddFormat(new HygFormat());
            registry.Add(new Game(GameType.HYG_CB1, "CBT 1", GameCategory.Hoyo) { Hooks = new MihoyoHooks(), Family = "Petit Planet" });
        }
    }
}
