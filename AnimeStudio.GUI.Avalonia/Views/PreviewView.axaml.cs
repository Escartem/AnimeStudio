using System.ComponentModel;
using System.IO;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class PreviewView : UserControl
    {
        private PreviewViewModel viewModel;

        public PreviewView()
        {
            InitializeComponent();
            DataContextChanged += (_, _) => Attach(DataContext as PreviewViewModel);
            SeekBar.AddHandler(PointerPressedEvent, (_, _) => SetSeeking(true), RoutingStrategies.Tunnel);
            SeekBar.AddHandler(PointerReleasedEvent, (_, _) => SetSeeking(false), RoutingStrategies.Tunnel);
            MeshView.GlVersionReported += version => viewModel?.OnGlVersion(version);
        }

        private void Attach(PreviewViewModel vm)
        {
            if (viewModel != null)
            {
                viewModel.PropertyChanged -= OnViewModelChanged;
                viewModel.MeshCommand -= MeshView.Run;
            }
            viewModel = vm;
            if (vm == null)
                return;
            vm.PropertyChanged += OnViewModelChanged;
            vm.MeshCommand += MeshView.Run;
            TextView.Text = vm.Text;
        }

        private void SetSeeking(bool value)
        {
            if (viewModel != null)
                viewModel.Audio.IsSeeking = value;
        }

        // the editor's document can't be bound
        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PreviewViewModel.Text))
            {
                TextView.Text = viewModel.Text;
                TextView.ScrollToHome();
            }
        }

        private void OnFit(object sender, RoutedEventArgs e) => TextureView.FitToView();
        private void OnActualSize(object sender, RoutedEventArgs e) => TextureView.ActualSize();
        private void OnZoomIn(object sender, RoutedEventArgs e) => TextureView.ZoomBy(1.25);
        private void OnZoomOut(object sender, RoutedEventArgs e) => TextureView.ZoomBy(0.8);

        private async void OnCopyImage(object sender, RoutedEventArgs e)
        {
            if (viewModel?.Image is { } image && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetBitmapAsync(image);
        }
    }
}
