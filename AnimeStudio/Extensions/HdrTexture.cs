using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimeStudio
{
    // textures that can have values above 1, the other image formats cut them off
    public sealed class HdrTexture
    {
        // the exponent of a pixel is one byte
        private const float MaxValue = 1.6e38f;

        private readonly int width;
        private readonly int height;
        private readonly TextureFormat format;
        private readonly byte[] data;
        private readonly Vector3[] blocks;
        private int blockRow = -1;

        public static bool IsHdr(TextureFormat format) => PixelSize(format) != 0 || format == TextureFormat.BC6H;

        private static int PixelSize(TextureFormat format) => format switch
        {
            TextureFormat.RHalf => 2,
            TextureFormat.RGHalf or TextureFormat.RFloat or TextureFormat.RGB9e5Float => 4,
            TextureFormat.RGBAHalf or TextureFormat.RGFloat => 8,
            TextureFormat.RGBAFloat => 16,
            _ => 0,
        };

        public HdrTexture(Texture2D texture)
        {
            width = texture.m_Width;
            height = texture.m_Height;
            format = texture.m_TextureFormat;
            data = texture.image_data.GetData();
            var size = format == TextureFormat.BC6H ? (width + 3L) / 4 * ((height + 3L) / 4) * 16 : (long)width * height * PixelSize(format);
            if (width <= 0 || height <= 0 || size > data.Length)
                throw new InvalidDataException($"Invalid texture size {width}x{height}, there are {data.Length} bytes for it");
            if (format == TextureFormat.BC6H)
                blocks = new Vector3[(width + 3) / 4 * 16];
        }

        // https://github.com/Opioid/rgbe/blob/master/encode.go
        public void WriteRadiance(string path)
        {
            using var file = new BufferedStream(File.Create(path), 1 << 16);
            file.Write(Encoding.ASCII.GetBytes($"#?RADIANCE\nPRIMARIES=0 0 0 0 0 0 0 0\nFORMAT=32-bit_rle_rgbe\n\n-Y {height} +X {width}\n"));
            var colors = new Vector3[width];
            var row = new byte[width * 4];
            for (var y = height - 1; y >= 0; y--)
            {
                ReadRow(y, colors);
                for (var x = 0; x < width; x++)
                {
                    var color = new Vector3(Limit(colors[x].X), Limit(colors[x].Y), Limit(colors[x].Z));
                    var max = Math.Max(color.X, Math.Max(color.Y, color.Z));
                    var pixel = row.AsSpan(x * 4, 4);
                    if (max < 1e-32f)
                    {
                        pixel.Clear();
                        continue;
                    }
                    var mantissa = (float)Double.Frexp(max, out var exponent) * 256f / max;
                    pixel[0] = (byte)(color.X * mantissa);
                    pixel[1] = (byte)(color.Y * mantissa);
                    pixel[2] = (byte)(color.Z * mantissa);
                    pixel[3] = (byte)(exponent + 128);
                }
                file.Write(row);
            }
        }

        private static float Limit(float value) => value > 0f ? Math.Min(value, MaxValue) : 0f;

        public void ReadRow(int y, Span<Vector3> row)
        {
            if (format == TextureFormat.BC6H)
            {
                ReadBlocks(y / 4);
                for (var x = 0; x < width; x++)
                    row[x] = blocks[x / 4 * 16 + y % 4 * 4 + x % 4];
                return;
            }

            var size = width * PixelSize(format);
            var source = data.AsSpan(y * size, size);
            var halves = MemoryMarshal.Cast<byte, System.Half>(source);
            var floats = MemoryMarshal.Cast<byte, float>(source);
            for (var x = 0; x < width; x++)
            {
                row[x] = format switch
                {
                    TextureFormat.RHalf => new Vector3((float)halves[x], 0, 0),
                    TextureFormat.RGHalf => new Vector3((float)halves[x * 2], (float)halves[x * 2 + 1], 0),
                    TextureFormat.RGBAHalf => new Vector3((float)halves[x * 4], (float)halves[x * 4 + 1], (float)halves[x * 4 + 2]),
                    TextureFormat.RFloat => new Vector3(floats[x], 0, 0),
                    TextureFormat.RGFloat => new Vector3(floats[x * 2], floats[x * 2 + 1], 0),
                    TextureFormat.RGBAFloat => new Vector3(floats[x * 4], floats[x * 4 + 1], floats[x * 4 + 2]),
                    _ => SharedExponent(BitConverter.ToUInt32(source.Slice(x * 4, 4))),
                };
            }
        }

        private static Vector3 SharedExponent(uint value) =>
            new Vector3(value & 0x1ff, value >> 9 & 0x1ff, value >> 18 & 0x1ff) * MathF.ScaleB(1f, (int)(value >> 27) - 24);

        private void ReadBlocks(int row)
        {
            if (row == blockRow)
                return;
            blockRow = row;
            var count = blocks.Length / 16;
            for (var i = 0; i < count; i++)
                Bc6hDecoder.DecodeBlock(data.AsSpan((row * count + i) * 16, 16), blocks.AsSpan(i * 16, 16));
        }
    }
}
