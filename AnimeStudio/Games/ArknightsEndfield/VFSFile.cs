using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace AnimeStudio
{
    public class VFSFile : ArchiveFile
    {

        public long Offset;
        private EndfieldVersion? version;

        public VFSFile(FileReader reader, string path, EndfieldVersion? version)
        {
            Offset = reader.Position;
            reader.Endian = EndianType.BigEndian;


            if (!VFSUtils.IsValidHeader(reader, version))
            {
                throw new Exception("Not a VFS file / VFS version mismatch");
            }

            // read header
            reader.ReadBytes(8);
            m_Header = VFSUtils.ReadHeader(reader, version);
            Logger.Verbose($"Header : {m_Header.ToString()}");

            // go to blocks info
            uint blockInfosOffset;

            if ((m_Header.flags & ArchiveFlags.BlocksInfoAtTheEnd) != 0)
                blockInfosOffset = (uint)(m_Header.size) - m_Header.compressedBlocksInfoSize;
            else
            {
                if (m_Header.encFlags >= 7)
                    blockInfosOffset = 48;
                else
                    blockInfosOffset = 40;
            }

            reader.Position = Offset + blockInfosOffset;
            ReadBlocksInfoAndDirectory(reader, version);

            // go to data
            uint dataOffset;

            if (m_Header.encFlags >= 7)
                dataOffset = 48;
            else
                dataOffset = 40;
            if (((m_Header.flags) & ArchiveFlags.BlocksInfoAtTheEnd) == 0)
            {
                var temp = m_Header.compressedBlocksInfoSize;
                if (((m_Header.flags) & ArchiveFlags.BlockInfoNeedPaddingAtStart) != 0)
                    temp = (temp + 15) & 0xFFFFFFF0;
                dataOffset += temp;
            }

            reader.Position = Offset + dataOffset;

            //
            this.version = version;
            ReadBlocks(reader);
        }

        private void ReadBlocksInfoAndDirectory(FileReader reader, EndfieldVersion? version)
        {
            byte[] blocksInfoBytes = reader.ReadBytes((int)m_Header.compressedBlocksInfoSize);

            MemoryStream blocksInfoUncompressedStream = new MemoryStream();
            if (((int)m_Header.flags & 0x3F) != 0)
            {
                // compressed + encrypted
                VFSUtils.DecryptBlock(blocksInfoBytes, version);

                var uncompressedSize = m_Header.uncompressedBlocksInfoSize;
                var blocksInfoBytesSpan = blocksInfoBytes.AsSpan(0, blocksInfoBytes.Length);
                CheckLz4Size(blocksInfoBytes.Length, uncompressedSize);
                var uncompressedBytes = ArrayPool<byte>.Shared.Rent((int)uncompressedSize);

                try
                {
                    var uncompressedBytesSpan = uncompressedBytes.AsSpan(0, (int)uncompressedSize);
                    // normal LZ4
                    var numWrite = LZ4.Instance.Decompress(blocksInfoBytesSpan, uncompressedBytesSpan);

                    if (numWrite != uncompressedSize)
                    {
                        throw new IOException($"Lz4 decompression error, write {numWrite} bytes but expected {uncompressedSize} bytes");
                    }
                    blocksInfoUncompressedStream = new MemoryStream(uncompressedBytesSpan.ToArray());
                } catch (Exception e)
                {
                    throw new IOException($"Lz4 decompression error {e.Message}");
                } finally
                {
                    ArrayPool<byte>.Shared.Return(uncompressedBytes);
                }
            } else
            {
                blocksInfoUncompressedStream = new MemoryStream(blocksInfoBytes);
            }

            // read
            using (var blocksInfoReader = new EndianBinaryReader(blocksInfoUncompressedStream))
            {
                reader.Endian = EndianType.BigEndian;
                m_BlocksInfo = VFSUtils.ReadBlocksInfos(blocksInfoReader, version);
                m_DirectoryInfo = VFSUtils.ReadDirectoryInfos(blocksInfoReader, version);
            }
        }

        protected override int RawBlockSize(int index)
        {
            var blockInfo = m_BlocksInfo[index];
            return (int)blockInfo.flags == 0 ? (int)blockInfo.uncompressedSize : (int)blockInfo.compressedSize;
        }

        protected internal override long MaxBlockSize(int index, int rawLength) => (int)m_BlocksInfo[index].flags == 0 ? rawLength : rawLength * MaxLz4Ratio;

        protected internal override void DecodeBlock(int index, byte[] raw, int rawLength, byte[] destination)
        {
            var compressionType = (int)m_BlocksInfo[index].flags; // no mask
            var compressed = raw.AsSpan(0, rawLength);
            switch (compressionType)
            {
                case 0:
                    compressed[..Math.Min(rawLength, destination.Length)].CopyTo(destination);
                    break;
                case 5:
                    try
                    {
                        VFSUtils.DecryptBlock(compressed, version);
                        // LZ4Inv this time
                        var numWrite = LZ4Inv.Instance.Decompress(compressed, destination);
                        if (numWrite != destination.Length)
                        {
                            Logger.Warning($"Lz4 decompression error, write {numWrite} bytes but expected {destination.Length} bytes");
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Error($"Lz4 decompression error : {e.Message}");
                    }
                    break;
                default:
                    throw new Exception($"Unsupported block compression type {compressionType}");
            }
        }

    }
}
