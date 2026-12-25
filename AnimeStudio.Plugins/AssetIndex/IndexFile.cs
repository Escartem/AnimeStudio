using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ZstdSharp;
using ZstdSharp.Unsafe;

namespace AssetIndex
{
    // The paths are sorted and only have what differs from the one before, except every 16th one, so that a path can be
    // read without all the others.
    public sealed class IndexFile
    {
        private static ReadOnlySpan<byte> Magic => "ASINDEX1"u8;
        private const int Step = 16;

        private readonly ulong[] keys;
        // number of the path of each key
        private readonly int[] numbers;
        private readonly int[] starts;
        private readonly byte[] text;

        public int Count => keys.Length;

        private IndexFile(uint[] high, uint[] low, int[] starts, byte[] text)
        {
            this.starts = starts;
            this.text = text;
            keys = new ulong[high.Length];
            numbers = new int[high.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = (ulong)high[i] << 32 | low[i];
                numbers[i] = i;
            }
            Array.Sort(keys, numbers);
        }

        public string Find(ulong key)
        {
            var index = Array.BinarySearch(keys, key);
            if (index < 0)
                return null;
            var number = numbers[index];
            var position = starts[number / Step];
            Span<byte> path = stackalloc byte[256];
            for (var i = number / Step * Step; i <= number; i++)
            {
                var same = ReadLength(ref position);
                var added = ReadLength(ref position);
                if (path.Length < same + added)
                {
                    var longer = new byte[(same + added) * 2];
                    path[..same].CopyTo(longer);
                    path = longer;
                }
                text.AsSpan(position, added).CopyTo(path[same..]);
                position += added;
                if (i == number)
                    return Encoding.UTF8.GetString(path[..(same + added)]);
            }
            return null;
        }

        // a byte, or 255 and four bytes
        private int ReadLength(ref int position)
        {
            int length = text[position++];
            if (length < 255)
                return length;
            length = BitConverter.ToInt32(text, position);
            position += 4;
            return length;
        }

        private static void WriteLength(BinaryWriter writer, int length)
        {
            writer.Write((byte)Math.Min(length, 255));
            if (length >= 255)
                writer.Write(length);
        }

        #region File
        public static string ReadSource(string path)
        {
            using var file = Open(path);
            using var reader = new BinaryReader(new DecompressionStream(file));
            return Checked(path, reader.ReadString);
        }

        public static IndexFile Load(string path) => Checked(path, () =>
        {
            using var file = Open(path);
            var data = new MemoryStream();
            using (var stream = new DecompressionStream(file))
                stream.CopyTo(data);
            data.Position = 0;
            using var reader = new BinaryReader(data);
            reader.ReadString();
            var count = reader.ReadInt32();
            return new IndexFile(ReadArray<uint>(reader, count), ReadArray<uint>(reader, count),
                ReadArray<int>(reader, (count + Step - 1) / Step), reader.ReadBytes(reader.ReadInt32()));
        });

        public static bool IsIndexFile(string path)
        {
            using var file = File.OpenRead(path);
            return HasMagic(file);
        }

        private static bool HasMagic(FileStream file)
        {
            Span<byte> magic = stackalloc byte[Magic.Length];
            return file.ReadAtLeast(magic, magic.Length, false) == magic.Length && magic.SequenceEqual(Magic);
        }

        private static FileStream Open(string path)
        {
            var file = File.OpenRead(path);
            if (HasMagic(file))
                return file;
            file.Dispose();
            throw new InvalidDataException($"{Path.GetFileName(path)} is damaged or was made by another version");
        }

        private static T Checked<T>(string path, Func<T> read)
        {
            try
            {
                return read();
            }
            catch (Exception e) when (e is ZstdException or EndOfStreamException or ArgumentException or FormatException or OverflowException)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} is damaged: {e.Message}", e);
            }
        }

        private static T[] ReadArray<T>(BinaryReader reader, int count) where T : unmanaged
        {
            var array = new T[count];
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(array.AsSpan()));
            return array;
        }

        public static void Write(string path, AssetPaths paths, string source)
        {
            var (sorted, keys) = paths.Sort();
            var starts = new List<int>();
            var text = new MemoryStream();
            var textWriter = new BinaryWriter(text);
            for (var i = 0; i < sorted.Length; i++)
            {
                var same = 0;
                if (i % Step == 0)
                    starts.Add((int)text.Position);
                else
                    same = sorted[i].AsSpan().CommonPrefixLength(sorted[i - 1]);
                WriteLength(textWriter, same);
                WriteLength(textWriter, sorted[i].Length - same);
                textWriter.Write(sorted[i], same, sorted[i].Length - same);
            }

            using var file = File.Create(path);
            file.Write(Magic);
            using var stream = new CompressionStream(file, 9);
            stream.SetParameter(ZSTD_cParameter.ZSTD_c_checksumFlag, 1);
            using var writer = new BinaryWriter(stream);
            writer.Write(source);
            writer.Write(sorted.Length);
            // the first halves are the bundles for Genshin Impact, together they are a lot smaller
            writer.Write(MemoryMarshal.AsBytes<uint>(Array.ConvertAll(keys, x => (uint)(x >> 32))));
            writer.Write(MemoryMarshal.AsBytes<uint>(Array.ConvertAll(keys, x => (uint)x)));
            writer.Write(MemoryMarshal.AsBytes<int>(starts.ToArray()));
            writer.Write((int)text.Length);
            writer.Write(text.GetBuffer(), 0, (int)text.Length);
        }
        #endregion
    }
}
