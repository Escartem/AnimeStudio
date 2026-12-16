using System;
using System.Buffers.Binary;
using System.Linq;

namespace AnimeStudio
{
    // BC6H (unsigned) with its real values, the native decoder cuts them at 1
    internal static class Bc6hDecoder
    {
        private sealed record Mode(int Bits, int[] DeltaBits, byte[] Layout, bool TwoRegions);

        private const int Partition = 12;

        // where every bit of the header goes: channel (r, g, b), endpoint (w, x, y, z) and bits, p is the partition
        private static readonly Mode[] modes = CreateModes(
            (0x00, 10, "555", "gy4 by4 bz4 rw0-9 gw0-9 bw0-9 rx0-4 gz4 gy0-3 gx0-4 bz0 gz0-3 bx0-4 bz1 by0-3 ry0-4 bz2 rz0-4 bz3 p0-4"),
            (0x01, 7, "666", "gy5 gz4 gz5 rw0-6 bz0 bz1 by4 gw0-6 by5 bz2 gy4 bw0-6 bz3 bz5 bz4 rx0-5 gy0-3 gx0-5 gz0-3 bx0-5 by0-3 ry0-5 rz0-5 p0-4"),
            (0x02, 11, "544", "rw0-9 gw0-9 bw0-9 rx0-4 rw10 gy0-3 gx0-3 gw10 bz0 gz0-3 bx0-3 bw10 bz1 by0-3 ry0-4 bz2 rz0-4 bz3 p0-4"),
            (0x06, 11, "454", "rw0-9 gw0-9 bw0-9 rx0-3 rw10 gz4 gy0-3 gx0-4 gw10 gz0-3 bx0-3 bw10 bz1 by0-3 ry0-3 bz0 bz2 rz0-3 gy4 bz3 p0-4"),
            (0x0a, 11, "445", "rw0-9 gw0-9 bw0-9 rx0-3 rw10 by4 gy0-3 gx0-3 gw10 bz0 gz0-3 bx0-4 bw10 by0-3 ry0-3 bz1 bz2 rz0-3 bz4 bz3 p0-4"),
            (0x0e, 9, "555", "rw0-8 by4 gw0-8 gy4 bw0-8 bz4 rx0-4 gz4 gy0-3 gx0-4 bz0 gz0-3 bx0-4 bz1 by0-3 ry0-4 bz2 rz0-4 bz3 p0-4"),
            (0x12, 8, "655", "rw0-7 gz4 by4 gw0-7 bz2 gy4 bw0-7 bz3 bz4 rx0-5 gy0-3 gx0-4 bz0 gz0-3 bx0-4 bz1 by0-3 ry0-5 rz0-5 p0-4"),
            (0x16, 8, "565", "rw0-7 bz0 by4 gw0-7 gy5 gy4 bw0-7 gz5 bz4 rx0-4 gz4 gy0-3 gx0-5 gz0-3 bx0-4 bz1 by0-3 ry0-4 bz2 rz0-4 bz3 p0-4"),
            (0x1a, 8, "556", "rw0-7 bz1 by4 gw0-7 by5 gy4 bw0-7 bz5 bz4 rx0-4 gz4 gy0-3 gx0-4 bz0 gz0-3 bx0-5 by0-3 ry0-4 bz2 rz0-4 bz3 p0-4"),
            (0x1e, 6, null, "rw0-5 gz4 bz0 bz1 by4 gw0-5 gy5 by5 bz2 gy4 bw0-5 gz5 bz3 bz5 bz4 rx0-5 gy0-3 gx0-5 gz0-3 bx0-5 by0-3 ry0-5 rz0-5 p0-4"),
            (0x03, 10, null, "rw0-9 gw0-9 bw0-9 rx0-9 gx0-9 bx0-9"),
            (0x07, 11, "999", "rw0-9 gw0-9 bw0-9 rx0-8 rw10 gx0-8 gw10 bx0-8 bw10"),
            (0x0b, 12, "888", "rw0-9 gw0-9 bw0-9 rx0-7 rw11-10 gx0-7 gw11-10 bx0-7 bw11-10"),
            (0x0f, 16, "444", "rw0-9 gw0-9 bw0-9 rx0-3 rw15-10 gx0-3 gw15-10 bx0-3 bw15-10"));

        // one bit per pixel, set in the second region
        private static readonly ushort[] partitions =
        {
            0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
            0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
        };

        // pixel of the second region whose index has one bit less
        private static readonly byte[] anchors = { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2 };

        private static readonly byte[] weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
        private static readonly byte[] weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

        private static Mode[] CreateModes(params (int Id, int Bits, string DeltaBits, string Layout)[] source)
        {
            var result = new Mode[32];
            foreach (var (id, bits, deltaBits, layout) in source)
                result[id] = new Mode(bits, deltaBits?.Select(x => x - '0').ToArray(), layout.Split(' ').SelectMany(ParseBits).ToArray(), layout.Contains('p'));
            return result;
        }

        private static byte[] ParseBits(string text)
        {
            var name = text.TrimEnd("0123456789-".ToCharArray());
            var target = name == "p" ? Partition : "rgb".IndexOf(name[0]) * 4 + "wxyz".IndexOf(name[1]);
            var range = text[name.Length..].Split('-').Select(int.Parse).ToArray();
            var step = range[0] <= range[^1] ? 1 : -1;
            return Enumerable.Range(0, Math.Abs(range[^1] - range[0]) + 1).Select(x => (byte)(target << 4 | (range[0] + x * step))).ToArray();
        }

        public static void DecodeBlock(ReadOnlySpan<byte> block, Span<Vector3> pixels)
        {
            var bits = BinaryPrimitives.ReadUInt128LittleEndian(block);
            var id = (int)(uint)(bits & 3);
            var modeBits = 2;
            if (id > 1)
            {
                id = (int)(uint)(bits & 31);
                modeBits = 5;
            }
            bits >>= modeBits;
            if (modes[id] is not { } mode)
            {
                pixels[..16].Clear();
                return;
            }

            Span<int> ends = stackalloc int[13];
            ends.Clear();
            var header = bits;
            foreach (var target in mode.Layout)
            {
                ends[target >> 4] |= (int)(uint)(header & 1) << (target & 15);
                header >>= 1;
            }
            bits = header;

            for (var channel = 0; channel < 3; channel++)
            {
                var end = ends.Slice(channel * 4, 4);
                for (var i = 1; i < 4 && mode.DeltaBits != null; i++)
                {
                    var unused = 32 - mode.DeltaBits[channel];
                    end[i] = (end[0] + (end[i] << unused >> unused)) & ((1 << mode.Bits) - 1);
                }
                for (var i = 0; i < 4; i++)
                    end[i] = Unquantize(end[i], mode.Bits);
            }

            var second = mode.TwoRegions ? partitions[ends[Partition]] : 0;
            var anchor = mode.TwoRegions ? anchors[ends[Partition]] : 0;
            var indexBits = mode.TwoRegions ? 3 : 4;
            var weights = mode.TwoRegions ? weights3 : weights4;
            for (var i = 0; i < 16; i++)
            {
                var count = i == 0 || i == anchor ? indexBits - 1 : indexBits;
                var weight = weights[(int)(uint)(bits & ((1u << count) - 1))];
                bits >>= count;
                var first = (second >> i & 1) * 2;
                pixels[i] = new Vector3(Mix(ends, first, weight), Mix(ends, first + 4, weight), Mix(ends, first + 8, weight));
            }
        }

        private static int Unquantize(int value, int bits)
        {
            if (bits >= 15 || value == 0)
                return value;
            return value == (1 << bits) - 1 ? 0xFFFF : ((value << 16) + 0x8000) >> bits;
        }

        private static float Mix(ReadOnlySpan<int> ends, int first, int weight)
        {
            var value = (ends[first] * (64 - weight) + ends[first + 1] * weight + 32) >> 6;
            return (float)BitConverter.UInt16BitsToHalf((ushort)(value * 31 >> 6));
        }
    }
}
