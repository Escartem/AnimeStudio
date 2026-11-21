using System;
using System.IO;

namespace AnimeStudio
{
    internal sealed class StreamView : Stream
    {
        private readonly Stream source;
        private readonly long length;
        private long position;

        private StreamView(Stream source, long position)
        {
            this.source = source;
            lock (source)
                length = source.Length;
            this.position = position;
        }

        public static Stream Of(Stream stream, long position) => stream switch
        {
            StreamView view => new StreamView(view.source, position),
            PlacedBytesStream => stream,
            _ => new StreamView(stream, position),
        };

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;

        public override long Position
        {
            get => position;
            set => position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        // BinaryReader callers expect a full read
        public override int Read(Span<byte> buffer)
        {
            var total = 0;
            lock (source)
            {
                source.Position = position;
                while (total < buffer.Length)
                {
                    var read = source.Read(buffer[total..]);
                    if (read <= 0)
                        break;
                    total += read;
                }
            }
            position += total;
            return total;
        }

        public override int ReadByte()
        {
            Span<byte> one = stackalloc byte[1];
            return Read(one) == 1 ? one[0] : -1;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => position + offset,
                _ => length + offset,
            };
            return position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing) { }
    }
}
