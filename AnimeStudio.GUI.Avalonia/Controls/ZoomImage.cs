using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AnimeStudio.GUI.Avalonia.Controls
{
    using Color = global::Avalonia.Media.Color;

    public enum PreviewBackground
    {
        Checker,
        Black,
        White,
        Gray
    }

    // wheel zooms, drag pans, double click fits
    public sealed class ZoomImage : Control
    {
        public static readonly StyledProperty<Bitmap> SourceProperty = AvaloniaProperty.Register<ZoomImage, Bitmap>(nameof(Source));
        public static readonly StyledProperty<PreviewBackground> BackdropProperty = AvaloniaProperty.Register<ZoomImage, PreviewBackground>(nameof(Backdrop));
        public static readonly StyledProperty<double> ZoomProperty = AvaloniaProperty.Register<ZoomImage, double>(nameof(Zoom), 1);

        private Vector offset;
        private bool fit = true;
        private Point? dragStart;
        private Vector dragOffset;

        static ZoomImage()
        {
            AffectsRender<ZoomImage>(SourceProperty, BackdropProperty, ZoomProperty);
            FocusableProperty.OverrideDefaultValue<ZoomImage>(true);
        }

        public ZoomImage()
        {
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        }

        public Bitmap Source
        {
            get => GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        public PreviewBackground Backdrop
        {
            get => GetValue(BackdropProperty);
            set => SetValue(BackdropProperty, value);
        }

        public double Zoom
        {
            get => GetValue(ZoomProperty);
            set => SetValue(ZoomProperty, Math.Clamp(value, 0.01, 64));
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == SourceProperty && change.OldValue is Bitmap old && change.NewValue is Bitmap current
                && old.PixelSize != current.PixelSize)
            {
                FitToView();
            }
            else if (change.Property == SourceProperty && change.OldValue == null)
            {
                FitToView();
            }
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var size = base.ArrangeOverride(finalSize);
            if (fit)
                ApplyFit(size);
            return size;
        }

        // Shrinks large images to the view, small ones stay at 1:1 like the old preview.
        public void FitToView()
        {
            fit = true;
            ApplyFit(Bounds.Size);
        }

        private void ApplyFit(Size view)
        {
            offset = default;
            if (Source is not { } source || view.Width <= 0 || view.Height <= 0)
            {
                Zoom = 1;
                return;
            }
            var scale = Math.Min(view.Width / source.Size.Width, view.Height / source.Size.Height);
            Zoom = Math.Min(1, scale);
        }

        public void ActualSize()
        {
            fit = false;
            offset = default;
            Zoom = 1;
        }

        public void ZoomBy(double factor) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), factor);

        private void ZoomAt(Point anchor, double factor)
        {
            fit = false;
            var oldZoom = Zoom;
            Zoom = oldZoom * factor;
            var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
            var ratio = Zoom / oldZoom;
            var fromCenter = anchor - center - offset;
            offset -= fromCenter * (ratio - 1);
            InvalidateVisual();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            ZoomAt(e.GetPosition(this), e.Delta.Y > 0 ? 1.25 : 0.8);
            e.Handled = true;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            if (e.ClickCount == 2)
            {
                FitToView();
                return;
            }
            dragStart = e.GetPosition(this);
            dragOffset = offset;
            e.Pointer.Capture(this);
            Focus();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (dragStart is not { } start)
                return;
            fit = false;
            offset = dragOffset + (e.GetPosition(this) - start);
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            dragStart = null;
            e.Pointer.Capture(null);
        }

        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            context.FillRectangle(Resource("AppEditorBrush") as IBrush ?? Brushes.Transparent, bounds);
            if (Source is not { } source)
                return;

            var size = source.Size * Zoom;
            var origin = new Point(Math.Round((bounds.Width - size.Width) / 2 + offset.X), Math.Round((bounds.Height - size.Height) / 2 + offset.Y));
            var dest = new Rect(origin, size);
            using (context.PushClip(bounds))
            {
                switch (Backdrop)
                {
                    case PreviewBackground.Black:
                        context.FillRectangle(Brushes.Black, dest);
                        break;
                    case PreviewBackground.White:
                        context.FillRectangle(Brushes.White, dest);
                        break;
                    case PreviewBackground.Gray:
                        context.FillRectangle(new SolidColorBrush(Color.FromRgb(128, 128, 128)), dest);
                        break;
                    default:
                        DrawChecker(context, origin, dest.Intersect(bounds));
                        break;
                }
                var mode = Zoom >= 2 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
                using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
                    context.DrawImage(source, new Rect(source.Size), dest);
            }
        }

        private object Resource(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) ? value : null;

        private const double CheckerCell = 8;

        private StreamGeometry checkerGeometry;
        private (Point Origin, Rect Area) checkerKey;

        // the dark cells are one path over a light fill, so there are no gaps at any zoom
        private void DrawChecker(DrawingContext context, Point origin, Rect area)
        {
            if (area.Width <= 0 || area.Height <= 0)
                return;
            var light = Resource("AppCheckerLightColor") is Color l ? l : Color.FromRgb(255, 255, 255);
            var dark = Resource("AppCheckerDarkColor") is Color d ? d : Color.FromRgb(204, 204, 204);
            context.FillRectangle(new SolidColorBrush(light), area);

            if (checkerGeometry == null || checkerKey != (origin, area))
            {
                checkerGeometry = new StreamGeometry();
                using (var g = checkerGeometry.Open())
                {
                    var firstColumn = (int)Math.Floor((area.X - origin.X) / CheckerCell);
                    var firstRow = (int)Math.Floor((area.Y - origin.Y) / CheckerCell);
                    for (var row = firstRow; origin.Y + row * CheckerCell < area.Bottom; row++)
                    {
                        for (var column = firstColumn; origin.X + column * CheckerCell < area.Right; column++)
                        {
                            if (((row + column) & 1) == 0)
                                continue;
                            var cell = new Rect(origin.X + column * CheckerCell, origin.Y + row * CheckerCell, CheckerCell, CheckerCell).Intersect(area);
                            g.BeginFigure(cell.TopLeft, true);
                            g.LineTo(cell.TopRight);
                            g.LineTo(cell.BottomRight);
                            g.LineTo(cell.BottomLeft);
                            g.EndFigure(true);
                        }
                    }
                }
                checkerKey = (origin, area);
            }
            context.DrawGeometry(new SolidColorBrush(dark), null, checkerGeometry);
        }
    }
}
