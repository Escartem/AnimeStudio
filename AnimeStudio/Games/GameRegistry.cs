using System;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    public interface IGameModule
    {
        void Register(GameRegistry registry);
    }

    public sealed class GameRegistry
    {
        private readonly List<Game> games = new();
        private readonly List<FileFormat> formats = new();

        public IReadOnlyList<Game> Games => games;
        public IReadOnlyList<FileFormat> Formats => formats;

        internal int? Position { get; set; }

        public bool Contains(string id) => games.Exists(x => x.Name == id);

        public Game Add(Game game)
        {
            if (Contains(game.Name))
                throw new ArgumentException($"There is already a game with the ID {game.Name}");
            if (Position is { } position)
            {
                games.Insert(position, game);
                Position = position + 1;
            }
            else
            {
                games.Add(game);
            }
            return game;
        }

        public void AddFormat(FileFormat format)
        {
            if (!formats.Exists(x => x.GetType() == format.GetType()))
            {
                formats.Add(format);
            }
        }

        private readonly List<LayoutFile> layouts = new();

        public IReadOnlyList<LayoutFile> Layouts => layouts;

        public void AddLayout(string name, Func<string> read) => layouts.Add(new LayoutFile(name, read));

        // every .layout of a game folder is embedded as AnimeStudio.Layouts.<name>
        public void AddLayout(string name) => AddLayout(name, () => LayoutFile.ReadEmbedded(name));
    }

    public sealed record LayoutFile(string Name, Func<string> Read)
    {
        public const string EmbeddedPrefix = "AnimeStudio.Layouts.";

        public static string ReadEmbedded(string name)
        {
            using var stream = typeof(LayoutFile).Assembly.GetManifestResourceStream(EmbeddedPrefix + name)
                ?? throw new FileNotFoundException($"Layout {name} is not built into AnimeStudio");
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
    }
}
