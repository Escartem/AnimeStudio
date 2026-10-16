using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AnimeStudio.GUI.Avalonia.Controls
{
    // keeps the 16x16 grid of the icon, PathIcon stretches it
    public sealed class Codicon : Control
    {
        private const double GridSize = 16;

        public static readonly StyledProperty<Geometry> DataProperty =
            AvaloniaProperty.Register<Codicon, Geometry>(nameof(Data));

        public static readonly StyledProperty<IBrush> ForegroundProperty =
            TextElement.ForegroundProperty.AddOwner<Codicon>();

        static Codicon()
        {
            AffectsRender<Codicon>(DataProperty, ForegroundProperty);
            AffectsMeasure<Codicon>(DataProperty);
        }

        public Codicon()
        {
            Width = GridSize;
            Height = GridSize;
        }

        public Geometry Data
        {
            get => GetValue(DataProperty);
            set => SetValue(DataProperty, value);
        }

        public IBrush Foreground
        {
            get => GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        public override void Render(DrawingContext context)
        {
            if (Data is not { } data)
                return;
            var scale = System.Math.Min(Bounds.Width, Bounds.Height) / GridSize;
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
                context.DrawGeometry(Foreground, null, data);
        }
    }
}
