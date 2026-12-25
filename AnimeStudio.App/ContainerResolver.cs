using System.Collections.Generic;
using System.IO;

namespace AnimeStudio.App
{
    // what the row had before it got its path, Name is null when only the container changed
    public readonly record struct NamedRow(AssetRow Row, string Container, string Name);

    public static class ContainerResolver
    {
        public static int Update(AssetCatalog catalog, Game game)
        {
            Restore(catalog);
            var finder = ContainerNames.For(game)?.GetFinder();
            if (catalog.Rows.Count == 0 || finder == null)
                return 0;

            Logger.Info("Updating Containers...");
            var updated = Name(catalog, finder);
            Logger.Info("Updated !!");
            return updated;
        }

        public static void Restore(AssetCatalog catalog)
        {
            foreach (var (row, container, name) in catalog.Named)
            {
                row.Container = container;
                if (name != null)
                    row.Name = name;
            }
            catalog.Named = new List<NamedRow>();
        }

        private static int Name(AssetCatalog catalog, ContainerFinder finder)
        {
            var paths = new Dictionary<string, string>();
            string source = null;
            foreach (var asset in catalog.Rows)
            {
                if (asset.SourceFile == null || string.IsNullOrEmpty(asset.Container))
                    continue;
                if (asset.SourceFile.originalPath != source)
                {
                    source = asset.SourceFile.originalPath;
                    paths.Clear();
                }
                if (!paths.TryGetValue(asset.Container, out var path))
                    paths.Add(asset.Container, path = finder(asset.Container, source));
                if (string.IsNullOrEmpty(path))
                    continue;

                var isBinData = asset.Type == ClassIDType.MiHoYoBinData;
                catalog.Named.Add(new NamedRow(asset, asset.Container, isBinData ? asset.Name : null));
                asset.Container = path;
                if (isBinData)
                    asset.Name = Path.GetFileNameWithoutExtension(path);
            }
            return catalog.Named.Count;
        }
    }
}
