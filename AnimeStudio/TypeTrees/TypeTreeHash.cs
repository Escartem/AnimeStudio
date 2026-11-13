using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace AnimeStudio
{
    // MD4 over the type, name, size, flags, version and alignment of every node, AudioMixer controllers don't match
    public static class TypeTreeHash
    {
        public static byte[] Compute(TypeTree tree) => Compute(tree.m_Nodes);

        public static byte[] Compute(IReadOnlyList<TypeTreeNode> nodes)
        {
            var md4 = new Md4();
            Span<byte> number = stackalloc byte[4];
            foreach (var node in nodes)
            {
                md4.Append(Encoding.UTF8.GetBytes(node.m_Type));
                md4.Append(Encoding.UTF8.GetBytes(node.m_Name));
                BinaryPrimitives.WriteInt32LittleEndian(number, node.m_ByteSize);
                md4.Append(number);
                BinaryPrimitives.WriteInt32LittleEndian(number, node.m_TypeFlags);
                md4.Append(number);
                BinaryPrimitives.WriteInt32LittleEndian(number, node.m_Version);
                md4.Append(number);
                BinaryPrimitives.WriteInt32LittleEndian(number, node.m_MetaFlag & LayoutPlan.AlignFlag);
                md4.Append(number);
            }
            return md4.Finish();
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TypeTree, byte[]> cache = new();

        public static byte[] Of(TypeTree tree) => cache.GetValue(tree, static t => Compute(t.m_Nodes));

        public static bool Matches(TypeTree tree, byte[] hash) => hash != null && Of(tree).AsSpan().SequenceEqual(hash);

        // RFC 1320
        private sealed class Md4
        {
            private uint a = 0x67452301, b = 0xEFCDAB89, c = 0x98BADCFE, d = 0x10325476;
            private readonly byte[] block = new byte[64];
            private int filled;
            private long length;
            private readonly uint[] x = new uint[16];

            public void Append(ReadOnlySpan<byte> data)
            {
                length += data.Length;
                while (data.Length > 0)
                {
                    var take = Math.Min(64 - filled, data.Length);
                    data[..take].CopyTo(block.AsSpan(filled));
                    filled += take;
                    data = data[take..];
                    if (filled == 64)
                    {
                        Transform();
                        filled = 0;
                    }
                }
            }

            public byte[] Finish()
            {
                var bits = length * 8;
                Span<byte> pad = stackalloc byte[72];
                pad.Clear();
                pad[0] = 0x80;
                var padLength = (filled < 56 ? 56 : 120) - filled;
                Append(pad[..padLength]);
                Span<byte> size = stackalloc byte[8];
                BinaryPrimitives.WriteInt64LittleEndian(size, bits);
                Append(size);
                var result = new byte[16];
                BinaryPrimitives.WriteUInt32LittleEndian(result, a);
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), b);
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), c);
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), d);
                return result;
            }

            private static uint F(uint x, uint y, uint z) => (x & y) | (~x & z);
            private static uint G(uint x, uint y, uint z) => (x & y) | (x & z) | (y & z);
            private static uint H(uint x, uint y, uint z) => x ^ y ^ z;
            private static uint Rol(uint v, int s) => (v << s) | (v >> (32 - s));

            private void Transform()
            {
                for (int i = 0; i < 16; i++)
                    x[i] = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(i * 4));
                uint aa = a, bb = b, cc = c, dd = d;
                foreach (var i in stackalloc[] { 0, 4, 8, 12 })
                {
                    a = Rol(a + F(b, c, d) + x[i], 3); d = Rol(d + F(a, b, c) + x[i + 1], 7);
                    c = Rol(c + F(d, a, b) + x[i + 2], 11); b = Rol(b + F(c, d, a) + x[i + 3], 19);
                }
                foreach (var i in stackalloc[] { 0, 1, 2, 3 })
                {
                    a = Rol(a + G(b, c, d) + x[i] + 0x5A827999, 3); d = Rol(d + G(a, b, c) + x[i + 4] + 0x5A827999, 5);
                    c = Rol(c + G(d, a, b) + x[i + 8] + 0x5A827999, 9); b = Rol(b + G(c, d, a) + x[i + 12] + 0x5A827999, 13);
                }
                foreach (var i in stackalloc[] { 0, 2, 1, 3 })
                {
                    a = Rol(a + H(b, c, d) + x[i] + 0x6ED9EBA1, 3); d = Rol(d + H(a, b, c) + x[i + 8] + 0x6ED9EBA1, 9);
                    c = Rol(c + H(d, a, b) + x[i + 4] + 0x6ED9EBA1, 11); b = Rol(b + H(c, d, a) + x[i + 12] + 0x6ED9EBA1, 15);
                }
                a += aa; b += bb; c += cc; d += dd;
            }
        }
    }
}
