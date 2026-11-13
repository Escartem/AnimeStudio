using static AnimeStudio.CryptoHelper;

namespace AnimeStudio
{
    public sealed class ZenlessZoneZeroGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("nap.layout");
            registry.AddLayout("nap.dumps.layout");
            registry.AddFormat(new MhyFormat());
            registry.Add(new Mhy(GameType.ZZZ, "Live", GIMhyShiftRow, GIMhyKey, GIMhyMul, null, GISBox, null, 0uL) { Hooks = new ZenlessHooks(blockFiles: true) { KeepsScenes = true, LoadsFilesInParallel = true, AclFormat = AclFormat.Zenless, UsesHashedContainers = true }, Family = "Zenless Zone Zero" });
            registry.Add(new Mr0k(GameType.ZZZ_CB1, "CBT 1", Mr0kExpansionKey, initVector: Mr0kInitVector, blockKey: Mr0kBlockKey) { Hooks = new ZenlessHooks(blockFiles: false) { KeepsScenes = true }, Family = "Zenless Zone Zero" });
            registry.Add(new Mhy(GameType.ZZZ_CB2, "CBT 2", GIMhyShiftRow, GIMhyKey, GIMhyMul, null, GISBox, null, 0uL) { Hooks = new ZenlessHooks(blockFiles: true) { KeepsScenes = true }, Family = "Zenless Zone Zero" });
        }

        private sealed class ZenlessHooks : MihoyoHooks
        {
            private readonly bool blockFiles;

            public ZenlessHooks(bool blockFiles) : base(bundlesInBlocks: blockFiles)
            {
                this.blockFiles = blockFiles;
                ChangesAssetsOnLoad = true;
            }

            public override bool IsBlockFile(FileReader reader) => blockFiles && reader.FileType == FileType.MhyFile;

            public override AssetProcessor CreateAssetProcessor(AssetsManager manager) => new ZenlessAssetProcessor(manager);
        }
    }
}
