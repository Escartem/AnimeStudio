using static AnimeStudio.CryptoHelper;

namespace AnimeStudio
{
    public sealed class TearsOfThemisGame : IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Mr0k(GameType.TOT, "Live", Mr0kExpansionKey, initVector: Mr0kInitVector, blockKey: Mr0kBlockKey, postKey: ToTKey) { Hooks = new MihoyoHooks(bundlesInBlocks: true), Family = "Tears of Themis" });
    }
}
