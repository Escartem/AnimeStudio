using System;

namespace AnimeStudio
{
    // first block is Wmv encrypted, the others are XORed with the first one once decompressed
    public sealed class HonkaiNexusAnimaGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry)
        {
            registry.AddLayout("hna.layout");
            registry.AddLayout("hna.dumps.layout");
            registry.Add(new Game(GameType.HNA_CB1, "CBT 1", GameCategory.Hoyo) { Hooks = this, Family = "Nexus Anima" });
        }

        public override Span<byte> DecryptBlock(BundleFile bundle, in BundleBlock block, Span<byte> data)
        {
            if (block.Codec == null)
            {
                return data;
            }
            var firstBlock = block.Index > 0 ? bundle.DecodedBlock(0) : null;
            if (block.Codec == BlockCodec.Lz4)
            {
                if (block.Index == 0)
                {
                    WmvUtils.Decrypt(data);
                }
                else
                {
                    for (int j = 0; j < data.Length; j++)
                    {
                        data[j] ^= firstBlock[j % firstBlock.Length];
                    }
                }
            }
            return data;
        }
    }
}
