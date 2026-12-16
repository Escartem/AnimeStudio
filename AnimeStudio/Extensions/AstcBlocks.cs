using System;
using System.Buffers.Binary;

namespace AnimeStudio
{
    // The native decoder reads outside of its tables with blocks that the ASTC specification doesn't allow, which closes the program
    internal static class AstcBlocks
    {
        // one color for the whole block, magenta is the error color of the specification
        private static readonly byte[] error = { 0xFC, 0xFD, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF };

        // weights have 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24 or 32 values
        private static readonly (int Bits, int Trits, int Quints)[] weightRanges =
        {
            (1, 0, 0), (0, 1, 0), (2, 0, 0), (0, 0, 1), (1, 1, 0), (3, 0, 0), (1, 0, 1), (2, 1, 0), (4, 0, 0), (2, 0, 1), (3, 1, 0), (5, 0, 0),
        };

        public static void ReplaceInvalid(Span<byte> data, int blockWidth, int blockHeight)
        {
            for (var i = 0; i + 16 <= data.Length; i += 16)
            {
                var block = data.Slice(i, 16);
                if (!IsValid(BinaryPrimitives.ReadUInt128LittleEndian(block), blockWidth, blockHeight))
                    error.CopyTo(block);
            }
        }

        private static bool IsValid(UInt128 block, int blockWidth, int blockHeight)
        {
            int Read(int position, int count) => (int)(uint)(block >> position) & ((1 << count) - 1);

            var mode = Read(0, 11);
            if ((mode & 0x1ff) == 0x1fc)
            {
                // one color, with the area it covers or only ones
                var area = (ulong)(block >> 12) & 0xFFFFFFFFFFFFF;
                return Read(10, 2) == 3 && (area == 0xFFFFFFFFFFFFF || Read(12, 13) < Read(25, 13) && Read(38, 13) < Read(51, 13));
            }
            if (!TryReadMode(mode, out var columns, out var rows, out var range, out var twoPlanes) || columns > blockWidth || rows > blockHeight)
                return false;
            var weightCount = columns * rows * (twoPlanes ? 2 : 1);
            var (bits, trits, quints) = weightRanges[range];
            var weightBits = weightCount * bits + (weightCount * 8 * trits + 4) / 5 + (weightCount * 7 * quints + 2) / 3;
            if (weightCount > 64 || weightBits is < 24 or > 96)
                return false;

            var partitions = Read(11, 2) + 1;
            if (partitions == 4 && twoPlanes)
                return false;
            var colorBits = (partitions == 1 ? 111 : 99) - weightBits - (twoPlanes ? 2 : 0);
            int colorValues;
            if (partitions == 1)
            {
                colorValues = (Read(13, 4) >> 2) * 2 + 2;
            }
            else
            {
                var type = Read(23, 6);
                var baseClass = type & 3;
                colorValues = partitions * ((type >> 4) * 2 + 2);
                if (baseClass != 0)
                {
                    colorBits -= partitions * 3 - 4;
                    colorValues = partitions * baseClass * 2;
                    for (var i = 0; i < partitions; i++)
                        colorValues += (type >> (2 + i) & 1) * 2;
                }
            }
            return colorValues <= 18 && (colorValues * 13 + 4) / 5 <= colorBits;
        }

        private static bool TryReadMode(int mode, out int columns, out int rows, out int range, out bool twoPlanes)
        {
            columns = rows = 0;
            range = mode >> 4 & 1;
            twoPlanes = (mode & 0x400) != 0;
            var high = (mode & 0x200) != 0;
            var a = mode >> 5 & 3;
            if ((mode & 3) != 0)
            {
                range |= (mode & 3) << 1;
                var b = mode >> 7 & 3;
                (columns, rows) = (mode >> 2 & 3) switch
                {
                    0 => (b + 4, a + 2),
                    1 => (b + 8, a + 2),
                    2 => (a + 2, b + 8),
                    _ => b >= 2 ? (b, a + 2) : (a + 2, b + 6),
                };
            }
            else
            {
                if ((mode >> 2 & 3) == 0)
                    return false;
                range |= (mode >> 2 & 3) << 1;
                switch (mode >> 7 & 3)
                {
                    case 0:
                        (columns, rows) = (12, a + 2);
                        break;
                    case 1:
                        (columns, rows) = (a + 2, 12);
                        break;
                    case 2:
                        (columns, rows) = (a + 6, (mode >> 9 & 3) + 6);
                        twoPlanes = high = false;
                        break;
                    default:
                        if (a > 1)
                            return false;
                        (columns, rows) = a == 0 ? (6, 10) : (10, 6);
                        break;
                }
            }
            range += high ? 4 : -2;
            return true;
        }
    }
}
