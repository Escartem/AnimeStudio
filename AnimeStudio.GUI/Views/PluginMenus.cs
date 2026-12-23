using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.ViewModels;
using Avalonia;
using Avalonia.Controls;

namespace AnimeStudio.GUI.Views
{
    // The entries of the plugins at the end of the menus, made again each time one opens.
    public static class PluginMenus
    {
        public static void Attach(Menu bar, IReadOnlyList<PluginHost> hosts)
        {
            foreach (var group in hosts.SelectMany(x => x.Menus, (host, menu) => (Host: host, Menu: menu)).GroupBy(x => x.Menu.Menu, StringComparer.OrdinalIgnoreCase))
            {
                var top = bar.Items.OfType<MenuItem>().FirstOrDefault(x => string.Equals((x.Header as string)?.Replace("_", ""), group.Key, StringComparison.OrdinalIgnoreCase));
                if (top == null)
                {
                    top = new MenuItem { Header = Escape(group.Key) };
                    bar.Items.Insert(bar.Items.Count - 1, top);
                }
                Attach(top, group.ToList());
            }
        }

        private static void Attach(MenuItem top, List<(PluginHost Host, PluginMenu Menu)> entries)
        {
            var added = new List<Control>();
            // a menu without items never opens, so it has one before
            if (top.ItemCount == 0)
                Add(new MenuItem { IsEnabled = false });

            void Add(Control item)
            {
                added.Add(item);
                top.Items.Add(item);
            }

            top.SubmenuOpened += (_, e) =>
            {
                if (e.Source != top)
                    return;
                foreach (var item in added)
                    top.Items.Remove(item);
                added.Clear();
                if (top.ItemCount > 0)
                    Add(new Separator());
                foreach (var (host, menu) in entries)
                {
                    try
                    {
                        if (menu.Create(host) is { } item)
                            Add(ToControl(item));
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"Error in the {menu.Menu} menu of a plugin", ex);
                        Add(new MenuItem { Header = "This entry can't be shown, see the Log", IsEnabled = false });
                    }
                }
            };
        }

        private static Control ToControl(PluginMenuItem item)
        {
            if (item == PluginMenuItem.Separator)
                return new Separator();
            var control = new MenuItem { Header = Escape(item.Title), IsEnabled = item.IsEnabled };
            if (item.IsRadio || item.IsChecked)
                control.ToggleType = item.IsRadio ? MenuItemToggleType.Radio : MenuItemToggleType.CheckBox;
            control.IsChecked = item.IsChecked;
            if (item.Icon != null && Application.Current.TryGetResource("Codicon" + item.Icon, null, out var icon))
                control.Icon = icon;
            foreach (var child in item.Items)
                control.Items.Add(ToControl(child));
            if (item.Click != null)
                control.Click += (_, e) =>
                {
                    if (e.Source == control)
                        RunAsync(item).Forget();
                };
            return control;
        }

        private static async Task RunAsync(PluginMenuItem item)
        {
            try
            {
                await item.Click();
            }
            catch (Exception e)
            {
                Logger.Error($"Error in the menu entry {item.Title}", e);
            }
        }

        private static string Escape(string text) => text?.Replace("_", "__");
    }
}
