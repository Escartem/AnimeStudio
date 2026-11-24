using System.IO;
using System.Text;
using AnimeStudio;
using AnimeStudio.App;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ExamplePlugin
{
    // Shows and exports the text assets that hold JSON with indentation, the others stay as they are.
    public sealed class JsonText : IPluginExporter, IPluginPreview
    {
        public bool CanExport(AssetRow asset) => asset.Type == ClassIDType.TextAsset;
        public bool CanPreview(AssetRow asset) => asset.Type == ClassIDType.TextAsset;

        public bool Export(PluginExport export)
        {
            var text = (TextAsset)export.Asset;
            return Format(text) is { } json ? export.Write(".json", json) : export.Write(ExtensionOf(export.Row), text.m_Script);
        }

        private static string ExtensionOf(AssetRow row) => Path.GetExtension(row.Container) is { Length: > 0 } extension ? extension : ".txt";

        public PluginPreview Read(AssetRow row, Object asset, StudioContext context) =>
            asset is TextAsset text && Format(text) is { } json ? new PluginText(json, "json") : null;

        private static string Format(TextAsset text)
        {
            if (text.m_Script.Length == 0 || text.m_Script[0] is not ((byte)'{' or (byte)'['))
                return null;
            try
            {
                // dates and long numbers are kept as they are written
                using var reader = new JsonTextReader(new StringReader(Encoding.UTF8.GetString(text.m_Script))) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Decimal };
                var json = JToken.ReadFrom(reader);
                return reader.Read() ? null : json.ToString(Formatting.Indented);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
