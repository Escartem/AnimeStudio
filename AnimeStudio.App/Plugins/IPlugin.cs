using System;
using System.Collections.Generic;

namespace AnimeStudio.App
{
    // needs a public class and a constructor without parameters
    public interface IPlugin
    {
        string Name { get; }
        string Description => string.Empty;
        void Register(PluginRegistry registry);

        // once the window is there, not in the CLI
        void Start(IPluginHost host) { }
    }

    public sealed class PluginRegistry
    {
        internal List<IGameModule> Games { get; } = new();
        internal List<IPluginExporter> Exporters { get; } = new();
        internal List<IPluginPreview> Previews { get; } = new();
        internal List<PluginPanel> Panels { get; } = new();
        internal List<PluginMenu> Menus { get; } = new();
        internal List<IContainerNames> ContainerNames { get; } = new();

        public void AddGame(IGameModule game) => Games.Add(game ?? throw new ArgumentNullException(nameof(game)));
        public void AddExporter(IPluginExporter exporter) => Exporters.Add(exporter ?? throw new ArgumentNullException(nameof(exporter)));
        public void AddPreview(IPluginPreview preview) => Previews.Add(preview ?? throw new ArgumentNullException(nameof(preview)));
        public void AddPanel(PluginPanel panel) => Panels.Add(panel ?? throw new ArgumentNullException(nameof(panel)));
        public void AddMenu(PluginMenu menu) => Menus.Add(menu ?? throw new ArgumentNullException(nameof(menu)));
        public void AddContainerNames(IContainerNames names) => ContainerNames.Add(names ?? throw new ArgumentNullException(nameof(names)));
    }
}
