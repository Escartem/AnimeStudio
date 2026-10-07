using System.Linq;
using Avalonia.Controls;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class AssetBrowserView : UserControl
    {
        public AssetBrowserView()
        {
            InitializeComponent();
            Grid.Sorting += (_, e) =>
            {
                e.Handled = true;
                if (DataContext is AssetBrowserViewModel vm && e.Column.Tag is string column)
                    _ = vm.SortAsync(column);
            };
            Grid.SelectionChanged += (_, _) =>
            {
                if (DataContext is AssetBrowserViewModel vm)
                    vm.SelectedEntries = Grid.SelectedItems.OfType<AssetEntry>().ToList();
            };
        }
    }
}
