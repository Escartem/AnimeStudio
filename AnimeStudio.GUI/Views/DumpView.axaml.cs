using System.ComponentModel;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.ViewModels;

namespace AnimeStudio.GUI.Views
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
            Editor.Show(vm.Text, CodeLanguage.Dump);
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
                Editor.Show(ViewModel.Text, CodeLanguage.Dump);
        }
    }
}
