using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using AnimeStudio.App;

namespace AnimeStudio.GUI.Avalonia.Collections
{
    // Read-only view of catalog rows through an index array. A new instance replaces the old one on every
    // filter or sort, so the grid gets a single reset instead of millions of change events.
    public sealed class IndexedRowList : IList, IReadOnlyList<AssetRow>, INotifyCollectionChanged
    {
        public static readonly IndexedRowList Empty = new(Array.Empty<AssetRow>(), Array.Empty<int>());

        private readonly IReadOnlyList<AssetRow> rows;
        private readonly int[] indices;

        public IndexedRowList(IReadOnlyList<AssetRow> rows, int[] indices)
        {
            this.rows = rows;
            this.indices = indices;
        }

        public int[] Indices => indices;

        public void AttachPositions()
        {
            for (var i = 0; i < indices.Length; i++)
                rows[indices[i]].ViewPosition = i;
        }

        public AssetRow this[int index] => rows[indices[index]];

        object IList.this[int index]
        {
            get => this[index];
            set => throw new NotSupportedException();
        }

        public int Count => indices.Length;
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        event NotifyCollectionChangedEventHandler INotifyCollectionChanged.CollectionChanged { add { } remove { } }

        public int IndexOf(object value)
        {
            if (value is not AssetRow row)
                return -1;
            var position = row.ViewPosition;
            return position >= 0 && position < indices.Length && ReferenceEquals(this[position], row) ? position : -1;
        }

        public bool Contains(object value) => IndexOf(value) >= 0;

        public IEnumerator<AssetRow> GetEnumerator()
        {
            for (var i = 0; i < indices.Length; i++)
                yield return rows[indices[i]];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void CopyTo(Array array, int index)
        {
            for (var i = 0; i < indices.Length; i++)
                array.SetValue(this[i], index + i);
        }

        public int Add(object value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public void Insert(int index, object value) => throw new NotSupportedException();
        public void Remove(object value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
    }
}
