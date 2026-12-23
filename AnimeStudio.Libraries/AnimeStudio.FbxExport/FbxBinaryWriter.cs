using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimeStudio.FbxExport
{
    // offsets are 64 bits from 7500 on
    public static class FbxBinaryWriter
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0\u001a\0");

        // the FBX SDK (Unity, Maya, 3ds Max...) refuses the file as corrupted when the id, the time and the footer don't belong together.
        // Same fixed values as Blender, the real date is in CreationTimeStamp
        public const string CreationTime = "1970-01-01 10:00:00:000";
        public static readonly byte[] FileId =
        {
            0x28, 0xb3, 0x2a, 0xeb, 0xb6, 0x24, 0xcc, 0xc2, 0xbf, 0xc8, 0xb0, 0x2a, 0xa9, 0x2b, 0xfc, 0xf1,
        };
        private static readonly byte[] FooterId =
        {
            0xfa, 0xbc, 0xab, 0x09, 0xd0, 0xc8, 0xd4, 0x66, 0xb1, 0x76, 0xfb, 0x83, 0x1c, 0xf7, 0x26, 0x7e,
        };
        private static readonly byte[] FooterMagic =
        {
            0xf8, 0x5a, 0x8c, 0x6a, 0xde, 0xf5, 0xd9, 0x7e, 0xec, 0xe9, 0x0c, 0xe3, 0x75, 0x8f, 0x29, 0x0b,
        };

        // smaller arrays aren't compressed, same limit as the SDK
        private const int CompressionThreshold = 1024;

        // trailing: a second section after the footer, for 6.1
        public static void Write(Stream output, IReadOnlyList<FbxRecord> records, int version, IReadOnlyList<FbxRecord> trailing = null)
        {
            var wide = version >= 7500;
            using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
            writer.Write(Magic);
            writer.Write(version);

            // records start with their length, going back for it in the file itself is slow
            using var buffer = new BinaryWriter(new MemoryStream());
            foreach (var record in records)
                WriteRecord(writer, record, wide, 0, buffer);
            WriteNullRecord(writer, wide);
            WriteFooter(writer, version);

            if (trailing != null)
            {
                foreach (var record in trailing)
                    WriteRecord(writer, record, wide, 0, buffer);
                WriteNullRecord(writer, wide);
                WriteFooter(writer, version);
            }
        }

        private static void WriteFooter(BinaryWriter writer, int version)
        {
            writer.Write(FooterId);
            var pad = 16 - (int)(writer.BaseStream.Position % 16);
            writer.Write(new byte[pad == 0 ? 16 : pad]);
            writer.Write(0);
            writer.Write(version);
            writer.Write(new byte[120]);
            writer.Write(FooterMagic);
        }

        private static void WriteNullRecord(BinaryWriter writer, bool wide) => writer.Write(new byte[wide ? 25 : 13]);

        private static void WriteRecord(BinaryWriter writer, FbxRecord record, bool wide, long offset, BinaryWriter buffer = null)
        {
            var stream = writer.BaseStream;
            var start = stream.Position;
            writer.Write(new byte[wide ? 24 : 12]);
            var name = Encoding.ASCII.GetBytes(record.Name);
            writer.Write((byte)name.Length);
            writer.Write(name);

            var valuesStart = stream.Position;
            foreach (var value in record.Values)
                WriteValue(writer, value);
            var valuesLength = stream.Position - valuesStart;

            if (record.HasBlock)
            {
                foreach (var child in record.Children)
                {
                    if (child.IsText)
                        continue;
                    if (buffer == null)
                    {
                        WriteRecord(writer, child, wide, offset);
                        continue;
                    }
                    buffer.BaseStream.SetLength(0);
                    WriteRecord(buffer, child, wide, stream.Position);
                    ((MemoryStream)buffer.BaseStream).WriteTo(stream);
                }
                WriteNullRecord(writer, wide);
            }

            var end = stream.Position;
            stream.Position = start;
            if (wide)
            {
                writer.Write((ulong)(offset + end));
                writer.Write((ulong)record.Values.Count);
                writer.Write((ulong)valuesLength);
            }
            else
            {
                writer.Write(checked((uint)(offset + end)));
                writer.Write((uint)record.Values.Count);
                writer.Write(checked((uint)valuesLength));
            }
            stream.Position = end;
        }

        private static void WriteValue(BinaryWriter writer, object value)
        {
            switch (value)
            {
                case bool b: writer.Write((byte)'C'); writer.Write((byte)(b ? 1 : 0)); break;
                case FbxChar c: writer.Write((byte)'C'); writer.Write((byte)c.Value); break;
                case short s: writer.Write((byte)'Y'); writer.Write(s); break;
                case int i: writer.Write((byte)'I'); writer.Write(i); break;
                case float f: writer.Write((byte)'F'); writer.Write(f); break;
                case double d: writer.Write((byte)'D'); writer.Write(d); break;
                case long l: writer.Write((byte)'L'); writer.Write(l); break;
                case string or FbxName:
                    {
                        var bytes = Encoding.UTF8.GetBytes(value is FbxName n ? n.Name + "\0\u0001" + n.Class : (string)value);
                        writer.Write((byte)'S');
                        writer.Write(bytes.Length);
                        writer.Write(bytes);
                        break;
                    }
                case byte[] raw: writer.Write((byte)'R'); writer.Write(raw.Length); writer.Write(raw); break;
                case bool[] a: WriteArray(writer, 'b', a.Length, Array.ConvertAll(a, x => (byte)(x ? 1 : 0))); break;
                case int[] a: WriteArray(writer, 'i', a.Length, MemoryMarshal.AsBytes(a.AsSpan()).ToArray()); break;
                case long[] a: WriteArray(writer, 'l', a.Length, MemoryMarshal.AsBytes(a.AsSpan()).ToArray()); break;
                case float[] a: WriteArray(writer, 'f', a.Length, MemoryMarshal.AsBytes(a.AsSpan()).ToArray()); break;
                case double[] a: WriteArray(writer, 'd', a.Length, MemoryMarshal.AsBytes(a.AsSpan()).ToArray()); break;
                default: throw new NotSupportedException($"FBX value type {value.GetType()}");
            }
        }

        private static void WriteArray(BinaryWriter writer, char type, int count, byte[] data)
        {
            writer.Write((byte)type);
            writer.Write(count);
            if (data.Length >= CompressionThreshold)
            {
                using var compressed = new MemoryStream();
                using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                    zlib.Write(data);
                writer.Write(1);
                writer.Write((int)compressed.Length);
                writer.Write(compressed.GetBuffer(), 0, (int)compressed.Length);
            }
            else
            {
                writer.Write(0);
                writer.Write(data.Length);
                writer.Write(data);
            }
        }
    }
}
