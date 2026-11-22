using System;
using System.IO;

namespace AnimeStudio
{
    internal readonly record struct ArchiveRange(ArchiveBlocks Blocks, long Start, long Length)
    {
        public ArchiveStream Open() => new ArchiveStream(Blocks, Start, Length);
    }

    public sealed class ArchiveStream : Stream
    {
        private readonly ArchiveBlocks blocks;
        private readonly long start;
        private readonly long length;
        private long position;
        // weak so idle streams don't keep blocks alive
        private readonly WeakReference<byte[]> currentRef = new(Array.Empty<byte>());
        private long currentStart;
        private int currentLength;

        internal ArchiveStream(ArchiveBlocks blocks, long start, long length)
        {
            this.blocks = blocks;
            this.start = start;
            this.length = Math.Max(0, Math.Min(length, blocks.Length - start));
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;

        public ArchiveStream Clone() => new ArchiveStream(blocks, start, length);

        internal ArchiveRange Range => new ArchiveRange(blocks, start, length);

        public override long Position
        {
            get => position;
            set => position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        private byte[] ChunkAt(long absolute)
        {
            if (absolute >= currentStart && absolute < currentStart + currentLength && currentRef.TryGetTarget(out var current) && current.Length == currentLength)
                return current;
            (current, currentStart) = blocks.GetChunkAt(absolute);
            currentLength = current.Length;
            currentRef.SetTarget(current);
            return current;
        }

        public override int Read(Span<byte> buffer)
        {
            var total = 0;
            while (buffer.Length > 0 && position < length)
            {
                var absolute = start + position;
                var current = ChunkAt(absolute);
                if (current.Length == 0)
                    break;
                var inChunk = (int)(absolute - currentStart);
                var count = (int)Math.Min(Math.Min(buffer.Length, current.Length - inChunk), length - position);
                current.AsSpan(inChunk, count).CopyTo(buffer);
                buffer = buffer[count..];
                position += count;
                total += count;
            }
            return total;
        }

        public override int ReadByte()
        {
            if (position >= length)
                return -1;
            var absolute = start + position;
            var current = ChunkAt(absolute);
            if (current.Length == 0)
                return -1;
            position++;
            return current[absolute - currentStart];
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => position + offset,
                SeekOrigin.End => length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            return position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
