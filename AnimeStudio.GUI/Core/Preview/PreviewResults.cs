namespace AnimeStudio.GUI.Core.Preview
{
    public abstract record PreviewResult
    {
        public string InfoText { get; init; }
        public string Status { get; init; }
        public bool MissesFields { get; init; }

        // approximate size, for the cache
        public virtual long Cost => 256;
    }

    public sealed record NoPreview : PreviewResult;

    public sealed record TextPreview(string Text, string Language = null) : PreviewResult
    {
        public override long Cost => 64 + (Text?.Length ?? 0) * 2L;
    }

    // top-down BGRA32, before the channel toggles
    public sealed record TexturePreview(byte[] Pixels, int Width, int Height, bool ShowChannels) : PreviewResult
    {
        public override long Cost => 64 + Pixels.Length;
    }

    public sealed record FontPreview(byte[] Data) : PreviewResult
    {
        public override long Cost => 64 + Data.Length;
    }

    public sealed record AudioPreview(byte[] Data, string Name) : PreviewResult
    {
        public override long Cost => 64 + Data.Length;
    }

    public sealed record MeshPreview(MeshData Mesh) : PreviewResult
    {
        public override long Cost => Mesh.Cost;
    }
}
