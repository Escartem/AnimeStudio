using System;
using System.Linq;
using System.Collections.Generic;

namespace AnimeStudio
{
    public static class GameManager
    {
        private static IReadOnlyList<Game> games = Array.Empty<Game>();
        private static IReadOnlyList<FileFormat> formats = Array.Empty<FileFormat>();
        private static IReadOnlyList<LayoutFile> layouts = Array.Empty<LayoutFile>();

        public static IReadOnlyList<LayoutFile> Layouts => layouts;

        public static IReadOnlyList<FileFormat> Formats => formats;

        public static FileFormat GetFormat(FileType type)
        {
            foreach (var format in formats)
            {
                if (format.Type == type)
                {
                    return format;
                }
            }
            return null;
        }

        static GameManager()
        {
            LoadGames();
        }

        internal static void ReloadGames() => LoadGames();

        public static void AddModule(IGameModule module)
        {
            added.Add(module);
            try
            {
                LoadGames();
            }
            catch
            {
                added.Remove(module);
                throw;
            }
        }

        private static readonly List<IGameModule> added = new List<IGameModule>();

        private static readonly UnityCNGames keyGames = new UnityCNGames();

        private static readonly IGameModule[] Modules =
        {
            new UnityGame(),
            new GenshinGame(),
            new Honkai3rdGame(),
            new StarRailGame(),
            new ZenlessZoneZeroGame(),
            new HonkaiNexusAnimaGame(),
            new HYGGame(),
            new TearsOfThemisGame(),
            new NarakaGame(),
            new EnsembleStarsGame(),
            new OPFPGame(),
            new FakeHeaderGame(),
            new FantasyOfWindGame(),
            new ShiningNikkiGame(),
            new HelixWaltz2Game(),
            new NetEaseGame(),
            new AnchorPanicGame(),
            new DreamscapeAlbireoGame(),
            new ImaginaryFestGame(),
            new AliceGearAegisGame(),
            new ProjectSekaiGame(),
            new CodenameJumpGame(),
            new GirlsFrontlineGame(),
            new Reverse1999Game(),
            new ArknightsEndfieldGame(),
            new ArknightsGame(),
            new JJKPhantomParadeGame(),
            new MuvLuvDimensionsGame(),
            new PartyAnimalsGame(),
            new LoveAndDeepspaceGame(),
            new SchoolGirlStrikersGame(),
            new ExAstrisGame(),
            new PerpetualNoveltyGame(),
            new RewindingCadenceGame(),
            new AzurPromiliaGame(),
            keyGames,
            new AFKJourneyGame(),
            new UnmappedFormats(),
        };

        private static void LoadGames()
        {
            var registry = new GameRegistry();
            // their IDs come from the user, so they are added last to avoid the others, but keep their place in the list
            var position = 0;
            foreach (var module in Modules.Concat(added))
            {
                if (module is UnityCNGames)
                    position = registry.Games.Count;
                else
                    module.Register(registry);
            }
            registry.Position = position;
            keyGames.Register(registry);
            games = registry.Games;
            formats = registry.Formats;
            layouts = registry.Layouts;
        }

        public static IReadOnlyList<Game> Games => games;

        public static Game Default => games[0];

        public static Game GetGame(string id) => games.FirstOrDefault(x => x.Name == id);

        public static string SupportedGames() => $"Supported Games:\n{string.Join("\n", games.Select(x => x.Name))}";
    }

    public record Game
    {
        // saved in the settings, asset maps and states, never changes
        public string Name { get; }
        public string DisplayName { get; set; }
        public GameCategory Category { get; set; }
        public GameHooks Hooks { get; init; } = GameHooks.Unity;
        public string Family { get; init; }

        public Game(string id, string displayName, GameCategory category = GameCategory.Other)
        {
            Name = id;
            DisplayName = displayName;
            Category = category;
        }

        public sealed override string ToString() => Name;
        public string ToDisplayString() => DisplayName;
    }

    public enum GameCategory
    {
        Hoyo,
        Other,
        Unity,
        Hidden,
    }
}
