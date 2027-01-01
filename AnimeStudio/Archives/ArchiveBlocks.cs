using System;
using System.Buffers;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AnimeStudio
{
    internal sealed class ArchiveBlocks : IDisposable
    {
        private const int SpillChunkSize = 1024 * 1024;
        private const int MaxPooledRaw = 1024 * 1024;

        private readonly ArchiveFile owner;
        private readonly IByteSource source;
        private readonly long[] rawOffsets;
        private readonly int[] rawSizes;
        private readonly long[] starts;
        private readonly int[] sizes;
        private SafeFileHandle[] spilled;
        private bool disposed;
        internal int CachedEntries;

        public long Length { get; }
        public long RawLength { get; }

        public ArchiveBlocks(ArchiveFile owner, IByteSource source, long dataStart, int[] rawSizes, int[] sizes)
        {
            this.owner = owner;
            this.source = source;
            this.rawSizes = rawSizes;
            this.sizes = sizes;
            rawOffsets = new long[sizes.Length];
            starts = new long[sizes.Length];
            long raw = dataStart, start = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                if (sizes[i] < 0 || rawSizes[i] < 0)
                {
                    throw new InvalidDataException($"Invalid size for block {i}");
                }
                rawOffsets[i] = raw;
                starts[i] = start;
                raw += rawSizes[i];
                start += sizes[i];
            }
            RawLength = raw - dataStart;
            Length = start;
        }

        public int Count => sizes.Length;
        public bool ParallelDecode => owner.ParallelDecode;
        public int Start(int index) => (int)starts[index];

        public byte[] GetBlock(int index) => BlockCache.GetOrAdd(new BlockKey(this, index, -1), () => Decode(index));

        public (byte[] Data, long Start) GetChunkAt(long position)
        {
            var index = FindBlock(position);
            if (index < 0)
            {
                return (Array.Empty<byte>(), position);
            }
            if (sizes[index] <= ArchiveFile.SpillBlockSize)
            {
                return (GetBlock(index), starts[index]);
            }
            var chunk = (int)((position - starts[index]) / SpillChunkSize);
            var chunkStart = starts[index] + (long)chunk * SpillChunkSize;
            var data = BlockCache.GetOrAdd(new BlockKey(this, index, chunk), () => ReadSpilledChunk(index, chunk));
            return (data, chunkStart);
        }

        private int FindBlock(long position)
        {
            int lo = 0, hi = starts.Length - 1, found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                if (starts[mid] <= position)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return found >= 0 && position < starts[found] + sizes[found] ? found : -1;
        }

        private byte[] Decode(int index)
        {
            try
            {
                return DecodeNow(index);
            }
            catch (Exception e) when (e is not ObjectDisposedException)
            {
                owner.BlockDamaged?.Invoke($"Block {index} can't be decoded", e);
                throw;
            }
        }

        private byte[] DecodeNow(int index)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var rawSize = rawSizes[index];
            if (rawOffsets[index] + rawSize > source.Length)
            {
                throw new EndOfStreamException($"Block {index} goes past the end of the file");
            }
            if (sizes[index] > owner.MaxBlockSize(index, rawSize))
            {
                throw new InvalidDataException($"Invalid size for block {index}: {sizes[index]} bytes from {rawSize}");
            }
            var raw = rawSize <= MaxPooledRaw ? ArrayPool<byte>.Shared.Rent(rawSize) : GC.AllocateUninitializedArray<byte>(rawSize);
            try
            {
                source.ReadExactlyAt(rawOffsets[index], raw.AsSpan(0, rawSize));
                var destination = GC.AllocateUninitializedArray<byte>(sizes[index]);
                owner.DecodeBlock(index, raw, rawSize, destination);
                BlockCache.CountDecode(destination.Length);
                return destination;
            }
            finally
            {
                if (raw.Length <= MaxPooledRaw)
                    ArrayPool<byte>.Shared.Return(raw);
            }
        }

        private SafeFileHandle GetSpilledBlock(int index)
        {
            if (spilled == null)
                Interlocked.CompareExchange(ref spilled, new SafeFileHandle[sizes.Length], null);
            lock (spilled)
            {
                if (spilled[index] == null)
                {
                    var data = Decode(index);
                    var handle = MemoryPolicy.CreateCacheFile();
                    RandomAccess.Write(handle, data, 0);
                    spilled[index] = handle;
                }
                return spilled[index];
            }
        }

        private byte[] ReadSpilledChunk(int index, int chunk)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var handle = GetSpilledBlock(index);
            var offset = (long)chunk * SpillChunkSize;
            var data = GC.AllocateUninitializedArray<byte>((int)Math.Min(SpillChunkSize, sizes[index] - offset));
            var read = 0;
            while (read < data.Length)
            {
                var n = RandomAccess.Read(handle, data.AsSpan(read), offset + read);
                if (n <= 0)
                    throw new EndOfStreamException("Spilled block is shorter than expected");
                read += n;
            }
            return data;
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            BlockCache.Remove(this);
            if (spilled != null)
            {
                foreach (var handle in spilled)
                    handle?.Dispose();
            }
            source.Dispose();
        }
    }
}
