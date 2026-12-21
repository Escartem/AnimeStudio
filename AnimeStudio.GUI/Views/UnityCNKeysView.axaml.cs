using System;
using Avalonia;
using Avalonia.Controls;
using AnimeStudio.GUI.ViewModels;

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
            KeyGrid.PreparingCellForEdit += OnEditing;
        }

        // the grid only gives the text when the cell is closed, Apply has to know while it is typed
        private void OnEditing(object sender, DataGridPreparingCellForEditEventArgs e)
        {
            if (e.EditingElement is not TextBox box || e.Row.DataContext is not UnityCNKeyItem item)
                return;
            var (before, set) = e.Column.DisplayIndex switch
            {
                0 => (item.Id, new Action<string>(x => item.Id = x)),
                1 => (item.Name, x => item.Name = x),
                _ => (item.Key, x => item.Key = x),
            };
            box.PropertyChanged += OnText;
            KeyGrid.CellEditEnding += OnEnding;

            void OnText(object _, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property == TextBox.TextProperty)
                    set(box.Text);
            }

            void OnEnding(object _, DataGridCellEditEndingEventArgs ending)
            {
                box.PropertyChanged -= OnText;
                KeyGrid.CellEditEnding -= OnEnding;
                if (ending.EditAction == DataGridEditAction.Cancel)
                    set(before);
            }
        }
    }
}
