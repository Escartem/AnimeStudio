using System.Collections;
using System.Collections.Generic;

namespace AnimeStudio
{
    // For long lists of references: 12 bytes each, the PPtrs are made when asked for.
    public sealed class PackedPPtrs<T> : IReadOnlyList<PPtr<T>> where T : Object
    {
        private readonly SerializedFile file;
        private readonly FileRef[] references;

        public PackedPPtrs(SerializedFile file, FileRef[] references)
        {
            this.file = file;
            this.references = references;
        }

        public int Count => references.Length;

        public PPtr<T> this[int index] => references[index].In<T>(file);

        public FileRef ReferenceAt(int index) => references[index];

        public IEnumerator<PPtr<T>> GetEnumerator()
        {
            foreach (var reference in references)
                yield return reference.In<T>(file);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
