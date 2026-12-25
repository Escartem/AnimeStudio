using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace AssetIndex
{
    // one index for each version of the game
    public sealed class GenshinSource : IndexSource
    {
        private sealed record IndexEntry(string MappedPath, string[] MappedParts, string Version, double Coverage);

        public override string Title => "Genshin Impact";
        public override string[] Games { get; } = { "GI", "GI_CB2", "GI_CB3", "GI_CB3Pre" };
        public override string About => $"Genshin Impact files only have the hashes of the asset paths. An asset index from {Repository.Name} gives the Container column the paths of one version of the game.";
        public override Repository Repository { get; } = new("14eyes/gi-asset-indexes", "master");
        public override string Folder => string.Empty;

        public override async Task<List<RemoteVersion>> GetVersionsAsync(Repository repository)
        {
            var entries = JsonConvert.DeserializeObject<List<IndexEntry>>(await repository.GetTextAsync("version-index.json"));
            return entries
                // it becomes a file name
                .Where(x => !string.IsNullOrEmpty(x.Version) && x.Version.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                .Select(x => new RemoteVersion(x.Version, x.Coverage, x.MappedParts is { Length: > 0 } ? x.MappedParts : new[] { x.MappedPath }))
                .DistinctBy(x => x.Version)
                .Reverse()
                .ToList();
        }

        public override AssetPaths CreatePaths() => new GenshinPaths();

        // The containers in the game files are hashes written as signed numbers, the files are named after their bundle.
        public override string Find(IndexFile index, string container, string sourcePath)
        {
            if (!int.TryParse(container, out var hash) || !uint.TryParse(Path.GetFileNameWithoutExtension(sourcePath.AsSpan()), out var bundle))
                return null;
            return index.Find(GenshinPaths.KeyOf(bundle, unchecked((uint)hash)));
        }
    }

    // {"SubAssets": {"<asset>": [{"Name": "<path>", "PathHashLast": <hash>}]}, "Assets": {"<asset>": {"Id": <bundle>}}}
    public sealed class GenshinPaths : AssetPaths
    {
        private readonly List<(byte[] Path, int Asset, uint Hash)> paths = new();
        private readonly Dictionary<int, uint> bundles = new();
        private string section;
        private string field;
        private int asset;
        private byte[] path;
        private uint hash;

        public static ulong KeyOf(uint bundle, uint hash) => (ulong)bundle << 32 | hash;

        // some have no bundle in the last versions, nothing can ask for them
        protected override List<(byte[] Path, ulong Key)> Collect() =>
            paths.Where(x => bundles.ContainsKey(x.Asset)).Select(x => (x.Path, KeyOf(bundles[x.Asset], x.Hash))).ToList();

        protected override void Read(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
                ReadName(ref reader);
            else if (section == "SubAssets")
                ReadSubAsset(ref reader);
            else if (section == "Assets" && field == "Id" && reader.TokenType == JsonTokenType.Number)
                bundles[asset] = reader.GetUInt32();
        }

        private void ReadName(ref Utf8JsonReader reader)
        {
            if (reader.CurrentDepth == 1)
                section = reader.GetString();
            else if (section is not ("SubAssets" or "Assets"))
                return;
            else if (reader.CurrentDepth == 2)
                asset = int.Parse(reader.GetString());
            else
                field = reader.ValueTextEquals("Name"u8) ? "Name" : reader.ValueTextEquals("PathHashLast"u8) ? "PathHashLast" : reader.ValueTextEquals("Id"u8) ? "Id" : null;
        }

        private void ReadSubAsset(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.String && field == "Name")
                path = Encoding.UTF8.GetBytes(reader.GetString());
            else if (reader.TokenType == JsonTokenType.Number && field == "PathHashLast")
                hash = reader.GetUInt32();
            else if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 3)
            {
                if (path is { Length: > 0 })
                    paths.Add((path, asset, hash));
                path = null;
                hash = 0;
            }
        }
    }
}
