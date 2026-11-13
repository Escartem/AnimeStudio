using System;

namespace AnimeStudio
{
    public sealed class OPFPGame : GameHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.OPFP, "OPFP") { Hooks = this });

        public override FileReader TransformFile(FileReader reader, Game game) => FakeHeaderGame.ParseFakeHeader(reader);

        public override Span<byte> DecryptBlock(BundleFile bundle, in BundleBlock block, Span<byte> data)
        {
            if (block.Codec == BlockCodec.Lz4)
            {
                OPFPUtils.Decrypt(data, bundle.Path);
            }
            return data;
        }
    }
}
