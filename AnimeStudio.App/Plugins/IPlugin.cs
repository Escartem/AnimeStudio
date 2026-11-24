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
    }

    public sealed class PluginRegistry
    {
        internal List<IGameModule> Games { get; } = new();
        internal List<IPluginExporter> Exporters { get; } = new();
        internal List<IPluginPreview> Previews { get; } = new();
        internal List<PluginPanel> Panels { get; } = new();

        public void AddGame(IGameModule game) => Games.Add(game ?? throw new ArgumentNullException(nameof(game)));
        public void AddExporter(IPluginExporter exporter) => Exporters.Add(exporter ?? throw new ArgumentNullException(nameof(exporter)));
        public void AddPreview(IPluginPreview preview) => Previews.Add(preview ?? throw new ArgumentNullException(nameof(preview)));
        public void AddPanel(PluginPanel panel) => Panels.Add(panel ?? throw new ArgumentNullException(nameof(panel)));
    }
}
