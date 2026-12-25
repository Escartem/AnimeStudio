using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AssetIndex
{
    // one index for all versions of the game, its file is replaced when more paths are known
    public sealed class ZenlessSource : IndexSource
    {
        private const string FileName = "Z3-AssetIndex-Eleiyas.json";
        private const string Version = "Latest";

        public override string Title => "Zenless Zone Zero";
        public override string[] Games { get; } = { "ZZZ" };
        public override string About => $"Zenless Zone Zero files only have the hashes of the asset paths. The asset index from {Repository.Name} gives the Container column the paths that are known.";
        public override Repository Repository { get; } = new("Eleiyas/Z3-Asset-Index", "main");
        public override string Folder => "Zenless";
        public override (string File, string Version)? OldFile => (FileName, Version);

        public override Task<List<RemoteVersion>> GetVersionsAsync(Repository repository) =>
            Task.FromResult(new List<RemoteVersion> { new(Version, null, new[] { FileName }) });

        public override AssetPaths CreatePaths() => new ZenlessPaths();

        // the containers are the xxHash64 of the path in lower case
        public override string Find(IndexFile index, string container, string sourcePath) =>
            ulong.TryParse(container, out var hash) ? index.Find(hash) : null;
    }

    // {"<hash>": "<path>"}
    public sealed class ZenlessPaths : AssetPaths
    {
        private readonly List<(byte[] Path, ulong Key)> paths = new();
        private ulong hash;

        protected override List<(byte[] Path, ulong Key)> Collect() => paths;

        protected override void Read(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
                hash = ulong.Parse(reader.GetString());
            else if (reader.TokenType == JsonTokenType.String && reader.CurrentDepth == 1)
                paths.Add((Encoding.UTF8.GetBytes(reader.GetString()), hash));
        }
    }
}
