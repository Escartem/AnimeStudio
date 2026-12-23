using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ZstdSharp;
using ZstdSharp.Unsafe;

namespace AssetIndex
{
    // The paths are sorted and only have what differs from the one before, except every 16th one, so that a path can be
    // read without all the others.
    public sealed class IndexFile
    {
        private static ReadOnlySpan<byte> Magic => "ASINDEX1"u8;
        private const int Step = 16;

        // bundle and hash of each path, sorted
        private readonly ulong[] keys;
        // number of the path of each key
        private readonly int[] numbers;
        private readonly int[] starts;
        private readonly byte[] text;

        public int Count => keys.Length;

        private IndexFile(uint[] bundles, uint[] hashes, int[] starts, byte[] text)
        {
            this.starts = starts;
            this.text = text;
            keys = new ulong[bundles.Length];
            numbers = new int[bundles.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = KeyOf(bundles[i], hashes[i]);
                numbers[i] = i;
            }
            Array.Sort(keys, numbers);
        }

        private static ulong KeyOf(uint bundle, uint hash) => (ulong)bundle << 32 | hash;

        // The containers in the game files are hashes written as signed numbers, the files are named after their bundle.
        public string Find(string container, string sourcePath)
        {
            if (!int.TryParse(container, out var hash) || !uint.TryParse(Path.GetFileNameWithoutExtension(sourcePath.AsSpan()), out var bundle))
                return null;
            return Find(bundle, unchecked((uint)hash));
        }

        public string Find(uint bundle, uint hash)
        {
            var index = Array.BinarySearch(keys, KeyOf(bundle, hash));
            if (index < 0)
                return null;
            var number = numbers[index];
            var position = starts[number / Step];
            Span<byte> path = stackalloc byte[256];
            for (var i = number / Step * Step; i <= number; i++)
            {
                var same = ReadLength(ref position);
                var added = ReadLength(ref position);
                if (path.Length < same + added)
                {
                    var longer = new byte[(same + added) * 2];
                    path[..same].CopyTo(longer);
                    path = longer;
                }
                text.AsSpan(position, added).CopyTo(path[same..]);
                position += added;
                if (i == number)
                    return Encoding.UTF8.GetString(path[..(same + added)]);
            }
            return null;
        }

        // a byte, or 255 and four bytes
        private int ReadLength(ref int position)
        {
            int length = text[position++];
            if (length < 255)
                return length;
            length = BitConverter.ToInt32(text, position);
            position += 4;
            return length;
        }

        private static void WriteLength(BinaryWriter writer, int length)
        {
            writer.Write((byte)Math.Min(length, 255));
            if (length >= 255)
                writer.Write(length);
        }

        #region File
        public static string ReadSource(string path)
        {
            using var file = Open(path);
            using var reader = new BinaryReader(new DecompressionStream(file));
            return Checked(path, reader.ReadString);
        }

        public static IndexFile Load(string path) => Checked(path, () =>
        {
            using var file = Open(path);
            var data = new MemoryStream();
            using (var stream = new DecompressionStream(file))
                stream.CopyTo(data);
            data.Position = 0;
            using var reader = new BinaryReader(data);
            reader.ReadString();
            var count = reader.ReadInt32();
            return new IndexFile(ReadArray<uint>(reader, count), ReadArray<uint>(reader, count),
                ReadArray<int>(reader, (count + Step - 1) / Step), reader.ReadBytes(reader.ReadInt32()));
        });

        public static bool IsIndexFile(string path)
        {
            using var file = File.OpenRead(path);
            return HasMagic(file);
        }

        private static bool HasMagic(FileStream file)
        {
            Span<byte> magic = stackalloc byte[Magic.Length];
            return file.ReadAtLeast(magic, magic.Length, false) == magic.Length && magic.SequenceEqual(Magic);
        }

        private static FileStream Open(string path)
        {
            var file = File.OpenRead(path);
            if (HasMagic(file))
                return file;
            file.Dispose();
            throw new InvalidDataException($"{Path.GetFileName(path)} is damaged or was made by another version");
        }

        private static T Checked<T>(string path, Func<T> read)
        {
            try
            {
                return read();
            }
            catch (Exception e) when (e is ZstdException or EndOfStreamException or ArgumentException or FormatException or OverflowException)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} is damaged: {e.Message}", e);
            }
        }

        private static T[] ReadArray<T>(BinaryReader reader, int count) where T : unmanaged
        {
            var array = new T[count];
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(array.AsSpan()));
            return array;
        }

        public static void Write(string path, AssetPaths paths, string source)
        {
            var (sorted, keys) = paths.Sort();
            var starts = new List<int>();
            var text = new MemoryStream();
            var textWriter = new BinaryWriter(text);
            for (var i = 0; i < sorted.Length; i++)
            {
                var same = 0;
                if (i % Step == 0)
                    starts.Add((int)text.Position);
                else
                    same = sorted[i].AsSpan().CommonPrefixLength(sorted[i - 1]);
                WriteLength(textWriter, same);
                WriteLength(textWriter, sorted[i].Length - same);
                textWriter.Write(sorted[i], same, sorted[i].Length - same);
            }

            using var file = File.Create(path);
            file.Write(Magic);
            using var stream = new CompressionStream(file, 9);
            stream.SetParameter(ZSTD_cParameter.ZSTD_c_checksumFlag, 1);
            using var writer = new BinaryWriter(stream);
            writer.Write(source);
            writer.Write(sorted.Length);
            writer.Write(MemoryMarshal.AsBytes<uint>(Array.ConvertAll(keys, x => x.Bundle)));
            writer.Write(MemoryMarshal.AsBytes<uint>(Array.ConvertAll(keys, x => x.Hash)));
            writer.Write(MemoryMarshal.AsBytes<int>(starts.ToArray()));
            writer.Write((int)text.Length);
            writer.Write(text.GetBuffer(), 0, (int)text.Length);
        }
        #endregion
    }

    // What an index needs of the JSON:
    // {"SubAssets": {"<asset>": [{"Name": "<path>", "PathHashLast": <hash>}]}, "Assets": {"<asset>": {"Id": <bundle>}}}
    public sealed class AssetPaths
    {
        private readonly List<(byte[] Path, int Asset, uint Hash)> paths = new();
        private readonly Dictionary<int, uint> bundles = new();

        // Reads it while it comes, it is never in memory or on the disk as a whole.
        public static async Task<AssetPaths> ReadJsonAsync(PipeReader json, CancellationToken token)
        {
            var paths = new AssetPaths();
            var parser = new Parser(paths);
            try
            {
                while (true)
                {
                    var read = await json.ReadAsync(token);
                    json.AdvanceTo(parser.Read(read.Buffer, read.IsCompleted), read.Buffer.End);
                    if (read.IsCompleted)
                        break;
                }
            }
            catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or OverflowException)
            {
                throw new InvalidDataException($"it isn't an asset index: {e.Message}", e);
            }
            if (paths.paths.Count == 0 || paths.bundles.Count == 0)
                throw new InvalidDataException("it isn't an asset index, there are no paths in it");
            return paths;
        }

        public (byte[][] Paths, (uint Bundle, uint Hash)[] Keys) Sort()
        {
            // some have no bundle in the last versions, nothing can ask for them
            paths.RemoveAll(x => !bundles.ContainsKey(x.Asset));
            var sorted = new byte[paths.Count][];
            var keys = new (uint, uint)[paths.Count];
            for (var i = 0; i < sorted.Length; i++)
            {
                sorted[i] = paths[i].Path;
                keys[i] = (bundles[paths[i].Asset], paths[i].Hash);
            }
            Array.Sort(sorted, keys, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)));
            return (sorted, keys);
        }

        private sealed class Parser
        {
            private readonly AssetPaths paths;
            private JsonReaderState state;
            private string section;
            private string field;
            private int asset;
            private byte[] path;
            private uint hash;

            public Parser(AssetPaths paths) => this.paths = paths;

            // returns where to go on when there is more
            public SequencePosition Read(ReadOnlySequence<byte> json, bool isEnd)
            {
                var reader = new Utf8JsonReader(json, isEnd, state);
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.PropertyName)
                        ReadName(ref reader);
                    else if (section == "SubAssets")
                        ReadSubAsset(ref reader);
                    else if (section == "Assets" && field == "Id" && reader.TokenType == JsonTokenType.Number)
                        paths.bundles[asset] = reader.GetUInt32();
                }
                state = reader.CurrentState;
                return reader.Position;
            }

            private void ReadName(ref Utf8JsonReader reader)
            {
                if (reader.CurrentDepth == 1)
                    section = reader.GetString();
                else if (section is not ("SubAssets" or "Assets"))
                    return;
                else if (reader.CurrentDepth == 2)
                    asset = int.Parse(reader.GetString());
                else
                    field = reader.ValueTextEquals("Name"u8) ? "Name" : reader.ValueTextEquals("PathHashLast"u8) ? "PathHashLast" : reader.ValueTextEquals("Id"u8) ? "Id" : null;
            }

            private void ReadSubAsset(ref Utf8JsonReader reader)
            {
                if (reader.TokenType == JsonTokenType.String && field == "Name")
                    path = Encoding.UTF8.GetBytes(reader.GetString());
                else if (reader.TokenType == JsonTokenType.Number && field == "PathHashLast")
                    hash = reader.GetUInt32();
                else if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 3)
                {
                    // the unknown ones are empty
                    if (path is { Length: > 0 })
                        paths.paths.Add((path, asset, hash));
                    path = null;
                    hash = 0;
                }
            }
        }
    }
}
