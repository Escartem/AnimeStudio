using System;
using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace AnimeStudio.GUI.Avalonia.Services
{
    public static class FontRenderer
    {
        private const string Pangram = "The quick brown fox jumps over the lazy dog. 1234567890";
        private static readonly (string Text, float Size)[] lines =
        {
            ("abcdefghijklmnopqrstuvwxyz ABCDEFGHIJKLMNOPQRSTUVWYZ", 16),
            ("1234567890.:,;'\\\"(!?)+-*/=", 16),
            (Pangram, 12),
            (Pangram, 18),
            (Pangram, 24),
            (Pangram, 36),
            (Pangram, 48),
            (Pangram, 60),
            (Pangram, 72),
        };

        public static WriteableBitmap Render(byte[] fontData, bool dark)
        {
            using var stream = new MemoryStream(fontData);
            using var typeface = SKTypeface.FromStream(stream);
            if (typeface == null)
                return null;

            const float margin = 12;
            using var font = new SKFont(typeface);
            float width = 0, height = margin;
            foreach (var (text, size) in lines)
            {
                font.Size = size;
                width = Math.Max(width, font.MeasureText(text));
                height += font.Spacing + size * 0.4f;
            }
            var pixelWidth = (int)Math.Ceiling(width + margin * 2);
            var pixelHeight = (int)Math.Ceiling(height + margin);

            using var surface = new SKBitmap(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(surface))
            using (var paint = new SKPaint { IsAntialias = true, Color = dark ? SKColors.White : SKColors.Black })
            {
                canvas.Clear(SKColors.Transparent);
                var y = margin;
                foreach (var (text, size) in lines)
                {
                    font.Size = size;
                    y += font.Spacing;
                    canvas.DrawText(text, margin, y - font.Metrics.Descent, font, paint);
                    y += size * 0.4f;
                }
            }

            var bitmap = new WriteableBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var buffer = bitmap.Lock())
            {
                unsafe
                {
                    var source = new ReadOnlySpan<byte>((void*)surface.GetPixels(), surface.ByteCount);
                    for (var row = 0; row < pixelHeight; row++)
                        source.Slice(row * surface.RowBytes, pixelWidth * 4).CopyTo(new Span<byte>((byte*)buffer.Address + (long)row * buffer.RowBytes, pixelWidth * 4));
                }
            }
            return bitmap;
        }
    }
}
