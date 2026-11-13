namespace AnimeStudio
{
    // the encryption flag always means UnityCN here
    public sealed class AzurPromiliaGame : UnityCNHooks, IGameModule
    {
        public void Register(GameRegistry registry) => registry.Add(new Game(GameType.AzurPromiliaCBT2, "Azur Promilia CBT2") { Hooks = this });

        public override bool MayHoldManyArchives(FileReader reader) => true;

        public override string StrippedUnityVersion => "2022.3.62f3";

        public override void OpenArchive(BundleFile bundle, FileReader reader)
        {
            UnityCN.SetKey("7a346c32336268352333356826333231");
            if ((bundle.m_Header.flags & ArchiveFlags.UnityCNEncryption) != 0)
            {
                bundle.CryptoState = new UnityCN(reader);
                return;
            }
            ReadUnityCN(bundle, reader);
        }
    }
}
