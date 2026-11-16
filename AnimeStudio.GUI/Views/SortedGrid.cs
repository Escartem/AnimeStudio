using System;
using System.Collections;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AnimeStudio.GUI.Views
{
    // sorted by its view model, the selection survives a new list
    public sealed class SortedGrid : DataGrid
    {
        public static readonly StyledProperty<string> SortColumnProperty = AvaloniaProperty.Register<SortedGrid, string>(nameof(SortColumn));
        public static readonly StyledProperty<bool> SortDescendingProperty = AvaloniaProperty.Register<SortedGrid, bool>(nameof(SortDescending));

        public string SortColumn { get => GetValue(SortColumnProperty); set => SetValue(SortColumnProperty, value); }
        public bool SortDescending { get => GetValue(SortDescendingProperty); set => SetValue(SortDescendingProperty, value); }

        private object selectedBefore;

        public event Action<string> SortRequested;

        // runs after the handler of the grid that clears the selection
        static SortedGrid() => ItemsSourceProperty.Changed.AddClassHandler<SortedGrid>((grid, e) => grid.RestoreSelection(e.NewValue as IList));

        protected override Type StyleKeyOverride => typeof(DataGrid);

        public SortedGrid()
        {
            Sorting += (_, e) =>
            {
                e.Handled = true;
                if (e.Column.Header is string column)
                    SortRequested?.Invoke(column);
            };
            Loaded += (_, _) => UpdateArrows();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            if (change.Property == ItemsSourceProperty)
                selectedBefore = SelectedItem;
            base.OnPropertyChanged(change);
            if (change.Property == SortColumnProperty || change.Property == SortDescendingProperty)
                UpdateArrows();
        }

        private void RestoreSelection(IList items)
        {
            var selected = selectedBefore;
            selectedBefore = null;
            if (selected == null || items?.Contains(selected) != true)
                return;
            SelectedItem = selected;
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(SelectedItem, selected))
                    ScrollIntoView(selected, null);
            }, DispatcherPriority.Background);
        }

        // not the :sortascending class of the header, it is cleared when the pointer moves
        private void UpdateArrows()
        {
            foreach (var header in this.GetVisualDescendants().OfType<DataGridColumnHeader>())
            {
                var sorted = SortColumn != null && Equals(header.Content, SortColumn);
                header.Classes.Set("ascending", sorted && !SortDescending);
                header.Classes.Set("descending", sorted && SortDescending);
            }
        }
    }
}
