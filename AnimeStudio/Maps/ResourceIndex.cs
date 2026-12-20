using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    public static class ResourceIndex
    {
        private static Dictionary<uint, Dictionary<uint, string>> BundleMap = new Dictionary<uint, Dictionary<uint, string>>();
        public static void FromFile(string path)
        {
            Logger.Info("Parsing....");
            Clear();
            try
            {
                // not kept, the last versions take a lot of memory
                var index = new AssetIndex();
                using var reader = File.OpenText(path);
                JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }).Populate(reader, index);
                BuildBundleMap(index);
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
        private static void BuildBundleMap(AssetIndex index)
        {
            foreach(var asset in index.Assets)
            {
                if (!BundleMap.ContainsKey(asset.Value.Id))
                {
                    BundleMap[asset.Value.Id] = new Dictionary<uint, string>();
                }
                if (index.SubAssets.TryGetValue(asset.Key, out var subAssets))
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
