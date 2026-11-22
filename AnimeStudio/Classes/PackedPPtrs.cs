using System.Collections;
using System.Collections.Generic;

namespace AnimeStudio
{
    // 4 bytes for an object of the same file
    public sealed class PackedPPtrs<T> : IReadOnlyList<PPtr<T>> where T : Object
    {
        private readonly SerializedFile file;
        private readonly int[] references;
        private readonly List<FileRef> others = new();

        public PackedPPtrs(SerializedFile file, int count)
        {
            this.file = file;
            references = new int[count];
        }

        internal void Set(int index, FileRef reference)
        {
            var own = reference.FileID == 0 ? file.IndexOf(reference.PathID) : -1;
            if (own < 0)
            {
                others.Add(reference);
                own = -others.Count;
            }
            references[index] = own;
        }

        internal void Seal() => others.TrimExcess();

        public int Count => references.Length;

        public PPtr<T> this[int index] => ReferenceAt(index).In<T>(file);

        public FileRef ReferenceAt(int index)
        {
            var reference = references[index];
            return reference >= 0 ? new FileRef(0, file.PathIDAt(reference)) : others[-reference - 1];
        }

        public IEnumerator<PPtr<T>> GetEnumerator()
        {
            for (int i = 0; i < references.Length; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
