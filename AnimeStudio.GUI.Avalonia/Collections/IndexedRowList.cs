using System;
using System.Collections.Generic;
using AnimeStudio.App;

namespace AnimeStudio.GUI.Avalonia.Collections
{
    // rows know their position, so lookups don't need a map of millions of rows
    public sealed class IndexedRowList : IndexedList<AssetRow>
    {
        public static readonly IndexedRowList Empty = new(Array.Empty<AssetRow>(), Array.Empty<int>());

        public IndexedRowList(IReadOnlyList<AssetRow> rows, int[] indices) : base(rows, indices)
        {
        }

        public void AttachPositions()
        {
            for (var i = 0; i < Count; i++)
                this[i].ViewPosition = i;
        }

        public override int IndexOf(object value)
        {
            if (value is not AssetRow row)
                return -1;
            var position = row.ViewPosition;
            return position >= 0 && position < Count && ReferenceEquals(this[position], row) ? position : -1;
        }
    }
}
