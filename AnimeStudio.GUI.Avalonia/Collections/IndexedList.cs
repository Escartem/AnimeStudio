using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;

namespace AnimeStudio.GUI.Avalonia.Collections
{
    // replaced on every filter or sort, so the grid gets one reset instead of millions of change events
    public class IndexedList<T> : IList, IReadOnlyList<T>, INotifyCollectionChanged where T : class
    {
        private readonly IReadOnlyList<T> source;
        private readonly int[] indices;
        private readonly IReadOnlyDictionary<T, int> sourcePositions;
        private readonly int[] viewPositions;
        private Dictionary<T, int> positions;

        public IndexedList(IReadOnlyList<T> source, int[] indices)
        {
            this.source = source;
            this.indices = indices;
        }

        public IndexedList(IReadOnlyList<T> source, int[] indices, IReadOnlyDictionary<T, int> sourcePositions) : this(source, indices)
        {
            this.sourcePositions = sourcePositions;
            viewPositions = new int[source.Count];
            Array.Fill(viewPositions, -1);
            for (var i = 0; i < indices.Length; i++)
                viewPositions[indices[i]] = i;
        }

        public int[] Indices => indices;
        public IReadOnlyList<T> Source => source;

        public T this[int index] => source[indices[index]];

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

        // only the selection needs it
        public virtual int IndexOf(object value)
        {
            if (value is not T item)
                return -1;
            if (sourcePositions != null)
                return sourcePositions.TryGetValue(item, out var sourceIndex) ? viewPositions[sourceIndex] : -1;
            if (positions == null)
            {
                positions = new Dictionary<T, int>(indices.Length, ReferenceEqualityComparer.Instance);
                for (var i = 0; i < indices.Length; i++)
                    positions.TryAdd(this[i], i);
            }
            return positions.TryGetValue(item, out var position) ? position : -1;
        }

        public bool Contains(object value) => IndexOf(value) >= 0;

        public IEnumerator<T> GetEnumerator()
        {
            for (var i = 0; i < indices.Length; i++)
                yield return source[indices[i]];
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
