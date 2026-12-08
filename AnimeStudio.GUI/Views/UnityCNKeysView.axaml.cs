using Avalonia.Controls;

namespace AnimeStudio.GUI.Views
{
    public partial class UnityCNKeysView : UserControl
    {
        public UnityCNKeysView()
        {
            InitializeComponent();
            KeyGrid.SelectionChanged += (_, _) =>
            {
                if (KeyGrid.SelectedItem is { } item)
                    KeyGrid.ScrollIntoView(item, null);
            };
        }
    }
}
