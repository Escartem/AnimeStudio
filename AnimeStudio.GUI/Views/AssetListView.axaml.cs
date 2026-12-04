using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AnimeStudio.App;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Services;
using AnimeStudio.GUI.ViewModels;

namespace AnimeStudio.GUI.Views
{
    public partial class AssetListView : BoundView<AssetListViewModel>
    {
        private string clickedText;

        public AssetListView()
        {
            InitializeComponent();
            Grid.SortRequested += OnSort;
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
                if (!string.IsNullOrEmpty(clickedText))
                    await this.CopyAsync(x => x.SetTextAsync(clickedText));
            };
        }

        protected override void Attach(AssetListViewModel vm)
        {
            vm.SearchRequested += FocusSearch;
            if (vm.TakeSearchRequest())
                FocusSearch();
        }

        protected override void Detach(AssetListViewModel vm) => vm.SearchRequested -= FocusSearch;

        private void FocusSearch()
        {
            ViewModel.TakeSearchRequest();
            Dispatcher.UIThread.Post(() =>
            {
                Search.Focus();
                Search.SelectAll();
            }, DispatcherPriority.Loaded);
        }

        private void OnSort(string header)
        {
            if (ViewModel != null && Enum.TryParse<AssetColumn>(header, out var column))
                ViewModel.SortAsync(column).Forget();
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
            GoToItem.IsEnabled = selected[0].SceneNode >= 0;
            OriginalItem.IsVisible = single;
            AnimatorItem.IsVisible = selected.Any(x => x.Type == ClassIDType.Animator) && selected.Any(x => x.Type == ClassIDType.AnimationClip);
            CopyItem.IsEnabled = !string.IsNullOrEmpty(clickedText);
        }
    }
}
