namespace AnimeStudio
{
    public sealed class RewindingCadenceGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("rc.layout");
            registry.Add(new Game("RewindingCadence", "Rewinding Cadence"));
        }
    }
}
