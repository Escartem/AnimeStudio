using AnimeStudio;
using AnimeStudio.App;

namespace ExamplePlugin
{
    public sealed class ExamplePlugin : IPlugin
    {
        public string Name => "Example";
        public string Description => "One of each thing a plugin can add";

        public void Register(PluginRegistry registry)
        {
            registry.AddGame(new XorGame());
            var json = new JsonText();
            registry.AddExporter(json);
            registry.AddPreview(json);
            registry.AddPanel(new PluginPanel("Example.Types", "Asset types", host => new TypesPanel(host)));
        }
    }
}
