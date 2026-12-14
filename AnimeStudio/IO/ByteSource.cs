using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AnimeStudio
{
    // thread safe, and still works once the stream it came from is closed
    public interface IByteSource : IDisposable
    {
        long Length { get; }

        int ReadAt(long offset, Span<byte> buffer);
    }

    public static class ByteSource
    {
        public static IByteSource FromStream(Stream stream, out long origin)
        {
            switch (stream)
            {
                case XORStream xor:
                    {
                        var inner = FromStream(xor.BaseStream, out var innerOrigin);
                        origin = innerOrigin + xor.Offset;
                        return new XorSource(inner, innerOrigin + xor.DataOffset, xor.XorPad);
                    }
                case OffsetStream offset:
                    {
                        var inner = FromStream(offset.BaseStream, out var innerOrigin);
                        origin = innerOrigin + offset.Offset;
                        return inner;
                    }
                case BoundedStream bounded:
                    {
                        var inner = FromStream(bounded.BaseStream, out var innerOrigin);
                        origin = innerOrigin + bounded.Start;
                        return inner;
                    }
                case FileStream file:
                    origin = 0;
                    return FileSource.Open(file.Name);
                case SourceStream shared:
                    origin = 0;
                    return shared.OpenSource();
                case MemoryStream memory when memory.TryGetBuffer(out var segment):
                    origin = 0;
                    return new ArraySource(segment);
                default:
                    {
                        origin = 0;
                        var position = stream.Position;
                        var copy = new MemoryStream();
                        stream.Position = 0;
                        stream.CopyTo(copy);
                        stream.Position = position;
                        return new ArraySource(new ArraySegment<byte>(copy.GetBuffer(), 0, (int)copy.Length));
                    }
            }
        }

        public static void ReadExactlyAt(this IByteSource source, long offset, Span<byte> buffer)
        {
            while (buffer.Length > 0)
            {
                var read = source.ReadAt(offset, buffer);
                if (read <= 0)
                {
                    throw new EndOfStreamException($"Unable to read 0x{buffer.Length:X} bytes at 0x{offset:X8}, the source ends at 0x{source.Length:X8}");
                }
                offset += read;
                buffer = buffer[read..];
            }
        }
    }

    // shared by path, a GI blk holds hundreds of containers
    public sealed class FileSource : IByteSource
    {
        private static readonly Dictionary<string, FileSource> open = new(StringComparer.OrdinalIgnoreCase);

        private readonly string path;
        private readonly SafeFileHandle handle;
        private int users;

        public long Length { get; }

        public static int OpenFiles
        {
            get
            {
                lock (open)
                    return open.Count;
            }
        }

        private FileSource(string path)
        {
            this.path = path;
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Length = RandomAccess.GetLength(handle);
        }

        public static FileSource Open(string path)
        {
            path = Path.GetFullPath(path);
            lock (open)
            {
                if (!open.TryGetValue(path, out var source))
                {
                    source = new FileSource(path);
                    open.Add(path, source);
                }
                source.users++;
                return source;
            }
        }

        public int ReadAt(long offset, Span<byte> buffer) => RandomAccess.Read(handle, buffer, offset);

        public void Dispose()
        {
            lock (open)
            {
                if (--users > 0)
                    return;
                open.Remove(path);
            }
            handle.Dispose();
        }
    }

    // unpacked to the cache folder, deleted when closed
    public sealed class TempSource : IByteSource
    {
        private readonly SafeFileHandle handle;

        public long Length { get; private set; }

        public TempSource()
        {
            Directory.CreateDirectory(MemoryPolicy.CacheDirectory);
            handle = File.OpenHandle(Path.Combine(MemoryPolicy.CacheDirectory, $"{Guid.NewGuid():N}.block"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
        }

        public void Append(ReadOnlySpan<byte> data)
        {
            RandomAccess.Write(handle, data, Length);
            Length += data.Length;
        }

        public int ReadAt(long offset, Span<byte> buffer) => RandomAccess.Read(handle, buffer, offset);

        public void Dispose() => handle.Dispose();
    }

    public sealed class SharedSource : IByteSource
    {
        private readonly IByteSource inner;
        private int users = 1;

        public SharedSource(IByteSource inner) => this.inner = inner;

        public long Length => inner.Length;

        public SharedSource Share()
        {
            Interlocked.Increment(ref users);
            return this;
        }

        public int ReadAt(long offset, Span<byte> buffer) => inner.ReadAt(offset, buffer);

        public void Dispose()
        {
            if (Interlocked.Decrement(ref users) == 0)
                inner.Dispose();
        }
    }

    public sealed class SliceSource : IByteSource
    {
        private readonly IByteSource inner;
        private readonly long start;

        public long Length { get; }

        public SliceSource(IByteSource inner, long start, long length)
        {
            this.inner = inner;
            this.start = start;
            Length = Math.Clamp(length, 0, Math.Max(0, inner.Length - start));
        }

        public int ReadAt(long offset, Span<byte> buffer)
        {
            if (offset >= Length)
                return 0;
            return inner.ReadAt(start + offset, buffer[..(int)Math.Min(buffer.Length, Length - offset)]);
        }

        public void Dispose() => inner.Dispose();
    }

    public sealed class ArraySource : IByteSource
    {
        private readonly ArraySegment<byte> data;

        public ArraySource(ArraySegment<byte> data) => this.data = data;

        public long Length => data.Count;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            if (offset >= data.Count)
                return 0;
            var count = (int)Math.Min(buffer.Length, data.Count - offset);
            data.AsSpan((int)offset, count).CopyTo(buffer);
            return count;
        }

        public void Dispose() { }
    }

    public sealed class XorSource : IByteSource
    {
        private readonly IByteSource inner;
        private readonly long dataOffset;
        private readonly byte[] pad;

        public XorSource(IByteSource inner, long dataOffset, byte[] pad)
        {
            this.inner = inner;
            this.dataOffset = dataOffset;
            this.pad = pad;
        }

        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            var read = inner.ReadAt(offset, buffer);
            for (int i = 0; i < read; i++)
            {
                var index = offset + i - dataOffset;
                if (index >= 0)
                    buffer[i] ^= pad[index % pad.Length];
            }
            return read;
        }

        public void Dispose() => inner.Dispose();
    }
}
