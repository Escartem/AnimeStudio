using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    public static class ResourceIndex
    {
        private static AssetIndex Instance = new();
        private static Dictionary<uint, Dictionary<uint, string>> BundleMap = new Dictionary<uint, Dictionary<uint, string>>();
        public static void FromFile(string path)
        {
            Logger.Info("Parsing....");
            Clear();
            try
            {
                using var reader = File.OpenText(path);
                JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }).Populate(reader, Instance);
                BuildBundleMap();
            }
            catch
            {
                Clear();
                throw;
            }
            if (BundleMap.Count == 0)
                throw new InvalidDataException($"{Path.GetFileName(path)} isn't an asset index");
            Logger.Info("Loaded !!");
        }
        private static void BuildBundleMap()
        {
            foreach(var asset in Instance.Assets)
            {
                if (!BundleMap.ContainsKey(asset.Value.Id))
                {
                    BundleMap[asset.Value.Id] = new Dictionary<uint, string>();
                }
                if (Instance.SubAssets.TryGetValue(asset.Key, out var subAssets))
                {
                    foreach(var subAsset in subAssets)
                    {
                        BundleMap[asset.Value.Id].Add(subAsset.PathHashLast, subAsset.Name);
                    }
                }
            }
        }
        public static void Clear()
        {
            Instance.Types.Clear();
            Instance.SubAssets.Clear();
            Instance.Dependencies.Clear();
            Instance.PreloadBlocks.Clear();
            Instance.PreloadShaderBlocks.Clear();
            Instance.Assets.Clear();
            Instance.SortList.Clear();
            BundleMap.Clear();
        }
        public static string GetContainer(uint id, uint last)
        {
            if (BundleMap.TryGetValue(id, out var bundles))
            {
                if (bundles.TryGetValue(last, out var container))
                {
                    return container;
                }
            }

            return string.Empty;
        }
    }
}
