using System;
using System.Collections.Generic;
using System.Threading;

namespace AnimeStudio
{
    public static class ResourceMap
    {
        private static AssetMap Instance = Empty();

        private static AssetMap Empty() => new() { Game = GameManager.Default.Name, AssetEntries = new List<AssetEntry>() };

        public static List<AssetEntry> GetEntries() => Instance.AssetEntries;
        public static string GetGame() => Instance.Game;

        public static bool FromFile(string path, CancellationToken token = default)
        {
            Logger.Info("Parsing....");
            try
            {
                Instance = AssetMapReader.Read(path, token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Logger.Error($"The asset map {path} was not loaded", e);
                return false;
            }
            Logger.Info($"Loaded {Instance.AssetEntries.Count} entries !!");
            return true;
        }

        public static void Clear() => Instance = Empty();
    }
}
