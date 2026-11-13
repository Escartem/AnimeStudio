namespace AnimeStudio
{
    public sealed class RewindingCadenceGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("rc.layout");
            registry.AddLayout("rc.dumps.layout");
            registry.Add(new Game(GameType.RewindingCadence, "Rewinding Cadence"));
        }
    }
}
