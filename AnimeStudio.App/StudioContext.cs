namespace AnimeStudio.App
{
    public sealed class StudioContext
    {
        public AssetsManager AssetsManager { get; }
        public AssemblyLoader AssemblyLoader { get; } = new AssemblyLoader();
        public Game Game { get; set; }

        public StudioContext(AssetsManager assetsManager = null)
        {
            AssetsManager = assetsManager ?? new AssetsManager();
        }

        public bool MissesFields(Object obj) =>
            obj is MonoBehaviour script && script.serializedType?.m_Type == null && !AssemblyLoader.Knows(script);

        public TypeTree TextTreeOf(Object obj)
        {
            var own = obj.serializedType?.m_Type;
            if (own != null)
                return own;
            return obj is MonoBehaviour script ? AssemblyLoader.TreeOf(script) : Layouts.TreeOf(obj.OpenReader());
        }

        public void ApplyUnityCNKey(string customKey = null)
        {
            if (Game is UnityCNGame unityCNGame)
            {
                if (unityCNGame.AsksForKey && customKey != null)
                    UnityCNManager.SetKey(new("UnityCN Custom Key", customKey));
                else
                    UnityCNManager.SetKey(unityCNGame.Key);
            }
        }
    }
}
