using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace AnimeStudio.LayoutCheck
{
    // throws with the path of the node when it goes past the end or an array length is impossible
    public sealed class TreeWalker
    {
        private static readonly ConditionalWeakTable<TypeTree, TreeWalker> cache = new();

        private readonly List<TypeTreeNode> nodes;
        private readonly int[][] children;

        public static TreeWalker For(TypeTree tree) => cache.GetValue(tree, t => new TreeWalker(t.m_Nodes));

        private TreeWalker(List<TypeTreeNode> nodes)
        {
            this.nodes = nodes;
            children = new int[nodes.Count][];
            var lists = new List<int>[nodes.Count];
            var stack = new Stack<int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                while (stack.Count > 0 && nodes[stack.Peek()].m_Level >= nodes[i].m_Level)
                    stack.Pop();
                if (stack.Count > 0)
                    (lists[stack.Peek()] ??= new List<int>()).Add(i);
                stack.Push(i);
            }
            for (int i = 0; i < nodes.Count; i++)
                children[i] = lists[i]?.ToArray() ?? Array.Empty<int>();
        }

        public sealed class WalkException : Exception
        {
            public string NodePath { get; }
            public WalkException(string message, string nodePath, Exception inner = null) : base(message, inner) { NodePath = nodePath; }
        }

        public long Walk(ObjectReader reader)
        {
            reader.Reset();
            Walk(reader, 0);
            return reader.Position - reader.byteStart;
        }

        private void Walk(ObjectReader reader, int i)
        {
            var node = nodes[i];
            var kids = children[i];
            try
            {
                if ((node.m_TypeFlags & 1) != 0)
                {
                    if (kids.Length != 2)
                        throw new InvalidDataException($"array node with {kids.Length} children");
                    var count = reader.ReadInt32();
                    if (count < 0 || count > reader.Remaining)
                        throw new InvalidDataException($"array length {count} with {reader.Remaining} bytes left");
                    var element = kids[1];
                    if (children[element].Length == 0 && nodes[element].m_ByteSize > 0)
                        Skip(reader, (long)count * nodes[element].m_ByteSize);
                    else
                        for (int j = 0; j < count; j++)
                            Walk(reader, element);
                }
                else if (kids.Length == 0)
                {
                    if (node.m_ByteSize < 0)
                        throw new InvalidDataException("leaf node without a size");
                    Skip(reader, node.m_ByteSize);
                }
                else
                {
                    foreach (var child in kids)
                        Walk(reader, child);
                }
                if ((node.m_MetaFlag & 0x4000) != 0)
                    reader.AlignStream();
            }
            catch (WalkException e)
            {
                throw new WalkException(e.Message, $"{node.m_Name}.{e.NodePath}", e.InnerException);
            }
            catch (Exception e) when (e is EndOfStreamException or InvalidDataException)
            {
                throw new WalkException($"{e.Message} at 0x{reader.Position - reader.byteStart:X}", $"{node.m_Name} ({node.m_Type})", e);
            }
        }

        private static void Skip(ObjectReader reader, long count)
        {
            if (count > reader.Remaining)
                throw new EndOfStreamException($"{count} bytes wanted, {reader.Remaining} left");
            reader.Position += count;
        }
    }
}
