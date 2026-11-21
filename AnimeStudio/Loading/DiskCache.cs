using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace AnimeStudio
{
    public sealed class DiskCache : IDisposable
    {
        private readonly SafeFileHandle handle;
        private readonly object gate = new();
        private long length;
        private readonly ConcurrentDictionary<Type, int> classIndex = new();
        private readonly List<Type> classes = new();

        public DiskCache(string directory)
        {
            Directory.CreateDirectory(directory);
            handle = File.OpenHandle(Path.Combine(directory, $"session-{Guid.NewGuid():N}.bin"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
        }

        public long Length => length;

        public readonly record struct Entry(long Offset, int Length);

        public Entry Append(ReadOnlySpan<byte> data)
        {
            long offset;
            lock (gate)
            {
                offset = length;
                length += data.Length;
            }
            RandomAccess.Write(handle, data, offset);
            return new Entry(offset, data.Length);
        }

        public Entry Append(Action<BinaryWriter> write)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
                write(writer);
            return Append(stream.GetBuffer().AsSpan(0, (int)stream.Length));
        }

        public byte[] Read(Entry entry)
        {
            var data = GC.AllocateUninitializedArray<byte>(entry.Length);
            var read = 0;
            while (read < data.Length)
            {
                var n = RandomAccess.Read(handle, data.AsSpan(read), entry.Offset + read);
                if (n <= 0)
                    throw new EndOfStreamException("The cache file is shorter than expected");
                read += n;
            }
            return data;
        }

        public BinaryReader OpenReader(Entry entry) => new BinaryReader(new MemoryStream(Read(entry), writable: false));

        public int ClassIndex(Type type) => classIndex.GetOrAdd(type, t =>
        {
            lock (classes)
            {
                classes.Add(t);
                return classes.Count - 1;
            }
        });

        public Type ClassAt(int index)
        {
            lock (classes)
                return classes[index];
        }

        public void Dispose() => handle.Dispose();
    }

    internal sealed class PlacedBytesStream : Stream
    {
        private readonly byte[] data;
        private readonly long start;
        private long position;

        public PlacedBytesStream(byte[] data, long start)
        {
            this.data = data;
            this.start = start;
            position = start;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => start + data.Length;

        public override long Position
        {
            get => position;
            set => position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var index = position - start;
            if (index < 0 || index >= data.Length)
                return 0;
            var count = (int)Math.Min(buffer.Length, data.Length - index);
            data.AsSpan((int)index, count).CopyTo(buffer);
            position += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => position + offset,
                _ => Length + offset,
            };
            return position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
