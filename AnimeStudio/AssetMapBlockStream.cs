using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using MessagePack;

namespace AnimeStudio
{
    // MessagePack Lz4BlockArray: block sizes in an extension, then the blocks
    internal sealed class AssetMapBlockStream : Stream
    {
        private const sbyte SizesExtension = 98;
        // the writer makes 32 KB blocks, unless a string is longer
        private const int MaxBlock = 1 << 26;

        private readonly Stream stream;
        private readonly List<int> sizes;
        private readonly LZ4 lz4 = LZ4.Instance;
        private byte[] compressed = Array.Empty<byte>();
        private byte[] block = Array.Empty<byte>();
        private int next;
        private int position;
        private int length;

        private AssetMapBlockStream(Stream stream, List<int> sizes)
        {
            this.stream = stream;
            this.sizes = sizes;
        }

        public static AssetMapBlockStream TryOpen(Stream stream)
        {
            var head = new byte[16];
            var count = stream.ReadAtLeast(head, head.Length, false);
            if (count < 4)
                return null;
            var reader = new MessagePackReader(new ReadOnlySequence<byte>(head, 0, count));
            if (reader.NextMessagePackType != MessagePackType.Array)
                return null;
            var parts = ReadArrayLength(ref reader);
            var position = (int)reader.Consumed;
            var code = head[position++];
            var size = code switch { 0xC7 => 1, 0xC8 => 2, 0xC9 => 4, >= 0xD4 and <= 0xD8 => 0, _ => -1 };
            if (size < 0 || parts == 0)
                return null;
            var length = size == 0 ? 1L << (code - 0xD4) : 0;
            for (var i = 0; i < size; i++)
                length = length << 8 | head[position++];
            if ((sbyte)head[position++] != SizesExtension)
                return null;
            if (length > stream.Length || parts > stream.Length)
                throw new InvalidDataException("The asset map is damaged");

            stream.Position = position;
            var data = new byte[length];
            stream.ReadExactly(data);
            reader = new MessagePackReader(data);
            var sizes = new List<int>(parts - 1);
            for (var i = 1; i < parts; i++)
                sizes.Add(reader.ReadInt32());
            return new AssetMapBlockStream(stream, sizes);
        }

        // ReadArrayHeader wants every item in memory
        internal static int ReadArrayLength(ref MessagePackReader reader)
        {
            var code = reader.NextCode;
            var size = code switch { >= 0x90 and <= 0x9F => 1, 0xDC => 3, 0xDD => 5, _ => throw new InvalidDataException("Not an asset map") };
            var bytes = reader.ReadRaw(size).ToArray();
            if (size == 1)
                return code & 0xF;
            var length = 0L;
            for (var i = 1; i < size; i++)
                length = length << 8 | bytes[i];
            return length <= int.MaxValue ? (int)length : throw new InvalidDataException("The asset map is damaged");
        }

        private bool ReadBlock()
        {
            if (next == sizes.Count)
                return false;
            var size = ReadLength();
            length = sizes[next++];
            if (length is < 0 or > MaxBlock || size > MaxBlock)
                throw new InvalidDataException($"The asset map is damaged, block {next} has a size of {length}");
            if (compressed.Length < size)
                compressed = new byte[size];
            if (block.Length < length)
                block = new byte[length];
            stream.ReadExactly(compressed, 0, size);
            var written = lz4.Decompress(compressed.AsSpan(0, size), block.AsSpan(0, length));
            if (written != length)
                throw new InvalidDataException($"The asset map is damaged, block {next} has {written} bytes instead of {length}");
            position = 0;
            return true;
        }

        private int ReadLength()
        {
            var bytes = stream.ReadByte() switch { 0xC4 => 1, 0xC5 => 2, 0xC6 => 4, _ => throw new InvalidDataException("The asset map is damaged") };
            var value = 0L;
            for (var i = 0; i < bytes; i++)
                value = value << 8 | (uint)stream.ReadByte() & 0xFF;
            return (int)Math.Min(value, int.MaxValue);
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            while (position == length)
            {
                if (!ReadBlock())
                    return 0;
            }
            var count = Math.Min(buffer.Length, length - position);
            block.AsSpan(position, count).CopyTo(buffer);
            position += count;
            return count;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
