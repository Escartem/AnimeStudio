using System;
using System.Collections.Generic;
using K4os.Hash.xxHash;

namespace AnimeStudio
{
    public class TypeTree
    {
        public List<TypeTreeNode> m_Nodes;
        public byte[] m_StringBuffer;

        public virtual TypeTree FindReference(SerializedFile file, string name, string ns, string assembly) => file.FindRefType(name, ns, assembly);
    }

    public readonly struct TypeTreeKey : IEquatable<TypeTreeKey>
    {
        public readonly byte[] Blob;
        public readonly EndianType Endian;
        public readonly bool HasRefTypeHash;
        private readonly ulong hash;

        public TypeTreeKey(byte[] blob, EndianType endian, bool hasRefTypeHash)
        {
            Blob = blob;
            Endian = endian;
            HasRefTypeHash = hasRefTypeHash;
            hash = XXH64.DigestOf(blob);
        }

        public bool Equals(TypeTreeKey other) => hash == other.hash && Endian == other.Endian && HasRefTypeHash == other.HasRefTypeHash
            && Blob.AsSpan().SequenceEqual(other.Blob);

        public override bool Equals(object obj) => obj is TypeTreeKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(hash, Endian, HasRefTypeHash);
    }
}
