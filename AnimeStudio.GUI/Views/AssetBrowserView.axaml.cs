using System.Linq;
using Avalonia.Controls;
using AnimeStudio.GUI.ViewModels;

namespace AnimeStudio.GUI.Views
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
            DataContextChanged += (_, _) =>
            {
                if (DataContext is AssetBrowserViewModel vm)
                    vm.SelectionProvider = () => Grid.SelectedItems.OfType<AssetEntry>();
            };
        }
    }
}
