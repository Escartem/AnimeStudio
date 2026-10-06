using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class DumpView : UserControl
    {
        private DumpViewModel viewModel;

        public DumpView()
        {
            InitializeComponent();
            DataContextChanged += (_, _) =>
            {
                if (viewModel != null)
                    viewModel.PropertyChanged -= OnViewModelChanged;
                viewModel = DataContext as DumpViewModel;
                if (viewModel != null)
                {
                    viewModel.PropertyChanged += OnViewModelChanged;
                    Editor.Text = viewModel.Text;
                }
            };
        }

        // the editor's document can't be bound
        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DumpViewModel.Text))
                Editor.Text = viewModel.Text;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (viewModel != null)
            {
                viewModel.IsShown = true;
                viewModel.Refresh();
            }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            if (viewModel != null)
                viewModel.IsShown = false;
        }
    }
}
