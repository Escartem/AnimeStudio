using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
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
            var gameType = Read(path, entries.Add, token);
            return new AssetMap { GameType = gameType, AssetEntries = entries };
        }

        // By extension, .json or .map.
        public static GameType Read(string path, Action<AssetEntry> add, CancellationToken token = default)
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

        private static GameType ReadMessagePack(Stream stream, Action<AssetEntry> add, CancellationToken token)
        {
            var file = stream;
            using var blocks = AssetMapBlockStream.TryOpen(stream);
            if (blocks == null)
                stream.Position = 0;
            var window = new Window(blocks ?? stream);

            var gameType = GameType.Normal;
            var count = 0;
            window.Read((ref MessagePackReader reader) =>
            {
                if (AssetMapBlockStream.ReadArrayLength(ref reader) < 2)
                    throw new InvalidDataException("Not an asset map");
                gameType = (GameType)reader.ReadInt32();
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
            return gameType;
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

        private static GameType ReadJson(Stream stream, Action<AssetEntry> add, CancellationToken token)
        {
            using var reader = new JsonTextReader(new StreamReader(stream));
            var serializer = JsonSerializer.CreateDefault();
            var gameType = GameType.Normal;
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
                return gameType;
            }
            if (reader.TokenType != JsonToken.StartObject)
                throw new InvalidDataException("Not an asset map");
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                var name = (string)reader.Value;
                reader.Read();
                if (name == nameof(AssetMap.GameType))
                    gameType = serializer.Deserialize<GameType>(reader);
                else if (name == nameof(AssetMap.AssetEntries) && reader.TokenType == JsonToken.StartArray)
                    ReadEntries();
                else
                    reader.Skip();
            }
            return gameType;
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
