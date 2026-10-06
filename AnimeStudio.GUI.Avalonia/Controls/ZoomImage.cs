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

        private static readonly IBrush checkerBrush = CreateCheckerBrush();
        private Vector offset;
        private bool fit = true;
        private Point? dragStart;
        private Vector dragOffset;

        static ZoomImage()
        {
            AffectsRender<ZoomImage>(SourceProperty, BackdropProperty, ZoomProperty);
            FocusableProperty.OverrideDefaultValue<ZoomImage>(true);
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
            context.FillRectangle(Backdrop switch
            {
                PreviewBackground.Black => Brushes.Black,
                PreviewBackground.White => Brushes.White,
                PreviewBackground.Gray => new SolidColorBrush(Color.FromRgb(128, 128, 128)),
                _ => checkerBrush,
            }, bounds);

            if (Source is not { } source)
                return;

            var size = source.Size * Zoom;
            var origin = new Point((bounds.Width - size.Width) / 2, (bounds.Height - size.Height) / 2) + offset;
            var dest = new Rect(origin, size);
            var mode = Zoom >= 2 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
            using (context.PushClip(bounds))
            {
                context.DrawImage(source, new Rect(source.Size), dest);
            }
        }

        private static IBrush CreateCheckerBrush()
        {
            var bitmap = new WriteableBitmap(new PixelSize(16, 16), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var buffer = bitmap.Lock())
            {
                unsafe
                {
                    var pixels = (uint*)buffer.Address;
                    for (var y = 0; y < 16; y++)
                    {
                        for (var x = 0; x < 16; x++)
                            pixels[y * buffer.RowBytes / 4 + x] = ((x < 8) ^ (y < 8)) ? 0xFFCCCCCC : 0xFFFFFFFF;
                    }
                }
            }
            return new ImageBrush(bitmap)
            {
                TileMode = TileMode.Tile,
                DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute),
                Stretch = Stretch.None,
            };
        }
    }
}
