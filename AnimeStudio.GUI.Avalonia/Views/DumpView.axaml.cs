using System.ComponentModel;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class DumpView : BoundView<DumpViewModel>
    {
        public DumpView()
        {
            InitializeComponent();
        }

        protected override void Attach(DumpViewModel vm)
        {
            vm.PropertyChanged += OnViewModelChanged;
            Editor.Text = vm.Text;
            vm.IsShown = true;
            vm.Refresh();
        }

        protected override void Detach(DumpViewModel vm)
        {
            vm.PropertyChanged -= OnViewModelChanged;
            vm.IsShown = false;
        }

        // the editor's document can't be bound
        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DumpViewModel.Text))
                Editor.Text = ViewModel.Text;
        }
    }
}
