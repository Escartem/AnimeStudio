using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;

namespace AnimeStudio.GUI.Avalonia.Collections
{
    // one change event per range
    public sealed class RangeCollection<T> : IList<T>, IList, IReadOnlyList<T>, INotifyCollectionChanged
    {
        private readonly List<T> items = new();

        public event NotifyCollectionChangedEventHandler CollectionChanged;

        public T this[int index]
        {
            get => items[index];
            set => throw new NotSupportedException();
        }

        object IList.this[int index]
        {
            get => items[index];
            set => throw new NotSupportedException();
        }

        public int Count => items.Count;
        public bool IsReadOnly => false;
        public bool IsFixedSize => false;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public void Reset(IEnumerable<T> values)
        {
            items.Clear();
            items.AddRange(values);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }

        public void InsertRange(int index, IList<T> values)
        {
            if (values.Count == 0)
                return;
            items.InsertRange(index, values);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, (IList)values, index));
        }

        public void RemoveRange(int index, int count)
        {
            if (count == 0)
                return;
            var removed = items.GetRange(index, count);
            items.RemoveRange(index, count);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
        }

        public int IndexOf(T item) => items.IndexOf(item);
        public int IndexOf(object value) => value is T item ? items.IndexOf(item) : -1;
        public bool Contains(T item) => items.Contains(item);
        public bool Contains(object value) => value is T item && items.Contains(item);
        public void CopyTo(T[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);
        public void CopyTo(Array array, int index) => ((ICollection)items).CopyTo(array, index);
        public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();

        public void Add(T item) => InsertRange(items.Count, new[] { item });
        int IList.Add(object value) { Add((T)value); return items.Count - 1; }
        public void Insert(int index, T item) => InsertRange(index, new[] { item });
        void IList.Insert(int index, object value) => Insert(index, (T)value);
        public bool Remove(T item)
        {
            var index = items.IndexOf(item);
            if (index < 0)
                return false;
            RemoveRange(index, 1);
            return true;
        }
        void IList.Remove(object value) { if (value is T item) Remove(item); }
        public void RemoveAt(int index) => RemoveRange(index, 1);
        public void Clear() => Reset(Array.Empty<T>());
    }
}
