using System;
using System.IO;

namespace AnimeStudio
{
    public class GameHooks
    {
        public static readonly GameHooks Unity = new();

        public virtual FileReader TransformFile(FileReader reader, Game game) => reader;

        // loaded as a block file when the first archive doesn't span the file
        public virtual bool MayHoldManyArchives(FileReader reader) => false;

        public virtual bool IsBlockFile(FileReader reader) => false;

        public virtual bool UsesManualOffsets => false;

        public virtual bool ReadBundleHeader(FileReader reader, BundleFile.Header header) => false;

        public virtual bool IsDisguisedUnityFS(string signature) => false;

        public virtual bool ReadArchiveHeader(FileReader reader, BundleFile.Header header) => false;

        // skips a byte after signatures other than UnityFS and aligns to 16 bytes from version 7
        public virtual bool PadsArchiveHeader => true;

        public virtual void FixArchiveHeader(BundleFile.Header header) { }

        public virtual void OpenArchive(BundleFile bundle, FileReader reader) { }

        // only for the LZ4 types
        public virtual Span<byte> DecryptBlocksInfo(BundleFile bundle, Span<byte> data, CompressionType type) => data;

        public virtual BlockCodec GetCodec(CompressionType type) => type switch
        {
            CompressionType.OodleHSR or CompressionType.OodleMr0k => BlockCodec.Oodle,
            CompressionType.Lz4 or CompressionType.Lz4HC => BlockCodec.Lz4,
            CompressionType.Zstd => BlockCodec.Zstd,
            _ => throw new IOException($"Unsupported compression type {type}"),
        };

        // can return a slice of data, LZMA blocks (block.Codec null) have to be decrypted in place
        public virtual Span<byte> DecryptBlock(BundleFile bundle, in BundleBlock block, Span<byte> data) => data;

        // false when the crypto keeps shared state
        public virtual bool ParallelBlockDecode => true;

        public virtual BuildTarget? DefaultTargetPlatform => null;

        public virtual int ReadClassID(int classID, SerializedFileHeader header) => classID;

        public virtual string StrippedUnityVersion => null;

        public bool LoadsFilesInParallel { get; init; }

        public bool KeepsScenes { get; init; }

        public virtual string[] OrderFiles(string[] files) => files;

        public virtual bool LoadFile(AssetsManager manager, string path) => false;

        public virtual string ResolveUnityVersion(AssetsManager manager, string path) => null;

        public virtual bool PinsUnityVersion => false;

        public virtual AssetProcessor CreateAssetProcessor(AssetsManager manager) => null;

        // a saved session can't be restored when it does
        public bool ChangesAssetsOnLoad { get; init; }

        // number of files written, null to extract it as usual
        public virtual int? ExtractFile(string path, string outputDirectory) => null;

        // containers are numbers, resolved with an asset index
        public bool UsesAssetIndex { get; init; }

        // containers are hashes, resolved with the z3 path list
        public bool UsesHashedContainers { get; init; }

        public AclFormat AclFormat { get; init; }

        public bool StoresRawShaderBlobs { get; init; }

        // Depends on the shader's type hash.
        public bool MayHaveUpdatedGpuPrograms { get; init; }

        public virtual bool HasLooseAssets => false;

        public virtual LooseAssetKind GetLooseAssetKind(string path) => LooseAssetKind.None;

        public virtual string ReadLooseText(string path) => throw new NotSupportedException();

        // not flipped yet
        public virtual (byte[] Pixels, int Width, int Height, string Format) ReadLooseTexture(string path) => throw new NotSupportedException();

        public virtual string ExportLooseTexture(string path, string outputPath) => null;
    }

    public enum LooseAssetKind { None, Texture, Text }

    public enum AclFormat { Default, StarRail, Zenless }

    public abstract class AssetProcessor
    {
        public virtual bool Begin() => true;

        public virtual void OnGameObject(GameObject gameObject) { }

        public virtual void End() { }
    }

    // compression 5 is Lz4Mr0k, Lz4Inv, Zstd or Lz4Lit5 depending on the game
    public enum BlockCodec { Lz4, Lz4Inv, Lz4Ak, Lz4Lit, Zstd, Oodle }

    public readonly struct BundleBlock
    {
        public readonly int Index;
        public readonly CompressionType Type;
        public readonly BlockCodec? Codec;
        public readonly BundleFile.StorageBlock Info;
        public readonly byte[] Buffer;

        public BundleBlock(int index, CompressionType type, BlockCodec? codec, BundleFile.StorageBlock info, byte[] buffer)
        {
            Index = index;
            Type = type;
            Codec = codec;
            Info = info;
            Buffer = buffer;
        }
    }
}
