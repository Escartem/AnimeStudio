using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace AnimeStudio
{
    public enum FieldKind : byte
    {
        Primitive,
        Struct,
        // int32 count, then the elements: vector, map, string, TypelessData
        Array,
    }

    public sealed class LayoutPlan
    {
        public const int AlignFlag = 0x4000;

        private static readonly ConditionalWeakTable<TypeTree, LayoutPlan> plans = new();

        public readonly struct Node
        {
            public readonly string Name;
            public readonly string Type;
            public readonly FieldKind Kind;
            public readonly bool Align;
            public readonly int ValueSize;
            // -1 when it depends on the data, or on the position because of padding
            public int FixedSize => Align ? -1 : ValueSize;
            public readonly int Element;
            public readonly int ChildStart;
            public readonly int ChildCount;

            public Node(string name, string type, FieldKind kind, bool align, int valueSize, int element, int childStart, int childCount)
            {
                Name = name;
                Type = type;
                Kind = kind;
                Align = align;
                ValueSize = valueSize;
                Element = element;
                ChildStart = childStart;
                ChildCount = childCount;
            }

            public override string ToString() => $"{Type} {Name} ({Kind}{(Align ? ", aligned" : "")}{(ValueSize >= 0 ? $", {ValueSize} bytes" : "")})";
        }

        public TypeTree Tree { get; }
        public Node[] Nodes { get; }
        public int[] ChildIndices { get; }

        public static LayoutPlan For(TypeTree tree) => plans.GetValue(tree, static t => new LayoutPlan(t));

        private LayoutPlan(TypeTree tree)
        {
            Tree = tree;
            var source = tree.m_Nodes;
            if (source == null || source.Count == 0)
                throw new InvalidDataException("Empty type tree.");

            var children = new List<int>[source.Count];
            var stack = new Stack<int>();
            for (int i = 0; i < source.Count; i++)
            {
                while (stack.Count > 0 && source[stack.Peek()].m_Level >= source[i].m_Level)
                    stack.Pop();
                if (stack.Count > 0)
                    (children[stack.Peek()] ??= new List<int>()).Add(i);
                stack.Push(i);
            }

            Nodes = new Node[source.Count];
            var childIndices = new List<int>();
            // children come after their parent, so going backwards has them ready first
            var childStarts = new int[source.Count];
            var childCounts = new int[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                childStarts[i] = childIndices.Count;
                if (children[i] != null)
                {
                    childIndices.AddRange(children[i]);
                    childCounts[i] = children[i].Count;
                }
            }
            ChildIndices = childIndices.ToArray();
            for (int i = source.Count - 1; i >= 0; i--)
                Nodes[i] = Build(source, children, i, childStarts[i], childCounts[i]);
        }

        private Node Build(List<TypeTreeNode> source, List<int>[] children, int i, int childStart, int childCount)
        {
            var node = source[i];
            var align = (node.m_MetaFlag & AlignFlag) != 0;
            var kids = children[i];

            // TypelessData, or the "Array" inside a vector
            if ((node.m_TypeFlags & 1) != 0)
            {
                if (kids == null || kids.Count != 2)
                    throw new InvalidDataException($"Array node {node.m_Name} has {kids?.Count ?? 0} children, expected 2.");
                return new Node(node.m_Name, node.m_Type, FieldKind.Array, align, -1, kids[1], childStart, childCount);
            }
            if (kids != null && kids.Count == 1 && (source[kids[0]].m_TypeFlags & 1) != 0)
            {
                var array = Nodes[kids[0]];
                return new Node(node.m_Name, node.m_Type, FieldKind.Array, align || array.Align, -1, array.Element, childStart, childCount);
            }
            if (kids == null)
            {
                if (node.m_ByteSize < 0)
                    throw new InvalidDataException($"Node {node.m_Name} ({node.m_Type}) has no children and no size.");
                return new Node(node.m_Name, node.m_Type, FieldKind.Primitive, align, node.m_ByteSize, -1, childStart, childCount);
            }

            var size = 0;
            foreach (var k in kids)
            {
                if (size < 0 || Nodes[k].FixedSize < 0)
                {
                    size = -1;
                    break;
                }
                size += Nodes[k].FixedSize;
            }
            return new Node(node.m_Name, node.m_Type, FieldKind.Struct, align, size, -1, childStart, childCount);
        }

        public ReadOnlySpan<int> ChildrenOf(int node) => ChildIndices.AsSpan(Nodes[node].ChildStart, Nodes[node].ChildCount);

        public void Skip(ObjectReader reader, int index)
        {
            ref readonly var node = ref Nodes[index];
            if (node.ValueSize >= 0)
            {
                Advance(reader, node.ValueSize);
                if (node.Align)
                    reader.AlignStream();
                return;
            }
            switch (node.Kind)
            {
                case FieldKind.Array:
                    {
                        var count = ReadCount(reader, index);
                        var elementSize = Nodes[node.Element].FixedSize;
                        if (elementSize >= 0)
                            Advance(reader, (long)count * elementSize);
                        else
                            for (int i = 0; i < count; i++)
                                Skip(reader, node.Element);
                        break;
                    }
                default:
                    foreach (var child in ChildrenOf(index))
                        Skip(reader, child);
                    break;
            }
            if (node.Align)
                reader.AlignStream();
        }

        public int Size(int index) => Tree.m_Nodes[index].m_ByteSize;

        public int ReadCount(ObjectReader reader, int index)
        {
            var count = reader.ReadInt32();
            if (count < 0 || count > reader.Remaining)
                throw new LayoutException($"{Nodes[index].Name}: array of {count} elements with {reader.Remaining} bytes left", reader);
            return count;
        }

        private static void Advance(ObjectReader reader, long count)
        {
            if (count > reader.Remaining)
                throw new LayoutException($"{count} bytes to skip with {reader.Remaining} left", reader);
            reader.Position += count;
        }
    }

    public sealed class LayoutException : Exception
    {
        public LayoutException(string message, ObjectReader reader)
            : base(reader == null ? message : $"{message} (at 0x{reader.Position - reader.byteStart:X} in {reader.type} #{reader.m_PathID} of {reader.assetsFile?.fileName})")
        {
        }
    }
}
