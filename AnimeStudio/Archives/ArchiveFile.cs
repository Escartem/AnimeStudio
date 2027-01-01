using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio
{
    public abstract class ArchiveFile : IDisposable
    {
        public static bool LazyBlocks = true;

        public static int SpillBlockSize = 64 * 1024 * 1024;

        public BundleFile.Header m_Header;
        public List<StreamFile> fileList;

        protected List<BundleFile.StorageBlock> m_BlocksInfo;
        protected List<BundleFile.Node> m_DirectoryInfo;

        private ArchiveBlocks blocks;

        // blocks are only decoded when their data is needed, long after the file was opened
        internal Action<string, Exception> BlockDamaged;

        public static ArchiveFile Open(FileReader reader, Game game) => reader.FileType switch
        {
            FileType.BundleFile => new BundleFile(reader, game),
            _ => GameManager.GetFormat(reader.FileType) is { } format
                ? format.Open(reader, game)
                : throw new NotSupportedException($"Unsupported game block file type {reader.FileType}"),
        };

        public static string ExpectedGameClass(FileType fileType) => GameManager.GetFormat(fileType)?.ExpectedGameClass ?? nameof(Mr0k);

        protected internal virtual bool ParallelDecode => false;

        protected virtual int RawBlockSize(int index) => (int)m_BlocksInfo[index].compressedSize;

        // lz4 can't grow more than this
        protected const long MaxLz4Ratio = 255;

        // damaged sizes would allocate up to 2 GB
        protected internal virtual long MaxBlockSize(int index, int rawLength) => long.MaxValue;

        protected static void CheckLz4Size(long compressedSize, long size)
        {
            if (size > compressedSize * MaxLz4Ratio)
            {
                throw new InvalidDataException($"Invalid blocks info size: {size} bytes from {compressedSize}");
            }
        }

        // raw can be modified in place
        protected internal abstract void DecodeBlock(int index, byte[] raw, int rawLength, byte[] destination);

        // HNA CB1 blocks depend on another one
        protected byte[] GetDecodedBlock(int index) => blocks.GetBlock(index);

        // leaves reader after the last block, where a chained container starts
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

        // UnityWeb and UnityRaw can't be read block by block
        protected MemoryStream CreateBlocksStream(string path)
        {
            var uncompressedSizeSum = m_BlocksInfo.Sum(x => (long)x.uncompressedSize);
            if (uncompressedSizeSum < 0 || uncompressedSizeSum > Array.MaxLength)
            {
                throw new InvalidDataException($"Invalid decompressed block size: {uncompressedSizeSum}");
            }
            // publiclyVisible so ReadFiles can slice it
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
}
