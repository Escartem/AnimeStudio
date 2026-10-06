using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AnimeStudio.App;
using AnimeStudio.GUI.Avalonia.ViewModels;
using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class AssetListView : UserControl
    {
        private string clickedText;

        public AssetListView()
        {
            InitializeComponent();
            Grid.Sorting += OnSorting;
            Grid.LoadingRow += (_, e) =>
            {
                if (e.Row.DataContext is AssetRow row)
                    ViewModel?.RequestHash(row);
            };
            Grid.SelectionChanged += (_, _) =>
            {
                if (ViewModel != null)
                    ViewModel.SelectedRows = Grid.SelectedItems.OfType<AssetRow>().ToList();
            };
            Grid.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            RowMenu.Opening += OnMenuOpening;
            CopyItem.Click += async (_, _) =>
            {
                if (!string.IsNullOrEmpty(clickedText) && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                    await clipboard.SetTextAsync(clickedText);
            };
        }

        private AssetListViewModel ViewModel => DataContext as AssetListViewModel;

        private void OnSorting(object sender, DataGridColumnEventArgs e)
        {
            e.Handled = true;
            if (ViewModel != null && Enum.TryParse<AssetColumn>(e.Column.Tag as string, out var column))
                _ = ViewModel.SortAsync(column);
        }

        private void OnPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
                return;
            var cell = (e.Source as global::Avalonia.Visual)?.FindAncestorOfType<DataGridCell>(includeSelf: true);
            clickedText = (cell?.Content as TextBlock)?.Text;
        }

        private void OnMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            var selected = ViewModel?.SelectedRows;
            if (selected == null || selected.Count == 0)
            {
                e.Cancel = true;
                return;
            }
            var single = selected.Count == 1 && !selected[0].IsVirtual;
            GoToItem.IsVisible = single;
            OriginalItem.IsVisible = single;
            AnimatorItem.IsVisible = selected.Any(x => x.Type == ClassIDType.Animator) && selected.Any(x => x.Type == ClassIDType.AnimationClip);
            CopyItem.IsEnabled = !string.IsNullOrEmpty(clickedText);
        }
    }
}
