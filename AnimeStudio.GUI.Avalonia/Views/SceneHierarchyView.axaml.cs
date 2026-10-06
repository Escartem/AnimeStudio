using Avalonia.Controls;
using Avalonia.Input;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class SceneHierarchyView : UserControl
    {
        public SceneHierarchyView()
        {
            InitializeComponent();
            Search.KeyDown += async (_, e) =>
            {
                if (e.Key != Key.Enter || DataContext is not SceneHierarchyViewModel vm)
                    return;
                e.Handled = true;
                var modifiers = e.KeyModifiers;
                await vm.SearchAsync(modifiers.HasFlag(KeyModifiers.Shift), modifiers.HasFlag(KeyModifiers.Alt), modifiers.HasFlag(KeyModifiers.Control));
                if (vm.SelectedItem != null)
                    Tree.ScrollIntoView(vm.SelectedItem);
            };
        }
    }
}
