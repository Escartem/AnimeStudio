using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AnimeStudio.App
{
    // Menu: a menu of the window ("File", "Maps"...), a new one is added when there is none with this name.
    // Create is called each time the menu opens.
    public sealed record PluginMenu(string Menu, Func<IPluginHost, PluginMenuItem> Create);

    public sealed class PluginMenuItem
    {
        public static readonly PluginMenuItem Separator = new(null);

        public string Title { get; }
        public Func<Task> Click { get; }
        public bool IsEnabled { get; init; } = true;
        public bool IsChecked { get; init; }
        public bool IsRadio { get; init; }
        // a name of AnimeStudio.GUI/Styles/Icons.axaml without Codicon, like FolderOpened
        public string Icon { get; init; }
        public IReadOnlyList<PluginMenuItem> Items { get; init; } = Array.Empty<PluginMenuItem>();

        public PluginMenuItem(string title, Action click = null)
        {
            Title = title;
            if (click != null)
                Click = () => { click(); return Task.CompletedTask; };
        }

        public PluginMenuItem(string title, Func<Task> click)
        {
            Title = title;
            Click = click;
        }
    }
}
