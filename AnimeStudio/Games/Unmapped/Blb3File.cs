using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimeStudio
{
    public class Blb3File : ArchiveFile
    {
        private byte[] Header;

        public long Offset;

        public Blb3File(FileReader reader, string path)
        {
            // normal blb3 init
            BlbUtils.InitKeys(CryptoHelper.Blb3RC4Key, CryptoHelper.Blb3SBox, CryptoHelper.Blb3ShiftRow, CryptoHelper.Blb3Key, CryptoHelper.Blb3Mul);

            Offset = reader.Position;
            reader.Endian = EndianType.LittleEndian;

            var signature = reader.ReadStringToNull(4);
            Logger.Verbose($"Parsed signature {signature}");
            if (signature != "Blb\x03")
                throw new Exception("not a Blb3 file");

            var size = reader.ReadUInt32();
            m_Header = new BundleFile.Header
            {
                version = 6,
                unityVersion = "5.x.x",
                unityRevision = "2017.4.30f1",
                flags = 0
            };
            m_Header.compressedBlocksInfoSize = size;
            m_Header.uncompressedBlocksInfoSize = size;

            Logger.Verbose($"Header: {m_Header}");
            reader.ReadUInt32();
            Header = reader.ReadBytes(16);

            var header = reader.ReadBytes((int)m_Header.compressedBlocksInfoSize);

            BlbUtils.Decrypt(Header, header);

            ReadBlocksInfoAndDirectory(header);
            ReadBlocks(reader);
        }

        private void ReadBlocksInfoAndDirectory(byte[] header)
        {
            using var stream = new MemoryStream(header);
            using var reader = new EndianBinaryReader(stream, EndianType.LittleEndian);

            m_Header.size = reader.ReadUInt32();
            var lastUncompressedSize = reader.ReadUInt32();

            reader.Position += 4;
            var blobOffset = reader.ReadInt32();
            var blobSize = reader.ReadUInt32();
            var compressionType = (CompressionType)reader.ReadByte();
            var uncompressedSize = (uint)1 << reader.ReadByte();
            reader.AlignStream();

            var blocksInfoCount = reader.ReadInt32();
            var nodesCount = reader.ReadInt32();

            var blocksInfoOffset = reader.Position + reader.ReadInt64();
            var nodesInfoOffset = reader.Position + reader.ReadInt64();
            var flagInfoOffset = reader.Position + reader.ReadInt64();

            reader.Position = blocksInfoOffset;
            m_BlocksInfo = new List<BundleFile.StorageBlock>();
            Logger.Verbose($"Blocks count: {blocksInfoCount}");
            for (int i = 0; i < blocksInfoCount; i++)
            {
                m_BlocksInfo.Add(new BundleFile.StorageBlock
                {
                    compressedSize = reader.ReadUInt32(),
                    uncompressedSize = i == blocksInfoCount - 1 ? lastUncompressedSize : uncompressedSize,
                    flags = (StorageBlockFlags)compressionType
                });

                Logger.Verbose($"Block {i} Info: {m_BlocksInfo[i]}");
            }
            for (int i = m_BlocksInfo.Count - 1; i > 0; i--)
            {
                m_BlocksInfo[i].compressedSize -= m_BlocksInfo[i - 1].compressedSize;
                m_BlocksInfo[i].flags = (StorageBlockFlags)(m_BlocksInfo[i].compressedSize == m_BlocksInfo[i].uncompressedSize ? CompressionType.None : compressionType);
            }

            reader.Position = nodesInfoOffset;
            m_DirectoryInfo = new List<BundleFile.Node>();
            Logger.Verbose($"Directory count: {nodesCount}");
            for (int i = 0; i < nodesCount; i++)
            {
                m_DirectoryInfo.Add(new BundleFile.Node
                {
                    offset = reader.ReadInt32(),
                    size = reader.ReadInt32()
                });

                var pos = reader.Position;
                reader.Position = flagInfoOffset + (i / 32) * 4;
                var flag = reader.ReadUInt32();

                m_DirectoryInfo[i].flags = ((flag >> (i % 32)) & 1) != 0 ? 4u : 0u;
                reader.Position = pos;

                var pathOffset = reader.Position + reader.ReadInt64();

                pos = reader.Position;
                reader.Position = pathOffset;
                m_DirectoryInfo[i].path = reader.ReadStringToNull();
                reader.Position = pos;

                Logger.Verbose($"Directory {i} Info: {m_DirectoryInfo[i]}");
            }
        }

        protected override int RawBlockSize(int index)
        {
            var blockInfo = m_BlocksInfo[index];
            return (CompressionType)(blockInfo.flags & StorageBlockFlags.CompressionTypeMask) == CompressionType.None
                ? (int)blockInfo.uncompressedSize
                : (int)blockInfo.compressedSize;
        }

        protected internal override void DecodeBlock(int index, byte[] raw, int rawLength, byte[] destination)
        {
            var compressionType = (CompressionType)(m_BlocksInfo[index].flags & StorageBlockFlags.CompressionTypeMask);
            var compressed = raw.AsSpan(0, rawLength);
            switch (compressionType)
            {
                case CompressionType.None:
                    BlbUtils.Decrypt(Header, compressed);
                    compressed[..Math.Min(rawLength, destination.Length)].CopyTo(destination);
                    break;
                case CompressionType.Oodle:
                    {
                        if (rawLength > 6)
                            BlbUtils.Decrypt(Header, compressed);
                        var numWrite = OodleHelper.Decompress(compressed, destination);
                        if (numWrite != destination.Length)
                        {
                            Logger.Warning($"Oodle decompression error, write {numWrite} bytes but expected {destination.Length} bytes");
                        }
                        break;
                    }
                case CompressionType.Lzma:
                    using (var compressedStream = new MemoryStream(raw, 0, rawLength))
                    using (var decompressedStream = new MemoryStream(destination))
                    {
                        SevenZipHelper.StreamDecompress(compressedStream, decompressedStream, rawLength, destination.Length);
                    }
                    break;
                case CompressionType.Lz4:
                case CompressionType.Lz4HC:
                    try
                    {
                        BlbUtils.Decrypt(Header, compressed);
                        var numWrite = LZ4.Instance.Decompress(compressed, destination);
                        if (numWrite != destination.Length)
                        {
                            Logger.Warning($"Lz4 decompression error, write {numWrite} bytes but expected {destination.Length} bytes");
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Error($"Lz4 decompression error {e.Message}");
                    }
                    break;
                default:
                    throw new IOException($"Unsupported compression type {compressionType}");
            }
        }

    }
}