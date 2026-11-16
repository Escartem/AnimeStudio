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
            Grid.SortRequested += column => _ = (DataContext as AssetBrowserViewModel)?.SortAsync(column);
            TypesButton.Flyout.Closed += (_, _) => _ = (DataContext as AssetBrowserViewModel)?.ApplyTypesAsync();
            DataContextChanged += (_, _) =>
            {
                if (DataContext is AssetBrowserViewModel vm)
                    vm.SelectionProvider = () => Grid.SelectedItems.OfType<AssetEntry>();
            };
        }
    }
}
