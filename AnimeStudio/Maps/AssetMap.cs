using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using MessagePack;
using MessagePack.Formatters;

namespace AnimeStudio
{
    public static class StringCache
    {
        // per thread, a map can be read while another one is built
        [ThreadStatic]
        private static HashSet<string> _cache;

        public static string Get(string value)
        {
            if (value == null) return null;

            _cache ??= new HashSet<string>(StringComparer.Ordinal);
            if (_cache.TryGetValue(value, out var cached))
                return cached;

            _cache.Add(value);
            return value;
        }

        public static void Clear()
        {
            _cache = null;
        }
    }

    [MessagePackObject]
    public record AssetMap
    {
        [Key(0)]
        [MessagePackFormatter(typeof(GameFormatter))]
        public string Game { get; set; }

        [Key(1)]
        public List<AssetEntry> AssetEntries { get; set; }

        public sealed class GameFormatter : IMessagePackFormatter<string>
        {
            public void Serialize(ref MessagePackWriter writer, string value, MessagePackSerializerOptions options)
            {
                var number = GameNumbers.Of(value);
                if (number >= 0)
                    writer.Write(number);
                else
                    writer.Write(value);
            }

            public string Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) => Read(ref reader);

            public static string Read(ref MessagePackReader reader)
            {
                if (reader.NextMessagePackType != MessagePackType.Integer)
                    return reader.ReadString();
                var number = reader.ReadInt32();
                return GameNumbers.IdOf(number) ?? throw new System.IO.InvalidDataException($"The asset map is for an unknown game ({number})");
            }
        }
    }

    [MessagePackObject]
    public partial record AssetEntry
    {
        private string _container;
        private string _hash;
        private string _name;
        private string _source;

        [Key(0)]
        public string Name {
            get => _name;
            set => _name = value;
        }

        [Key(1)]
        public string Container {
            get => _container;
            set => _container = StringCache.Get(value);
        }

        [Key(2)]
        public string Source {
            get => _source;
            set => _source = StringCache.Get(value);
        }

        [Key(3)]
        public long PathID { get; set; }

        [Key(4)]
        public ClassIDType Type { get; set; }

        [Key(5)]
        public string Hash {
            get => _hash;
            set => _hash = value;
        }

        [Key(6)]
        public long Offset { get; set; } = -1;

        private string GetPropertyValue(string propertyName)
        {
            return propertyName switch
            {
                    nameof(Name)      => Name,
                    nameof(Container) => Container,
                    nameof(Source)    => Source,
                    nameof(PathID)    => PathID.ToString(),
                    nameof(Type)      => Type.ToString(),
                    nameof(Hash)      => Hash ?? string.Empty,
                    "SHA256Hash"      => Hash ?? string.Empty,
                    _                 => null
            };
        }

        public bool Matches(Dictionary<string, Regex> filters)
        {
            if(filters is null || filters.Count == 0)
                return true;

            foreach ((string key, Regex regex) in filters)
            {
                string value = this.GetPropertyValue(key);
                if(value is null || !regex.IsMatch(value))
                    return false;
            }
            return true;
        }
    }
}
