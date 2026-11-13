using System;

namespace AnimeStudio
{
    // the start of the blocks info is XORed with its second byte
    public sealed class PerpetualNoveltyGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.PerpetualNovelty, "Perpetual Novelty") { Hooks = this });

        public override Span<byte> DecryptBlocksInfo(BundleFile bundle, Span<byte> data, CompressionType type)
        {
            var key = data[1];
            for (int j = 0; j < Math.Min(0x32, data.Length); j++)
            {
                data[j] ^= key;
            }
            return data;
        }
    }
}
