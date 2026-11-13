namespace AnimeStudio
{
    public sealed class UnmappedFormats : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddFormat(new Blb3Format());
            registry.AddFormat(new GunfireFormat());
        }
    }
}
