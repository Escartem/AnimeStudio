namespace AnimeStudio.App
{
    public interface IPluginPreview
    {
        // called for every selected asset, don't read them here
        bool CanPreview(AssetRow asset);

        // on a worker thread, null for the built-in preview
        PluginPreview Read(AssetRow row, Object asset, StudioContext context);
    }

    public abstract record PluginPreview
    {
        public string Info { get; init; }
    }

    // json, xml, yaml, hlsl, csharp or lua, null for plain text
    public sealed record PluginText(string Text, string Language = null) : PluginPreview;

    // BGRA from the top
    public sealed record PluginImage(byte[] Pixels, int Width, int Height) : PluginPreview;

    // wav, ogg, mp3 or fsb
    public sealed record PluginAudio(byte[] Data) : PluginPreview;
}
