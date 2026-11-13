using static AnimeStudio.CryptoHelper;

namespace AnimeStudio
{
    public sealed class StarRailGame : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("hkrpg.layout");
            registry.AddLayout("hkrpg.dumps.layout");
            registry.AddFormat(new EncrFormat());
            registry.Add(new Mr0k(GameType.SR, "Live", Mr0kExpansionKey, initVector: Mr0kInitVector, blockKey: Mr0kBlockKey) { Hooks = new StarRailHooks(bundlesInBlocks: true) { LoadsFilesInParallel = true }, Family = "Honkai: Star Rail" });
            registry.Add(new Mr0k(GameType.SR_CB2, "CBT 2", Mr0kExpansionKey, initVector: Mr0kInitVector, blockKey: Mr0kBlockKey) { Hooks = new StarRailHooks(bundlesInBlocks: false), Family = "Honkai: Star Rail" });
        }

        private sealed class StarRailHooks : MihoyoHooks
        {
            public StarRailHooks(bool bundlesInBlocks) : base(bundlesInBlocks) => AclFormat = AclFormat.StarRail;

            public override bool PadsArchiveHeader => false;
        }
    }
}
