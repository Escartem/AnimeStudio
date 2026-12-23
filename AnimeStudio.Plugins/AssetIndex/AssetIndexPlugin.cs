using System.Collections.Generic;
using System.Linq;
using AnimeStudio.App;

namespace AssetIndex
{
    // Paths of the hashed containers of Genshin Impact.
    // Repository downloads, IndexFile is what is kept of it, IndexManager is what the panel and the menu work with.
    public sealed class AssetIndexPlugin : IPlugin
    {
        private const string PanelId = "AssetIndex";

        private readonly IndexManager manager = new();

        public string Name => "Asset Index";
        public string Description => "Shows the original paths of Genshin Impact assets in the Container column, from " + Repository.Name;

        public void Register(PluginRegistry registry)
        {
            registry.AddContainerNames(manager);
            registry.AddPanel(new PluginPanel(PanelId, "Asset Index", host => new AssetIndexPanel(host, manager)));
            registry.AddMenu(new PluginMenu("Maps", CreateMenu));
        }

        public void Start(IPluginHost host) => manager.Start(host);

        private PluginMenuItem CreateMenu(IPluginHost host)
        {
            var items = new List<PluginMenuItem> { new("None", manager.UnloadAsync) { IsRadio = true, IsChecked = manager.Loaded == null } };
            items.AddRange(manager.Items.Where(x => x.IsDownloaded).Select(x => new PluginMenuItem(x.Name, () => manager.LoadAsync(x)) { IsRadio = true, IsChecked = x.IsLoaded }));
            items.Add(PluginMenuItem.Separator);
            items.Add(new("Download from GitHub...", () => host.ShowPanel(PanelId)) { Icon = "Github" });
            items.Add(new("Load from file...", manager.LoadFileAsync) { Icon = "FolderOpened" });
            return new("Selected asset index") { Icon = "Library", Items = items };
        }
    }
}
