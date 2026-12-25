using System.Collections.Generic;
using System.Linq;
using AnimeStudio.App;

namespace AssetIndex
{
    // IndexSource has what is different between the games, Repository downloads, IndexFile is what is kept of it,
    // IndexManager is what the panel and the menu work with.
    public sealed class AssetIndexPlugin : IPlugin
    {
        private const string PanelId = "AssetIndex";

        private readonly IndexManager[] managers = { new(new GenshinSource()), new(new ZenlessSource()) };

        public string Name => "Asset Index";
        public string Description => "Shows the original paths of Genshin Impact and Zenless Zone Zero assets in the Container column";

        public void Register(PluginRegistry registry)
        {
            foreach (var manager in managers)
                registry.AddContainerNames(manager);
            registry.AddPanel(new PluginPanel(PanelId, "Asset Index", host => new AssetIndexPanel(host, managers)));
            registry.AddMenu(new PluginMenu("Maps", CreateMenu));
        }

        public void Start(IPluginHost host)
        {
            foreach (var manager in managers)
                manager.Start(host);
        }

        private PluginMenuItem CreateMenu(IPluginHost host)
        {
            var items = new List<PluginMenuItem>();
            var manager = managers.FirstOrDefault(x => x.Supports(host.Game));
            if (manager != null)
            {
                items.Add(new("None", manager.UnloadAsync) { IsRadio = true, IsChecked = manager.Loaded == null });
                items.AddRange(manager.Items.Where(x => x.IsDownloaded).Select(x => new PluginMenuItem(x.Name, () => manager.LoadAsync(x)) { IsRadio = true, IsChecked = x.IsLoaded }));
                items.Add(PluginMenuItem.Separator);
            }
            items.Add(new("Download from GitHub...", () => host.ShowPanel(PanelId)) { Icon = "Github" });
            if (manager != null)
                items.Add(new("Load from file...", manager.LoadFileAsync) { Icon = "FolderOpened" });
            return new("Selected asset index") { Icon = "Library", Items = items };
        }
    }
}
