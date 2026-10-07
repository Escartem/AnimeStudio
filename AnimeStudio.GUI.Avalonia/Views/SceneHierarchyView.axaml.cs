using System.ComponentModel;
using Avalonia.Input;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class SceneHierarchyView : BoundView<SceneHierarchyViewModel>
    {
        public SceneHierarchyView()
        {
            InitializeComponent();
            Search.KeyDown += async (_, e) =>
            {
                if (e.Key != Key.Enter || ViewModel is not { } vm)
                    return;
                e.Handled = true;
                var modifiers = e.KeyModifiers;
                await vm.SearchAsync(modifiers.HasFlag(KeyModifiers.Shift), modifiers.HasFlag(KeyModifiers.Alt), modifiers.HasFlag(KeyModifiers.Control));
            };
        }

        protected override void Attach(SceneHierarchyViewModel vm) => vm.PropertyChanged += OnViewModelChanged;
        protected override void Detach(SceneHierarchyViewModel vm) => vm.PropertyChanged -= OnViewModelChanged;

        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SceneHierarchyViewModel.SelectedItem) && ViewModel?.SelectedItem is { } item)
                Tree.ScrollIntoView(item);
        }
    }
}
