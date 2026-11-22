using System;
using System.Collections.Generic;

namespace AnimeStudio
{
    public class AssetFilterDataItem
    {
        public string Source { get; set; }
        public ClassIDType Type { get; set; }
        public string Name { get; set; }
        public long PathID { get; set; }
        public long Offset { get; set; } = -1;
    }

    public class AssetFilterData
    {
        public List<AssetFilterDataItem> Items { get; set; }
    }

    public class AssetFilterDataItemEqualityComparer : IEqualityComparer<AssetFilterDataItem>
    {
        public bool Equals(AssetFilterDataItem d1, AssetFilterDataItem d2)
        {
            if (ReferenceEquals(d1, d2))
                return true;

            if (d2 is null || d1 is null)
                return false;

            return d1.Type == d2.Type && d1.PathID == d2.PathID && d1.Name.Equals(d2.Name, StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode(AssetFilterDataItem d) => HashCode.Combine(d.Name, d.PathID, d.Type);
    }
}
