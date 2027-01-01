using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using MessagePack;
using Newtonsoft.Json;

namespace AnimeStudio
{
    // MessagePack refuses more than 2 GB once decompressed, big maps go over it
    public static class AssetMapReader
    {
        public static AssetMap Read(string path, CancellationToken token = default)
        {
            var entries = new List<AssetEntry>();
            var game = Read(path, entries.Add, token);
            return new AssetMap { Game = game, AssetEntries = entries };
        }

        public static string Read(string path, Action<AssetEntry> add, CancellationToken token = default)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            Progress.Reset();
            try
            {
                return Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)
                    ? ReadJson(stream, add, token)
                    : ReadMessagePack(stream, add, token);
            }
            finally
            {
                StringCache.Clear();
            }
        }

        public static string[] FindSources(string path, ExportListType type, ClassIDType[] types, Regex[] names, Regex[] containers,
            IReadOnlyDictionary<ClassIDType, Regex[]> typeNames = null)
        {
            var sources = new HashSet<string>();
            void Add(AssetEntry entry)
            {
                if ((types.Length == 0 || types.Contains(entry.Type))
                    && NameFilter.Matches(entry.Type, entry.Name, names, typeNames)
                    && (containers.Length == 0 || containers.Any(x => x.IsMatch(entry.Container))))
                    sources.Add(entry.Source);
            }

            if (type == ExportListType.XML)
                ReadXml(path, Add);
            else
                Read(path, Add);
            return sources.ToArray();
        }

        private static void ReadXml(string path, Action<AssetEntry> add)
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { IgnoreWhitespace = true });
            reader.ReadToFollowing("Assets");
            while (reader.ReadToFollowing("Asset"))
            {
                var entry = new AssetEntry();
                using var fields = reader.ReadSubtree();
                fields.Read();
                fields.Read();
                while (fields.NodeType == XmlNodeType.Element)
                {
                    var name = fields.Name;
                    var value = fields.ReadElementContentAsString();
                    switch (name)
                    {
                        case "Name": entry.Name = value; break;
                        case "Container": entry.Container = value; break;
                        case "Source": entry.Source = value; break;
                        case "PathID": entry.PathID = long.Parse(value); break;
                        case "Type": entry.Type = Enum.TryParse<ClassIDType>(value, out var type) ? type : ClassIDType.UnknownType; break;
                    }
                }
                add(entry);
            }
        }

        private static string ReadMessagePack(Stream stream, Action<AssetEntry> add, CancellationToken token)
        {
            var file = stream;
            using var blocks = AssetMapBlockStream.TryOpen(stream);
            if (blocks == null)
                stream.Position = 0;
            var window = new Window(blocks ?? stream);

            string game = null;
            var count = 0;
            window.Read((ref MessagePackReader reader) =>
            {
                if (AssetMapBlockStream.ReadArrayLength(ref reader) < 2)
                    throw new InvalidDataException("Not an asset map");
                game = AssetMap.GameFormatter.Read(ref reader);
                count = reader.TryReadNil() ? 0 : AssetMapBlockStream.ReadArrayLength(ref reader);
            });

            AssetEntry entry = null;
            Window.Parser parse = (ref MessagePackReader reader) => entry = ReadEntry(ref reader);
            for (var i = 0; i < count; i++)
            {
                if ((i & 0xFFFF) == 0)
                {
                    token.ThrowIfCancellationRequested();
                    Progress.Report((int)(file.Position * 100 / Math.Max(file.Length, 1)), 100);
                }
                window.Read(parse);
                add(entry);
            }
            return game;
        }

        private static AssetEntry ReadEntry(ref MessagePackReader reader)
        {
            var entry = new AssetEntry();
            var fields = reader.ReadArrayHeader();
            for (var i = 0; i < fields; i++)
            {
                switch (i)
                {
                    case 0: entry.Name = reader.ReadString(); break;
                    case 1: entry.Container = reader.ReadString(); break;
                    case 2: entry.Source = reader.ReadString(); break;
                    case 3: entry.PathID = reader.ReadInt64(); break;
                    case 4: entry.Type = (ClassIDType)reader.ReadInt32(); break;
                    case 5: entry.Hash = reader.ReadString(); break;
                    case 6: entry.Offset = reader.ReadInt64(); break;
                    default: reader.Skip(); break;
                }
            }
            return entry;
        }

        private static string ReadJson(Stream stream, Action<AssetEntry> add, CancellationToken token)
        {
            using var reader = new JsonTextReader(new StreamReader(stream));
            var serializer = JsonSerializer.CreateDefault();
            var game = GameManager.Default.Name;
            void ReadEntries()
            {
                for (var i = 0; reader.Read() && reader.TokenType != JsonToken.EndArray; i++)
                {
                    if ((i & 0xFFFF) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                        Progress.Report((int)(stream.Position * 100 / Math.Max(stream.Length, 1)), 100);
                    }
                    add(serializer.Deserialize<AssetEntry>(reader));
                }
            }

            if (!reader.Read())
                throw new InvalidDataException("The asset map is empty");
            if (reader.TokenType == JsonToken.StartArray)
            {
                ReadEntries();
                return game;
            }
            if (reader.TokenType != JsonToken.StartObject)
                throw new InvalidDataException("Not an asset map");
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                var name = (string)reader.Value;
                reader.Read();
                if (name == "GameType")
                    game = reader.Value is long number ? GameNumbers.IdOf((int)number) : (string)reader.Value;
                else if (name == nameof(AssetMap.AssetEntries) && reader.TokenType == JsonToken.StartArray)
                    ReadEntries();
                else
                    reader.Skip();
            }
            return game;
        }

        private sealed class Window
        {
            private const int Margin = 1 << 16;
            private const int MaxLength = 1 << 28;

            public delegate void Parser(ref MessagePackReader reader);

            private readonly Stream stream;
            private byte[] buffer = new byte[1 << 20];
            private int position;
            private int length;
            private bool ended;

            public Window(Stream stream) => this.stream = stream;

            public void Read(Parser parse)
            {
                if (length - position < Margin)
                    Fill();
                while (true)
                {
                    var reader = new MessagePackReader(new ReadOnlySequence<byte>(buffer, position, length - position));
                    try
                    {
                        parse(ref reader);
                        position += (int)reader.Consumed;
                        return;
                    }
                    catch (EndOfStreamException) when (!ended)
                    {
                        if (position == 0 && length == buffer.Length)
                        {
                            if (buffer.Length >= MaxLength)
                                throw new InvalidDataException("The asset map is damaged");
                            Array.Resize(ref buffer, buffer.Length * 2);
                        }
                        Fill();
                    }
                }
            }

            private void Fill()
            {
                if (ended)
                    return;
                Buffer.BlockCopy(buffer, position, buffer, 0, length - position);
                length -= position;
                position = 0;
                while (length < buffer.Length)
                {
                    var read = stream.Read(buffer, length, buffer.Length - length);
                    if (read == 0)
                    {
                        ended = true;
                        break;
                    }
                    length += read;
                }
            }
        }
    }
}
