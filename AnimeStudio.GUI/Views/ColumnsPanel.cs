using System;
using Avalonia;
using Avalonia.Controls;

namespace AnimeStudio.GUI.Views
{
    public sealed class ColumnsPanel : Panel
    {
        public static readonly StyledProperty<double> MinColumnWidthProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(MinColumnWidth), 300);
        public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<ColumnsPanel, double>(nameof(Spacing));

        static ColumnsPanel() => AffectsMeasure<ColumnsPanel>(MinColumnWidthProperty, SpacingProperty);

        public double MinColumnWidth { get => GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
        public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

        private int ColumnsFor(double width) =>
            double.IsInfinity(width) ? Children.Count : Math.Clamp((int)((width + Spacing) / (MinColumnWidth + Spacing)), 1, Math.Max(Children.Count, 1));

        protected override Size MeasureOverride(Size availableSize)
        {
            var columns = ColumnsFor(availableSize.Width);
            var width = double.IsInfinity(availableSize.Width) ? MinColumnWidth : (availableSize.Width - (columns - 1) * Spacing) / columns;
            foreach (var child in Children)
                child.Measure(new Size(width, double.PositiveInfinity));
            return new Size(columns * width + (columns - 1) * Spacing, Place(columns, null));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var columns = ColumnsFor(finalSize.Width);
            var width = (finalSize.Width - (columns - 1) * Spacing) / columns;
            Place(columns, (child, column, y) => child.Arrange(new Rect(column * (width + Spacing), y, width, child.DesiredSize.Height)));
            return finalSize;
        }

        private double Place(int columns, Action<Control, int, double> arrange)
        {
            var heights = new double[columns];
            foreach (var child in Children)
            {
                var column = Array.IndexOf(heights, Min(heights));
                arrange?.Invoke(child, column, heights[column]);
                heights[column] += child.DesiredSize.Height + Spacing;
            }
            var height = 0.0;
            foreach (var value in heights)
                height = Math.Max(height, value - Spacing);
            return Math.Max(height, 0);
        }

        private static double Min(double[] values)
        {
            var min = values[0];
            foreach (var value in values)
                min = Math.Min(min, value);
            return min;
        }
    }
}
