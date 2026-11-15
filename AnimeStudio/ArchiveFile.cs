using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AnimeStudio
{
    // Base of the bundle-like containers (UnityFS, mhy, Blb3, Hyg, VFS). Blocks are decoded on first read.
    public abstract class ArchiveFile : IDisposable
    {
        // False decodes everything on open.
        public static bool LazyBlocks = true;

        // Bigger blocks (LZMA bundles are a single one) are decoded to a file in the cache folder and read in chunks.
        public static int SpillBlockSize = 64 * 1024 * 1024;

        public BundleFile.Header m_Header;
        public List<StreamFile> fileList;

        protected List<BundleFile.StorageBlock> m_BlocksInfo;
        protected List<BundleFile.Node> m_DirectoryInfo;

        private ArchiveBlocks blocks;

        public static ArchiveFile Open(FileReader reader, Game game) => reader.FileType switch
        {
            FileType.BundleFile => new BundleFile(reader, game),
            _ => GameManager.GetFormat(reader.FileType) is { } format
                ? format.Open(reader, game)
                : throw new NotSupportedException($"Unsupported game block file type {reader.FileType}"),
        };

        // For the error shown when the selected game doesn't match.
        public static string ExpectedGameClass(FileType fileType) => GameManager.GetFormat(fileType)?.ExpectedGameClass ?? nameof(Mr0k);

        // False when the format's crypto keeps static state.
        protected internal virtual bool ParallelDecode => false;

        // Some formats store uncompressed blocks at their uncompressed size.
        protected virtual int RawBlockSize(int index) => (int)m_BlocksInfo[index].compressedSize;

        // LZ4 can't grow more than this many times.
        protected const long MaxLz4Ratio = 255;

        // Largest size a block can decode to, so damaged sizes don't allocate up to 2 GB.
        protected internal virtual long MaxBlockSize(int index, int rawLength) => long.MaxValue;

        protected static void CheckLz4Size(long compressedSize, long size)
        {
            if (size > compressedSize * MaxLz4Ratio)
            {
                throw new InvalidDataException($"Invalid blocks info size: {size} bytes from {compressedSize}");
            }
        }

        // raw can be modified in place, destination has the exact uncompressed size.
        protected internal abstract void DecodeBlock(int index, byte[] raw, int rawLength, byte[] destination);

        // For formats where a block depends on another one (HNA CB1).
        protected byte[] GetDecodedBlock(int index) => blocks.GetBlock(index);

        // Expects reader at the first block and leaves it after the last one, where a chained container starts.
        protected void ReadBlocks(FileReader reader)
        {
            var source = ByteSource.FromStream(reader.BaseStream, out var origin);
            blocks = new ArchiveBlocks(this, source, origin + reader.Position, Enumerable.Range(0, m_BlocksInfo.Count).Select(RawBlockSize).ToArray(),
                m_BlocksInfo.Select(x => (int)x.uncompressedSize).ToArray());
            Logger.Verbose($"Total size of decompressed blocks: {blocks.Length}");
            reader.Position += blocks.RawLength;

            if (!LazyBlocks && blocks.Length <= Array.MaxLength)
            {
                ReadBlocksEagerly();
                return;
            }

            fileList = m_DirectoryInfo.Select(node => new StreamFile
            {
                path = node.path,
                fileName = Path.GetFileName(node.path),
                stream = new ArchiveStream(blocks, node.offset, node.size),
            }).ToList();
        }

        private void ReadBlocksEagerly()
        {
            var buffer = GC.AllocateUninitializedArray<byte>((int)blocks.Length);
            for (int i = 0; i < m_BlocksInfo.Count; i++)
            {
                var block = blocks.GetBlock(i);
                block.CopyTo(buffer, blocks.Start(i));
            }
            blocks.Dispose();
            blocks = null;
            using var blocksStream = new MemoryStream(buffer, 0, buffer.Length, writable: false, publiclyVisible: true);
            ReadFiles(blocksStream);
        }

        // UnityWeb and UnityRaw can't be read block by block.
        protected MemoryStream CreateBlocksStream(string path)
        {
            var uncompressedSizeSum = m_BlocksInfo.Sum(x => (long)x.uncompressedSize);
            if (uncompressedSizeSum < 0 || uncompressedSizeSum > Array.MaxLength)
            {
                throw new InvalidDataException($"Invalid decompressed block size: {uncompressedSizeSum}");
            }
            // publiclyVisible lets ReadFiles slice the buffer instead of copying.
            var buffer = GC.AllocateUninitializedArray<byte>((int)uncompressedSizeSum);
            return new MemoryStream(buffer, 0, buffer.Length, writable: true, publiclyVisible: true);
        }

        protected void ReadFiles(MemoryStream blocksStream)
        {
            blocksStream.TryGetBuffer(out var shared);
            fileList = new List<StreamFile>();
            foreach (var node in m_DirectoryInfo)
            {
                var file = new StreamFile
                {
                    path = node.path,
                    fileName = Path.GetFileName(node.path),
                };
                if (shared.Array != null && node.offset >= 0 && node.offset + node.size <= shared.Count)
                {
                    file.stream = new MemoryStream(shared.Array, shared.Offset + (int)node.offset, (int)node.size, writable: false, publiclyVisible: true);
                }
                else
                {
                    file.stream = new MemoryStream();
                    blocksStream.Position = node.offset;
                    blocksStream.CopyTo(file.stream, node.size);
                    file.stream.Position = 0;
                }
                fileList.Add(file);
            }
        }

        // The streams keep what they need.
        public void ReleaseDirectory()
        {
            fileList = null;
            m_DirectoryInfo = null;
            m_Header = null;
        }

        public void Dispose()
        {
            blocks?.Dispose();
            blocks = null;
        }
    }

    // Where each block is, in the file and once decoded.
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
        // Lets Remove skip containers with nothing cached.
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

        // The decoded piece holding position, and where it starts.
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

        // -1 past the end.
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
                    var directory = MemoryPolicy.CacheDirectory;
                    Directory.CreateDirectory(directory);
                    var handle = File.OpenHandle(Path.Combine(directory, $"{Guid.NewGuid():N}.block"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
                    RandomAccess.Write(handle, Decode(index), 0);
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

    internal readonly record struct BlockKey(ArchiveBlocks Blocks, int Index, int Chunk);

    // Enough to open a file of a container again.
    internal readonly record struct ArchiveRange(ArchiveBlocks Blocks, long Start, long Length)
    {
        public ArchiveStream Open() => new ArchiveStream(Blocks, Start, Length);
    }

    // LRU of decoded blocks. Readers keep a reference to their current block, dropping it here is safe.
    public static class BlockCache
    {
        public static long Capacity = 256L * 1024 * 1024;

        public static long DecodedBlocks => Interlocked.Read(ref decodedBlocks);
        public static long DecodedBytes => Interlocked.Read(ref decodedBytes);

        private static readonly object gate = new();
        // UnityCN, Blb and VFS keep static state, their blocks are decoded one at a time.
        private static readonly object decodeGate = new();
        private static readonly Dictionary<BlockKey, LinkedListNode<(BlockKey Key, byte[] Data)>> entries = new();
        private static readonly LinkedList<(BlockKey Key, byte[] Data)> order = new();
        private static long size;
        private static long decodedBlocks, decodedBytes;

        internal static byte[] GetOrAdd(BlockKey key, Func<byte[]> decode)
        {
            if (TryGet(key, out var data))
                return data;
            if (key.Blocks.ParallelDecode)
            {
                // Two threads can decode the same block, the first one stored wins.
                return Add(key, decode());
            }
            lock (decodeGate)
            {
                if (TryGet(key, out data))
                    return data;
                return Add(key, decode());
            }
        }

        private static byte[] Add(BlockKey key, byte[] data)
        {
            lock (gate)
            {
                if (entries.TryGetValue(key, out var existing))
                    return existing.Value.Data;
                entries[key] = order.AddFirst((key, data));
                key.Blocks.CachedEntries++;
                size += data.Length;
                while (size > Capacity && order.Count > 1)
                {
                    var last = order.Last;
                    order.RemoveLast();
                    entries.Remove(last.Value.Key);
                    last.Value.Key.Blocks.CachedEntries--;
                    size -= last.Value.Data.Length;
                }
            }
            return data;
        }

        private static bool TryGet(BlockKey key, out byte[] data)
        {
            lock (gate)
            {
                if (entries.TryGetValue(key, out var node))
                {
                    order.Remove(node);
                    order.AddFirst(node);
                    data = node.Value.Data;
                    return true;
                }
            }
            data = null;
            return false;
        }

        internal static void CountDecode(int bytes)
        {
            Interlocked.Increment(ref decodedBlocks);
            Interlocked.Add(ref decodedBytes, bytes);
        }

        internal static void Remove(ArchiveBlocks blocks)
        {
            lock (gate)
            {
                if (blocks.CachedEntries <= 0)
                    return;
                var node = order.First;
                while (node != null)
                {
                    var next = node.Next;
                    if (ReferenceEquals(node.Value.Key.Blocks, blocks))
                    {
                        order.Remove(node);
                        entries.Remove(node.Value.Key);
                        size -= node.Value.Data.Length;
                        if (--blocks.CachedEntries == 0)
                            break;
                    }
                    node = next;
                }
            }
        }

        public static void Clear()
        {
            lock (gate)
            {
                foreach (var (key, _) in order)
                    key.Blocks.CachedEntries = 0;
                entries.Clear();
                order.Clear();
                size = 0;
            }
        }
    }

    // A file of a container, read-only.
    public sealed class ArchiveStream : Stream
    {
        private readonly ArchiveBlocks blocks;
        private readonly long start;
        private readonly long length;
        private long position;
        // Most reads continue in the same block. Weak, so idle streams don't keep blocks alive.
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
