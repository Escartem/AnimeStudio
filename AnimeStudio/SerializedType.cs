using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public class SerializedType
    {
        public int classID;
        public bool m_IsStrippedType;
        public short m_ScriptTypeIndex = -1;
        public TypeTree m_Type;
        public byte[] m_ScriptID; //Hash128
        public byte[] m_OldTypeHash; //Hash128
        public int[] m_TypeDependencies;
        public string m_KlassName;
        public string m_NameSpace;
        public string m_AsmName;

        internal bool SameAs(SerializedType other) => classID == other.classID && m_IsStrippedType == other.m_IsStrippedType
            && m_ScriptTypeIndex == other.m_ScriptTypeIndex && ReferenceEquals(m_Type, other.m_Type)
            && Same(m_ScriptID, other.m_ScriptID) && Same(m_OldTypeHash, other.m_OldTypeHash)
            && Same(m_TypeDependencies, other.m_TypeDependencies)
            && m_KlassName == other.m_KlassName && m_NameSpace == other.m_NameSpace && m_AsmName == other.m_AsmName;

        private static bool Same<T>(T[] a, T[] b) where T : IEquatable<T> => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);

        internal int ContentHash()
        {
            var hash = new HashCode();
            hash.Add(classID);
            hash.Add(m_ScriptTypeIndex);
            if (m_OldTypeHash != null)
                hash.AddBytes(m_OldTypeHash);
            if (m_ScriptID != null)
                hash.AddBytes(m_ScriptID);
            return hash.ToHashCode();
        }
        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append($"classID: {classID} | ");
            sb.Append($"IsStrippedType: {m_IsStrippedType} | ");
            sb.Append($"ScriptTypeIndex: {m_ScriptTypeIndex} | ");
            sb.Append($"KlassName: {m_KlassName} | ");
            sb.Append($"NameSpace: {m_NameSpace} | ");
            sb.Append($"AsmName: {m_AsmName}");
            return sb.ToString();
        }
    }

    internal sealed class SerializedTypeComparer : IEqualityComparer<SerializedType>
    {
        public static readonly SerializedTypeComparer Instance = new();

        public bool Equals(SerializedType x, SerializedType y) => ReferenceEquals(x, y) || (x != null && y != null && x.SameAs(y));

        public int GetHashCode(SerializedType obj) => obj.ContentHash();
    }

    public static class SerializedTypeExtensions
    {
        // Files without type info (Unity 4 players) match nothing.
        public static bool Match(this SerializedType type, params string[] hashes)
        {
            if (type?.m_OldTypeHash == null)
                return false;
            var hash = Convert.ToHexString(type.m_OldTypeHash);
            return hashes.Contains(hash);
        }
    }
}
