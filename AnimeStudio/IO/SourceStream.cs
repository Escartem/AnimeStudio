using System;
using System.IO;

namespace AnimeStudio
{
    public sealed class SourceStream : Stream
    {
        private readonly Func<IByteSource> open;
        private readonly IByteSource source;
        private readonly byte[] buffer = new byte[64 * 1024];
        private long bufferStart;
        private int bufferLength;
        private bool disposed;

        public SourceStream(Func<IByteSource> open)
        {
            this.open = open;
            source = open();
        }

        public IByteSource OpenSource() => open();

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => source.Length;
        public override long Position { get; set; }

        public override int Read(byte[] destination, int offset, int count) => Read(destination.AsSpan(offset, count));

        public override int Read(Span<byte> destination)
        {
            var total = 0;
            while (total < destination.Length)
            {
                var left = destination[total..];
                int read;
                if (Position >= bufferStart && Position < bufferStart + bufferLength)
                {
                    var start = (int)(Position - bufferStart);
                    read = Math.Min(left.Length, bufferLength - start);
                    buffer.AsSpan(start, read).CopyTo(left);
                }
                else if (left.Length >= buffer.Length)
                {
                    read = source.ReadAt(Position, left);
                }
                else
                {
                    bufferStart = Position;
                    bufferLength = source.ReadAt(Position, buffer);
                    if (bufferLength == 0)
                        break;
                    continue;
                }
                if (read == 0)
                    break;
                Position += read;
                total += read;
            }
            return total;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            _ => Length + offset,
        };

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
                source.Dispose();
            disposed = true;
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] source, int offset, int count) => throw new NotSupportedException();
    }
}
