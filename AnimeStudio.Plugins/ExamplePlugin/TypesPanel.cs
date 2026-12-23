using System.Linq;
using AnimeStudio.App;
using Avalonia.Controls;

namespace ExamplePlugin
{
    public sealed class TypesPanel : UserControl
    {
        private readonly IPluginHost host;
        private readonly ListBox list = new();
        private readonly TextBlock selected = new() { Margin = new Avalonia.Thickness(8) };

        public TypesPanel(IPluginHost host)
        {
            this.host = host;
            var panel = new DockPanel();
            DockPanel.SetDock(selected, Dock.Top);
            panel.Children.Add(selected);
            panel.Children.Add(list);
            Content = panel;
        }

        // only while it is shown, or the old view would stay in memory after a move
        protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            host.CatalogChanged += ShowTypes;
            host.SelectionChanged += ShowSelected;
            ShowTypes();
            ShowSelected();
        }

        protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            host.CatalogChanged -= ShowTypes;
            host.SelectionChanged -= ShowSelected;
        }

        private void ShowTypes() => list.ItemsSource = host.Catalog.Rows
            .GroupBy(x => x.TypeString)
            .OrderByDescending(x => x.Count())
            .Select(x => $"{x.Key}: {x.Count()}")
            .ToList();

        private void ShowSelected() => selected.Text = host.Selected?.Name ?? "Nothing selected";
    }
}
