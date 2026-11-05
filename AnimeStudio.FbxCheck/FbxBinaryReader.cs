using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using AnimeStudio.FbxExport;

namespace AnimeStudio.FbxCheck
{
    public static class FbxBinaryReader
    {
        public static (List<FbxRecord> Records, int Version) Read(string path)
        {
            var data = File.ReadAllBytes(path);
            if (Encoding.ASCII.GetString(data, 0, 18) != "Kaydara FBX Binary")
                throw new InvalidDataException("not a binary FBX");
            var version = BitConverter.ToInt32(data, 23);
            var wide = version >= 7500;
            var records = new List<FbxRecord>();
            var offset = 27;
            while (true)
            {
                var record = ReadRecord(data, ref offset, wide);
                if (record == null)
                    break;
                records.Add(record);
            }
            return (records, version);
        }

        private static FbxRecord ReadRecord(byte[] d, ref int o, bool wide)
        {
            long end, count;
            if (wide)
            {
                end = BitConverter.ToInt64(d, o);
                count = BitConverter.ToInt64(d, o + 8);
                o += 24;
            }
            else
            {
                end = BitConverter.ToUInt32(d, o);
                count = BitConverter.ToUInt32(d, o + 4);
                o += 12;
            }
            int nameLength = d[o++];
            if (end == 0)
                return null;
            var record = new FbxRecord(Encoding.ASCII.GetString(d, o, nameLength));
            o += nameLength;
            for (var i = 0; i < count; i++)
                record.Add(ReadValue(d, ref o));

            var sentinel = wide ? 25 : 13;
            while (o < end)
            {
                if (end - o == sentinel && Array.TrueForAll(d[o..(int)end], b => b == 0))
                {
                    record.AlwaysBlock = true;
                    break;
                }
                record.Children.Add(ReadRecord(d, ref o, wide));
            }
            o = (int)end;
            return record;
        }

        private static object ReadValue(byte[] d, ref int o)
        {
            var type = (char)d[o++];
            switch (type)
            {
                case 'C': { var c = d[o++]; return c <= 1 ? c != 0 : new FbxChar((char)c); }
                case 'Y': o += 2; return BitConverter.ToInt16(d, o - 2);
                case 'I': o += 4; return BitConverter.ToInt32(d, o - 4);
                case 'F': o += 4; return BitConverter.ToSingle(d, o - 4);
                case 'D': o += 8; return BitConverter.ToDouble(d, o - 8);
                case 'L': o += 8; return BitConverter.ToInt64(d, o - 8);
                case 'S':
                case 'R':
                    {
                        var length = BitConverter.ToInt32(d, o);
                        o += 4;
                        var bytes = d[o..(o + length)];
                        o += length;
                        return type == 'S' ? Encoding.UTF8.GetString(bytes) : bytes;
                    }
                default:
                    {
                        var count = BitConverter.ToInt32(d, o);
                        var encoding = BitConverter.ToInt32(d, o + 4);
                        var length = BitConverter.ToInt32(d, o + 8);
                        o += 12;
                        var raw = d[o..(o + length)];
                        o += length;
                        if (encoding == 1)
                        {
                            using var zlib = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress);
                            using var output = new MemoryStream();
                            zlib.CopyTo(output);
                            raw = output.ToArray();
                        }
                        return type switch
                        {
                            'b' => Array.ConvertAll(raw, b => b != 0),
                            'i' => MemoryMarshal.Cast<byte, int>(raw).ToArray(),
                            'l' => MemoryMarshal.Cast<byte, long>(raw).ToArray(),
                            'f' => MemoryMarshal.Cast<byte, float>(raw).ToArray(),
                            'd' => MemoryMarshal.Cast<byte, double>(raw).ToArray(),
                            _ => throw new InvalidDataException($"unknown FBX value type {type}"),
                        };
                    }
            }
        }
    }
}
