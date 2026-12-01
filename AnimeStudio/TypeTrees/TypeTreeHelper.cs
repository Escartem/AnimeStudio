using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;

namespace AnimeStudio
{
    public static class TypeTreeHelper
    {
        // stops near maxLength characters and returns false
        public static bool WriteText(TypeTree type, ObjectReader reader, TextWriter output, long maxLength = long.MaxValue)
        {
            reader.Reset();
            var writer = new TextDump(type.m_Nodes, reader, output, maxLength);
            writer.Write(0);
            if (writer.IsFull)
                return false;
            CheckEnd(reader);
            return true;
        }

        public static OrderedDictionary ReadType(TypeTree type, ObjectReader reader)
        {
            reader.Reset();
            var values = new TreeValues(type.m_Nodes, reader).Fields(0);
            CheckEnd(reader);
            return values;
        }

        private static void CheckEnd(ObjectReader reader)
        {
            var read = reader.Position - reader.byteStart;
            if (read != reader.byteSize)
                Logger.Info($"The type tree of {reader.type} {reader.m_PathID} takes {read} of its {reader.byteSize} bytes.");
        }

        private static int[] EndsOf(List<TypeTreeNode> nodes)
        {
            var ends = new int[nodes.Count];
            var open = new Stack<int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                while (open.Count > 0 && nodes[open.Peek()].m_Level >= nodes[i].m_Level)
                    ends[open.Pop()] = i;
                open.Push(i);
            }
            while (open.Count > 0)
                ends[open.Pop()] = nodes.Count;
            return ends;
        }

        private static bool Aligns(TypeTreeNode node) => (node.m_MetaFlag & LayoutPlan.AlignFlag) != 0;

        private static bool IsArray(List<TypeTreeNode> nodes, int i) => i < nodes.Count - 1 && nodes[i + 1].m_Type == "Array";

        private static char ReadChar(ObjectReader reader, TypeTreeNode node) => node.m_ByteSize == 1 ? (char)reader.ReadByte() : (char)reader.ReadUInt16();

        private static int ReadCount(ObjectReader reader)
        {
            var count = reader.ReadInt32();
            if (count < 0 || count > reader.Remaining)
                throw new EndOfStreamException($"An array of {count} elements with {reader.Remaining} bytes left.");
            return count;
        }

        // an array is a node, its Array node, the size, then the element
        private const int Element = 3;

        private sealed class TextDump
        {
            private readonly List<TypeTreeNode> nodes;
            private readonly int[] ends;
            private readonly ObjectReader reader;
            private readonly TextWriter output;
            private long left;

            public bool IsFull => left <= 0;

            public TextDump(List<TypeTreeNode> nodes, ObjectReader reader, TextWriter output, long maxLength)
            {
                this.nodes = nodes;
                this.reader = reader;
                this.output = output;
                left = maxLength;
                ends = EndsOf(nodes);
            }

            public void Write(int i)
            {
                var node = nodes[i];
                var level = node.m_Level;
                var align = Aligns(node);
                switch (node.m_Type)
                {
                    case "SInt8": Value(node, reader.ReadSByte()); break;
                    case "UInt8": Value(node, reader.ReadByte()); break;
                    case "char": Value(node, ReadChar(reader, node)); break;
                    case "short" or "SInt16": Value(node, reader.ReadInt16()); break;
                    case "UInt16" or "unsigned short": Value(node, reader.ReadUInt16()); break;
                    case "int" or "SInt32": Value(node, reader.ReadInt32()); break;
                    case "UInt32" or "unsigned int" or "Type*": Value(node, reader.ReadUInt32()); break;
                    case "long long" or "SInt64": Value(node, reader.ReadInt64()); break;
                    case "UInt64" or "unsigned long long" or "FileSize": Value(node, reader.ReadUInt64()); break;
                    case "float": Value(node, reader.ReadSingle()); break;
                    case "double": Value(node, reader.ReadDouble()); break;
                    case "bool":
                        Line(level, node.m_Type, node.m_Name, reader.ReadBoolean() ? "True" : "False");
                        break;
                    case "string":
                        var text = reader.ReadAlignedString();
                        Line(level, node.m_Type, node.m_Name, $"\"{(text.Length > left ? text[..(int)left] : text)}\"");
                        break;
                    case "TypelessData":
                        Line(level, node.m_Type, node.m_Name);
                        var length = Count(level);
                        reader.Position += length;
                        break;
                    case "map":
                        align |= Aligns(nodes[i + 1]);
                        Line(level, node.m_Type, node.m_Name);
                        Line(level + 1, "Array", "Array");
                        var pairs = Count(level + 1);
                        for (int j = 0; j < pairs && !IsFull; j++)
                        {
                            Index(level + 2, j);
                            Line(level + 2, "pair", "data");
                            Write(i + Element + 1);
                            Write(ends[i + Element + 1]);
                        }
                        break;
                    case var _ when IsArray(nodes, i):
                        align |= Aligns(nodes[i + 1]);
                        Line(level, node.m_Type, node.m_Name);
                        Line(level + 1, "Array", "Array");
                        var count = Count(level + 1);
                        for (int j = 0; j < count && !IsFull; j++)
                        {
                            Index(level + 2, j);
                            Write(i + Element);
                        }
                        break;
                    default:
                        Line(level, node.m_Type, node.m_Name);
                        for (int j = i + 1; j < ends[i] && !IsFull; j = ends[j])
                            Write(j);
                        break;
                }
                if (align)
                    reader.AlignStream();
            }

            private int Count(int level)
            {
                var count = ReadCount(reader);
                Line(level, "int", "size", count.ToString(CultureInfo.InvariantCulture));
                return count;
            }

            private void Value<T>(TypeTreeNode node, T value) where T : ISpanFormattable
            {
                Span<char> text = stackalloc char[40];
                value.TryFormat(text, out var length, default, CultureInfo.InvariantCulture);
                Line(node.m_Level, node.m_Type, node.m_Name, text[..length]);
            }

            private void Index(int level, int index)
            {
                Indent(level);
                output.Write('[');
                output.Write(index);
                output.Write("]\r\n");
                left -= level + 8;
            }

            private void Line(int level, string type, string name, ReadOnlySpan<char> value = default)
            {
                Indent(level);
                output.Write(type);
                output.Write(' ');
                output.Write(name);
                if (value.Length > 0)
                {
                    output.Write(" = ");
                    output.Write(value);
                }
                output.Write("\r\n");
                left -= level + type.Length + name.Length + value.Length + 6;
            }

            private void Indent(int level)
            {
                for (int i = 0; i < level; i++)
                    output.Write('\t');
            }
        }

        private sealed class TreeValues
        {
            private readonly List<TypeTreeNode> nodes;
            private readonly int[] ends;
            private readonly ObjectReader reader;

            public TreeValues(List<TypeTreeNode> nodes, ObjectReader reader)
            {
                this.nodes = nodes;
                this.reader = reader;
                ends = EndsOf(nodes);
            }

            public OrderedDictionary Fields(int i)
            {
                var fields = new OrderedDictionary();
                for (int j = i + 1; j < ends[i]; j = ends[j])
                    fields[nodes[j].m_Name] = Read(j);
                return fields;
            }

            private object Read(int i)
            {
                // script trees can have fields the object doesn't
                if (reader.Remaining <= 0)
                    return 0;
                var node = nodes[i];
                var align = Aligns(node);
                object value;
                switch (node.m_Type)
                {
                    case "SInt8": value = reader.ReadSByte(); break;
                    case "UInt8": value = reader.ReadByte(); break;
                    case "char": value = ReadChar(reader, node); break;
                    case "short" or "SInt16": value = reader.ReadInt16(); break;
                    case "UInt16" or "unsigned short": value = reader.ReadUInt16(); break;
                    case "int" or "SInt32": value = reader.ReadInt32(); break;
                    case "UInt32" or "unsigned int" or "Type*": value = reader.ReadUInt32(); break;
                    case "long long" or "SInt64": value = reader.ReadInt64(); break;
                    case "UInt64" or "unsigned long long" or "FileSize": value = reader.ReadUInt64(); break;
                    case "float": value = reader.ReadSingle(); break;
                    case "double": value = reader.ReadDouble(); break;
                    case "bool": value = reader.ReadBoolean(); break;
                    case "string": value = reader.ReadAlignedString(); break;
                    case "TypelessData": value = reader.ReadBytes(reader.ReadInt32()); break;
                    case "map":
                        {
                            align |= Aligns(nodes[i + 1]);
                            var count = reader.ReadInt32();
                            var pairs = new List<KeyValuePair<object, object>>();
                            if (count > reader.Remaining)
                                count = 0;
                            for (int j = 0; j < count; j++)
                                pairs.Add(new(Read(i + Element + 1), Read(ends[i + Element + 1])));
                            value = pairs;
                            break;
                        }
                    case var _ when IsArray(nodes, i):
                        align |= Aligns(nodes[i + 1]);
                        value = ReadArray(i + Element);
                        break;
                    default:
                        value = Fields(i);
                        break;
                }
                if (align)
                    reader.AlignStream();
                return value;
            }

            private object ReadArray(int element)
            {
                var count = reader.ReadInt32();
                if (count > reader.Remaining)
                    return new List<object>();
                var node = nodes[element];
                if (!Aligns(node))
                {
                    // boxing these takes 30 times their size
                    switch (node.m_Type)
                    {
                        case "UInt8": return new List<byte>(reader.ReadBytes(count));
                        case "int" or "SInt32": return ReadMany(count, 4, reader.ReadInt32);
                        case "float": return ReadMany(count, 4, reader.ReadSingle);
                    }
                }
                var values = new List<object>();
                for (int j = 0; j < count; j++)
                    values.Add(Read(element));
                return values;
            }

            private List<T> ReadMany<T>(int count, int size, Func<T> read) where T : struct
            {
                var values = new List<T>(Math.Max(count, 0));
                for (int j = 0; j < count; j++)
                    values.Add(reader.Remaining >= size ? read() : default);
                return values;
            }
        }
    }
}
