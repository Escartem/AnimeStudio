using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace AnimeStudio.App
{
    public sealed class StudioContext
    {
        public const string Z3AssetIndexFile = "Z3-AssetIndex-Eleiyas.json";

        public AssetsManager AssetsManager { get; }
        public AssemblyLoader AssemblyLoader { get; } = new AssemblyLoader();
        public Game Game { get; set; }
        public Dictionary<ulong, string> Z3Paths { get; private set; } = new Dictionary<ulong, string>();

        public StudioContext(AssetsManager assetsManager = null)
        {
            AssetsManager = assetsManager ?? new AssetsManager();
        }

        // https://github.com/Eleiyas/Z3-Asset-Map
        public void LoadZ3Paths()
        {
            var path = AppPaths.FindMapFile(Z3AssetIndexFile);
            Z3Paths = new Dictionary<ulong, string>();
            if (!File.Exists(path))
                return;
            try
            {
                Z3Paths = JsonConvert.DeserializeObject<Dictionary<ulong, string>>(File.ReadAllText(path)) ?? Z3Paths;
            }
            catch (JsonException e)
            {
                Logger.Warning($"{path} can't be read, its container paths aren't used: {e.Message}");
            }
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
