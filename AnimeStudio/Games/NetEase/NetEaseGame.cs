using System;

namespace AnimeStudio
{
    public sealed class NetEaseGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.NetEase, "Net Ease") { Hooks = this });

        public override Span<byte> DecryptBlock(BundleFile bundle, in BundleBlock block, Span<byte> data)
        {
            if (block.Index == 0)
            {
                if (block.Codec == null)
                {
                    NetEaseUtils.DecryptWithoutHeader(data);
                }
                else if (block.Codec == BlockCodec.Lz4)
                {
                    NetEaseUtils.DecryptWithHeader(data);
                }
            }
            return data;
        }
    }
}
