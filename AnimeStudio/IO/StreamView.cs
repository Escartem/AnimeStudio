using System;
using System.IO;

namespace AnimeStudio
{
    internal sealed class StreamView : Stream
    {
        private readonly Stream source;
        private readonly long length;
        private long position;

        private StreamView(Stream source, long length, long position)
        {
            this.source = source;
            this.length = length;
            this.position = position;
        }

        public static Stream Of(EndianBinaryReader reader, long position)
        {
            switch (reader.BaseStream)
            {
                case StreamView view:
                    return new StreamView(view.source, view.length, position);
                case PlacedBytesStream bytes:
                    return bytes;
                case var stream:
                    lock (stream)
                        return new StreamView(stream, reader.Length, position);
            }
        }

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
