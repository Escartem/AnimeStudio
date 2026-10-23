using ZstdSharp;
using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Buffers;


namespace AnimeStudio
{
    [Flags]
    public enum ArchiveFlags
    {
        CompressionTypeMask = 0x3f,
        BlocksAndDirectoryInfoCombined = 0x40,
        BlocksInfoAtTheEnd = 0x80,
        OldWebPluginCompatibility = 0x100,
        BlockInfoNeedPaddingAtStart = 0x200,
        UnityCNEncryption = 0x400,
        UnityCNEncryption2 = 0x1000
    }

    [Flags]
    public enum StorageBlockFlags
    {
        CompressionTypeMask = 0x3f,
        Streamed = 0x40,
    }

    public enum CompressionType
    {
        None,
        Lzma,
        Lz4,
        Lz4HC,
        Lzham,
        Lz4Mr0k,
        Lz4Inv = 5,
        Zstd = 5,
        Lz4Lit4 = 4,
        Lz4Lit5 = 5,
        OodleHSR = 6,
        OodleMr0k = 7,
        Oodle = 9,
    }

    public class BundleFile : ArchiveFile
    {
        public class Header
        {
            public string signature;
            public uint version;
            public string unityVersion;
            public string unityRevision;
            public long size;
            public uint compressedBlocksInfoSize;
            public uint uncompressedBlocksInfoSize;
            public ArchiveFlags flags;
            public uint encFlags;

            public override string ToString()
            {
                var sb = new StringBuilder();
                sb.Append($"signature: {signature} | ");
                sb.Append($"version: {version} | ");
                sb.Append($"unityVersion: {unityVersion} | ");
                sb.Append($"unityRevision: {unityRevision} | ");
                sb.Append($"size: 0x{size:X8} | ");
                sb.Append($"compressedBlocksInfoSize: 0x{compressedBlocksInfoSize:X8} | ");
                sb.Append($"uncompressedBlocksInfoSize: 0x{uncompressedBlocksInfoSize:X8} | ");
                sb.Append($"flags: 0x{(int)flags:X8}");
                return sb.ToString();
            }
        }

        public class StorageBlock
        {
            public uint compressedSize;
            public uint uncompressedSize;
            public StorageBlockFlags flags;

            public override string ToString()
            {
                var sb = new StringBuilder();
                sb.Append($"compressedSize: 0x{compressedSize:X8} | ");
                sb.Append($"uncompressedSize: 0x{uncompressedSize:X8} | ");
                sb.Append($"flags: 0x{(int)flags:X8}");
                return sb.ToString();
            }
        }

        public class Node
        {
            public long offset;
            public long size;
            public uint flags;
            public string path;

            public override string ToString()
            {
                var sb = new StringBuilder();
                sb.Append($"offset: 0x{offset:X8} | ");
                sb.Append($"size: 0x{size:X8} | ");
                sb.Append($"flags: {flags} | ");
                sb.Append($"path: {path}");
                return sb.ToString();
            }
        }

        private Game Game;
        private UnityCN UnityCN;
        private string path;

        private bool HasUncompressedDataHash = true;
        private bool HasBlockInfoNeedPaddingAtStart = true;

        public BundleFile(FileReader reader, Game game)
        {
            Game = game;
            path = reader.FullPath;
            m_Header = ReadBundleHeader(reader);
            switch (m_Header.signature)
            {
                case "UnityArchive":
                    break; //TODO
                case "UnityWeb":
                case "UnityRaw":
                    if (m_Header.version == 6)
                    {
                        goto case "UnityFS";
                    }
                    ReadHeaderAndBlocksInfo(reader);
                    using (var blocksStream = CreateBlocksStream(reader.FullPath))
                    {
                        ReadBlocksAndDirectory(reader, blocksStream);
                        ReadFiles(blocksStream);
                    }
                    break;
                case "UnityFS":
                case "ENCR":
                    ReadHeader(reader);
                    if (game.IsUnityCN())
                    {
                        ReadUnityCN(reader);
                    }
                    else if(game.Type.IsAzurPromiliaCBT2())
                    {
                        UnityCN.SetKey("7a346c32336268352333356826333231");
                        ReadUnityCN(reader);
                    }
                    ReadBlocksInfoAndDirectory(reader);
                    ReadBlocks(reader);
                    break;
            }
        }

        private Header ReadBundleHeader(FileReader reader)
        {
            Header header = new Header();
            header.signature = reader.ReadStringToNull(20);
            Logger.Verbose($"Parsed signature {header.signature}");
            switch (header.signature)
            {
                case "UnityFS":
                    if (Game.Type.IsBH3Group() || Game.Type.IsBH3PrePre())
                    {
                        if (Game.Type.IsBH3Group())
                        {
                            var key = reader.ReadUInt32();
                            if (key <= 11)
                            {
                                reader.Position -= 4;
                                goto default;
                            }
                            Logger.Verbose($"Encrypted bundle header with key {key}");
                            XORShift128.InitSeed(key);
                        }
                        else if (Game.Type.IsBH3PrePre())
                        {
                            Logger.Verbose($"Encrypted bundle header with key {reader.Length}");
                            XORShift128.InitSeed((uint)reader.Length);
                        }

                        header.version = 6;
                        header.unityVersion = "5.x.x";
                        header.unityRevision = "2017.4.18f1";
                    }
                    else
                    {
                        header.version = reader.ReadUInt32();
                        header.unityVersion = reader.ReadStringToNull();
                        header.unityRevision = reader.ReadStringToNull();
                    }
                    break;
                case "ENCR":
                    header.version = 6; // is 7 but does not have uncompressedDataHash
                    header.unityVersion = "5.x.x";
                    header.unityRevision = "2019.4.32f1";
                    HasUncompressedDataHash = false;
                    break;
                default:
                    if (Game.Type.IsNaraka())
                    {
                        header.signature = "UnityFS";
                        goto case "UnityFS";
                    }
                    header.version = reader.ReadUInt32();
                    header.unityVersion = reader.ReadStringToNull();
                    header.unityRevision = reader.ReadStringToNull();
                    break;

            }
            return header;
        }

        private void ReadHeaderAndBlocksInfo(FileReader reader)
        {
            if (m_Header.version >= 4)
            {
                var hash = reader.ReadBytes(16);
                var crc = reader.ReadUInt32();
            }
            var minimumStreamedBytes = reader.ReadUInt32();
            m_Header.size = reader.ReadUInt32();
            var numberOfLevelsToDownloadBeforeStreaming = reader.ReadUInt32();
            var levelCount = reader.ReadInt32();
            m_BlocksInfo = new List<StorageBlock>();
            for (int i = 0; i < levelCount; i++)
            {
                var storageBlock = new StorageBlock()
                {
                    compressedSize = reader.ReadUInt32(),
                    uncompressedSize = reader.ReadUInt32(),
                };
                if (i == levelCount - 1)
                {
                    m_BlocksInfo.Add(storageBlock);
                }
            }
            if (m_Header.version >= 2)
            {
                var completeFileSize = reader.ReadUInt32();
            }
            if (m_Header.version >= 3)
            {
                var fileInfoHeaderSize = reader.ReadUInt32();
            }
            reader.Position = m_Header.size;
        }

        private void ReadBlocksAndDirectory(FileReader reader, Stream blocksStream)
        {
            Logger.Verbose($"Writing block and directory to blocks stream...");

            var isCompressed = m_Header.signature == "UnityWeb";
            foreach (var blockInfo in m_BlocksInfo)
            {
                var uncompressedBytes = reader.ReadBytes((int)blockInfo.compressedSize);
                if (isCompressed)
                {
                    using var memoryStream = new MemoryStream(uncompressedBytes);
                    using var decompressStream = SevenZipHelper.StreamDecompress(memoryStream);
                    uncompressedBytes = decompressStream.ToArray();
                }
                blocksStream.Write(uncompressedBytes, 0, uncompressedBytes.Length);
            }
            blocksStream.Position = 0;
            var blocksReader = new EndianBinaryReader(blocksStream);
            var nodesCount = blocksReader.ReadInt32();
            m_DirectoryInfo = new List<Node>();
            Logger.Verbose($"Directory count: {nodesCount}");
            for (int i = 0; i < nodesCount; i++)
            {
                m_DirectoryInfo.Add(new Node
                {
                    path = blocksReader.ReadStringToNull(),
                    offset = blocksReader.ReadUInt32(),
                    size = blocksReader.ReadUInt32()
                });
            }
        }

        private void ReadHeader(FileReader reader)
        {
            if (XORShift128.Init)
            {
                if (Game.Type.IsBH3PrePre())
                {
                    m_Header.uncompressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();
                    m_Header.compressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();
                    m_Header.flags = (ArchiveFlags)(reader.ReadUInt32() ^ XORShift128.NextDecryptInt());
                    m_Header.size = reader.ReadInt64() ^ XORShift128.NextDecryptLong();
                    reader.ReadUInt32(); // version
                }
                else
                {
                    m_Header.flags = (ArchiveFlags)(reader.ReadUInt32() ^ XORShift128.NextDecryptInt());
                    m_Header.size = reader.ReadInt64() ^ XORShift128.NextDecryptLong();
                    m_Header.uncompressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();
                    m_Header.compressedBlocksInfoSize = reader.ReadUInt32() ^ XORShift128.NextDecryptUInt();
                }

                XORShift128.Init = false;
                Logger.Verbose($"Bundle header decrypted");
               
                var encUnityVersion = reader.ReadStringToNull();
                var encUnityRevision = reader.ReadStringToNull();
                return;
            }

            m_Header.size = reader.ReadInt64();
            m_Header.compressedBlocksInfoSize = reader.ReadUInt32();
            m_Header.uncompressedBlocksInfoSize = reader.ReadUInt32();
            m_Header.flags = (ArchiveFlags)reader.ReadUInt32();
            if (m_Header.signature != "UnityFS" && !Game.Type.IsSRGroup())
            {
                reader.ReadByte();
            }

            if (Game.Type.IsNaraka())
            {
                m_Header.compressedBlocksInfoSize -= 0xCA;
                m_Header.uncompressedBlocksInfoSize -= 0xCA;
            }

            Logger.Verbose($"Bundle header Info: {m_Header}");
        }

        private void ReadUnityCN(FileReader reader)
        {
            if(Game.Type.IsAzurPromiliaCBT2() && (m_Header.flags & ArchiveFlags.UnityCNEncryption) != 0)
            {
                UnityCN = new UnityCN(reader);
                return;
            }

            Logger.Verbose($"Attempting to decrypt file {reader.FileName} with UnityCN encryption");
            ArchiveFlags mask;

            var version = ParseVersion();
            //Flag changed it in these versions
            if (version[0] < 2020 || //2020 and earlier
                (version[0] == 2020 && version[1] == 3 && version[2] <= 34) || //2020.3.34 and earlier
                (version[0] == 2021 && version[1] == 3 && version[2] <= 2) || //2021.3.2 and earlier
                (version[0] == 2022 && version[1] == 3 && version[2] <= 1)) //2022.3.1 and earlier
            {
                mask = ArchiveFlags.BlockInfoNeedPaddingAtStart;
                HasBlockInfoNeedPaddingAtStart = false;
            }
            else
            {
                mask = ArchiveFlags.UnityCNEncryption;
                HasBlockInfoNeedPaddingAtStart = true;
            }

            Logger.Verbose($"Mask set to {mask}");

            if ((m_Header.flags & mask) != 0 || (m_Header.flags & ArchiveFlags.UnityCNEncryption2) != 0)
            {
                Logger.Verbose($"Encryption flag exist, file is encrypted, attempting to decrypt");
                UnityCN = new UnityCN(reader);
            }
        }

        private void ReadBlocksInfoAndDirectory(FileReader reader)
        {
            byte[] blocksInfoBytes;
            if (m_Header.version >= 7 && !Game.Type.IsSRGroup())
            {
                reader.AlignStream(16);
            }
            if ((m_Header.flags & ArchiveFlags.BlocksInfoAtTheEnd) != 0) //kArchiveBlocksInfoAtTheEnd
            {
                var position = reader.Position;
                // a HSR .block has many bundles, the stream end isn't the bundle end
                long bundleEnd = m_Header.size > 0
                    ? m_Header.size
                    : reader.BaseStream.Length;
                if (bundleEnd <= m_Header.compressedBlocksInfoSize)
                {
                    throw new InvalidDataException(
                        $"Bundle size {bundleEnd} is smaller than blocks-info size {m_Header.compressedBlocksInfoSize}");
                }
                reader.Position = bundleEnd - m_Header.compressedBlocksInfoSize;
                blocksInfoBytes = reader.ReadBytes((int)m_Header.compressedBlocksInfoSize);
                reader.Position = position;
            }
            else //0x40 BlocksAndDirectoryInfoCombined
            {
                blocksInfoBytes = reader.ReadBytes((int)m_Header.compressedBlocksInfoSize);
            }
            MemoryStream blocksInfoUncompresseddStream;
            var blocksInfoBytesSpan = blocksInfoBytes.AsSpan(0, (int)m_Header.compressedBlocksInfoSize);
            var uncompressedSize = m_Header.uncompressedBlocksInfoSize;
            var compressionType = (CompressionType)(m_Header.flags & ArchiveFlags.CompressionTypeMask);
            Logger.Verbose($"BlockInfo compression type: {compressionType}");
            switch (compressionType) //kArchiveCompressionTypeMask
            {
                case CompressionType.None: //None
                    {
                        blocksInfoUncompresseddStream = new MemoryStream(blocksInfoBytes);
                        break;
                    }
                case CompressionType.Lzma: //LZMA
                    {
                        blocksInfoUncompresseddStream = new MemoryStream((int)(uncompressedSize));
                        using (var blocksInfoCompressedStream = new MemoryStream(blocksInfoBytes))
                        {
                            SevenZipHelper.StreamDecompress(blocksInfoCompressedStream, blocksInfoUncompresseddStream, m_Header.compressedBlocksInfoSize, m_Header.uncompressedBlocksInfoSize);
                        }
                        blocksInfoUncompresseddStream.Position = 0;
                        break;
                    }
                case CompressionType.Lz4: //LZ4
                case CompressionType.Lz4HC: //LZ4HC
                    {
                        var uncompressedBytes = ArrayPool<byte>.Shared.Rent((int)uncompressedSize);
                        try
                        {
                            var uncompressedBytesSpan = uncompressedBytes.AsSpan(0, (int)uncompressedSize);
                            if (Game.Type.IsPerpetualNovelty())
                            {
                                var key = blocksInfoBytesSpan[1];
                                for (int j = 0; j < Math.Min(0x32, blocksInfoBytesSpan.Length); j++)
                                {
                                    blocksInfoBytesSpan[j] ^= key;
                                }
                            }
                            var numWrite = LZ4.Instance.Decompress(blocksInfoBytesSpan, uncompressedBytesSpan);
                            if (numWrite != uncompressedSize)
                            {
                                throw new IOException($"Lz4 decompression error, write {numWrite} bytes but expected {uncompressedSize} bytes");
                            }
                            blocksInfoUncompresseddStream = new MemoryStream(uncompressedBytesSpan.ToArray());
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(uncompressedBytes, true);
                        }
                        break;
                    }
                case CompressionType.Lz4Mr0k: //Lz4Mr0k
                    if (Mr0kUtils.IsMr0k(blocksInfoBytesSpan))
                    {
                        Logger.Verbose($"Header encrypted with mr0k, decrypting...");
                        blocksInfoBytesSpan = Mr0kUtils.Decrypt(blocksInfoBytesSpan, (Mr0k)Game).ToArray();
                    }
                    goto case CompressionType.Lz4HC;
                default:
                    throw new IOException($"Unsupported compression type {compressionType}");
            }
            using (var blocksInfoReader = new EndianBinaryReader(blocksInfoUncompresseddStream))
            {
                if (HasUncompressedDataHash)
                {
                    var uncompressedDataHash = blocksInfoReader.ReadBytes(16);
                }
                var blocksInfoCount = blocksInfoReader.ReadInt32();
                m_BlocksInfo = new List<StorageBlock>();
                Logger.Verbose($"Blocks count: {blocksInfoCount}");
                for (int i = 0; i < blocksInfoCount; i++)
                {
                    m_BlocksInfo.Add(new StorageBlock
                    {
                        uncompressedSize = blocksInfoReader.ReadUInt32(),
                        compressedSize = blocksInfoReader.ReadUInt32(),
                        flags = (StorageBlockFlags)blocksInfoReader.ReadUInt16()
                    });

                    Logger.Verbose($"Block {i} Info: {m_BlocksInfo[i]}");
                }

                var nodesCount = blocksInfoReader.ReadInt32();
                m_DirectoryInfo = new List<Node>();
                Logger.Verbose($"Directory count: {nodesCount}");
                for (int i = 0; i < nodesCount; i++)
                {
                    m_DirectoryInfo.Add(new Node
                    {
                        offset = blocksInfoReader.ReadInt64(),
                        size = blocksInfoReader.ReadInt64(),
                        flags = blocksInfoReader.ReadUInt32(),
                        path = blocksInfoReader.ReadStringToNull(),
                    });

                    Logger.Verbose($"Directory {i} Info: {m_DirectoryInfo[i]}");
                }
            }
            if (HasBlockInfoNeedPaddingAtStart && (m_Header.flags & ArchiveFlags.BlockInfoNeedPaddingAtStart) != 0)
            {
                reader.AlignStream(16);
            }
        }

        // How a block's bytes are decompressed, from its compression flag and the game. Several flags share a value
        // (5 is Lz4Mr0k, Lz4Inv, Zstd and Lz4Lit5) so the order of the arms matters.
        private enum BlockCodec { Lz4, Lz4Inv, Lz4Ak, Lz4Lit, Zstd, Oodle }

        private BlockCodec GetCodec(CompressionType compressionType) => compressionType switch
        {
            CompressionType.OodleHSR or CompressionType.OodleMr0k => BlockCodec.Oodle,
            CompressionType.Lz4 or CompressionType.Lz4HC => BlockCodec.Lz4,
            CompressionType.Lz4Mr0k when Game.Type.IsMhyGroup() => BlockCodec.Lz4,
            CompressionType.Lz4Inv when Game.Type.IsArknightsEndfieldCB2() => BlockCodec.Lz4Inv,
            CompressionType.Lz4Inv when Game.Type.IsArknightsEndfieldCB1() => BlockCodec.Lz4Ak,
            CompressionType.Lz4Lit4 or CompressionType.Lz4Lit5 when Game.Type.IsExAstris() => BlockCodec.Lz4Lit,
            CompressionType.Zstd when !Game.Type.IsMhyGroup() => BlockCodec.Zstd,
            CompressionType.Lz4Lit4 or CompressionType.Lz4Lit5 when Game.Type.IsArknights() => BlockCodec.Lz4Ak,
            _ => throw new IOException($"Unsupported compression type {compressionType}"),
        };

        // UnityCN decrypts with a shared static transform, the other block crypto is pure.
        protected internal override bool ParallelDecode => !Game.IsUnityCN() && !Game.Type.IsAzurPromiliaCBT2();

        protected internal override void DecodeBlock(int index, byte[] raw, int rawLength, byte[] destination)
        {
            var blockInfo = m_BlocksInfo[index];
            var compressionType = (CompressionType)(blockInfo.flags & StorageBlockFlags.CompressionTypeMask);
            Logger.Verbose($"Decoding block {index}, compression type {compressionType}");
            switch (compressionType)
            {
                case CompressionType.None:
                    raw.AsSpan(0, Math.Min(rawLength, destination.Length)).CopyTo(destination);
                    break;
                case CompressionType.Lzma:
                    if (Game.Type.IsNetEase() && index == 0)
                    {
                        NetEaseUtils.DecryptWithoutHeader(raw.AsSpan(0, rawLength));
                    }
                    using (var compressedStream = new MemoryStream(raw, 0, rawLength))
                    using (var decompressedStream = new MemoryStream(destination))
                    {
                        SevenZipHelper.StreamDecompress(compressedStream, decompressedStream, rawLength, destination.Length);
                    }
                    break;
                default:
                    {
                        var codec = GetCodec(compressionType);
                        // HNA CB1 XORs every block after the first with the decompressed first block.
                        var firstBlock = index > 0 && Game.Type.IsHNACB1() ? GetDecodedBlock(0) : null;
                        var compressed = DecryptBlock(raw, raw.AsSpan(0, rawLength), compressionType, codec, blockInfo, index, firstBlock, path);
                        Decompress(codec, compressed, destination);
                        break;
                    }
            }
        }

        // The per-game encryption of a block's compressed bytes. May return a slice of data (Mr0k strips its header).
        private Span<byte> DecryptBlock(byte[] buffer, Span<byte> data, CompressionType compressionType, BlockCodec codec, StorageBlock blockInfo, int index, byte[] firstBlock, string path)
        {
            switch (codec)
            {
                case BlockCodec.Oodle:
                    if (compressionType == CompressionType.OodleMr0k && Mr0kUtils.IsMr0k(data))
                    {
                        Logger.Verbose($"Block encrypted with mr0k, decrypting...");
                        data = Mr0kUtils.Decrypt(data, (Mr0k)Game);
                    }
                    break;
                case BlockCodec.Lz4:
                    if (Game.Type.IsHNACB1())
                    {
                        if (index == 0)
                        {
                            WmvUtils.Decrypt(data);
                        }
                        else
                        {
                            for (int j = 0; j < data.Length; j++)
                            {
                                data[j] ^= firstBlock[j % firstBlock.Length];
                            }
                        }
                    }
                    if (compressionType == CompressionType.Lz4Mr0k && Mr0kUtils.IsMr0k(data))
                    {
                        Logger.Verbose($"Block encrypted with mr0k, decrypting...");
                        data = Mr0kUtils.Decrypt(data, (Mr0k)Game);
                    }
                    if ((Game.IsUnityCN() || Game.Type.IsAzurPromiliaCBT2()) && ((int)blockInfo.flags & 0x100) != 0)
                    {
                        Logger.Verbose($"Decrypting block with UnityCN...");
                        UnityCN.DecryptBlock(buffer, (int)blockInfo.compressedSize, index);
                    }
                    if (Game.Type.IsNetEase() && index == 0)
                    {
                        NetEaseUtils.DecryptWithHeader(data);
                    }
                    DecryptFairGuard(data, index);
                    if (Game.Type.IsOPFP())
                    {
                        OPFPUtils.Decrypt(data, path);
                    }
                    break;
                case BlockCodec.Lz4Inv:
                case BlockCodec.Lz4Ak:
                    DecryptFairGuard(data, index);
                    break;
            }
            return data;
        }

        // Arknights Endfield CB1 / CB2 encrypt the first block when its start holds several 0xA6 bytes.
        private void DecryptFairGuard(Span<byte> data, int index)
        {
            if ((Game.Type.IsArknightsEndfieldCB1() || Game.Type.IsArknightsEndfieldCB2()) && index == 0 && data[..32].Count((byte)0xa6) > 5)
            {
                FairGuardUtils.Decrypt(data, Game.Type);
            }
        }

        private static void Decompress(BlockCodec codec, Span<byte> compressed, Span<byte> uncompressed)
        {
            int numWrite;
            switch (codec)
            {
                case BlockCodec.Oodle:
                    numWrite = OodleHelper.Decompress(compressed, uncompressed);
                    if (numWrite != uncompressed.Length)
                    {
                        Logger.Warning($"Oodle decompression error, write {numWrite} bytes but expected {uncompressed.Length} bytes");
                    }
                    return;
                case BlockCodec.Zstd:
                    // left zeroed so the next blocks keep their offsets
                    try
                    {
                        using var decompressor = new Decompressor();
                        numWrite = decompressor.Unwrap(compressed, uncompressed);
                        if (numWrite != uncompressed.Length)
                        {
                            throw new IOException($"Zstd decompression error, write {numWrite} bytes but expected {uncompressed.Length} bytes");
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Error("Zstd decompression error", e);
                        uncompressed.Clear();
                    }
                    return;
                default:
                    var lz4 = codec switch
                    {
                        BlockCodec.Lz4Inv => LZ4Inv.Instance,
                        BlockCodec.Lz4Ak => LZ4Ak.Instance,
                        BlockCodec.Lz4Lit => LZ4Lit.Instance,
                        _ => LZ4.Instance,
                    };
                    numWrite = lz4.Decompress(compressed, uncompressed);
                    if (numWrite != uncompressed.Length)
                    {
                        throw new IOException($"Lz4 decompression error, write {numWrite} bytes but expected {uncompressed.Length} bytes");
                    }
                    return;
            }
        }

        public int[] ParseVersion()
        {
            var versionSplit = Regex.Replace(m_Header.unityRevision, @"\D", ".").Split(new[] { "." }, StringSplitOptions.RemoveEmptyEntries);
            return versionSplit.Select(int.Parse).ToArray();
        }
    }
}
