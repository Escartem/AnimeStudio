using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace AnimeStudio
{
    public static class GameManager
    {
        private static Dictionary<int, Game> Games = new Dictionary<int, Game>();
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

        public static void ReloadGames() => LoadGames();

        // Order of the game list and of the index in the settings, new ones go last.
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
            new UnityCNGames(),
            new AFKJourneyGame(),
            new UnmappedFormats(),
        };

        private static void LoadGames()
        {
            Games.Clear();
            var registry = new GameRegistry();
            foreach (var module in Modules)
            {
                module.Register(registry);
            }
            for (int i = 0; i < registry.Games.Count; i++)
            {
                Games.Add(i, registry.Games[i]);
            }
            formats = registry.Formats;
            layouts = registry.Layouts;
        }
        public static Game GetGameByType(GameType gameType) => Games.FirstOrDefault(x => x.Value.Type == gameType).Value;
        public static Game GetGame(GameType gameType) => GetGameByType(gameType);
        public static Game GetGame(int index)
        {
            if (!Games.TryGetValue(index, out var format))
            {
                throw new ArgumentException("Invalid format !!");
            }

            return format;
        }

        public static Game GetGame(string name) => Games.FirstOrDefault(x => x.Value.Name == name).Value;
        public static Game GetGameByDisplayName(string displayName) => Games.FirstOrDefault(x => x.Value.DisplayName == displayName).Value;
        public static int GetGameIndex(Game game) => Games.FirstOrDefault(x => x.Value == game).Key;
        public static Game[] GetGames() => Games.Values.ToArray();
        public static string[] GetGameNames() => Games.Values.Select(x => x.Name).ToArray();
        public static string SupportedGames() => $"Supported Games:\n{string.Join("\n", Games.Values.Select(x => x.Name))}";
    }

    public record Game
    {
        public string Name { get; set; }
        public GameType Type { get; }
        public string DisplayName { get; set; }
        public GameCategory Category { get; set; }
        public GameHooks Hooks { get; init; } = GameHooks.Unity;
        public string Family { get; init; }

        public Game(GameType type, string displayName, GameCategory category = GameCategory.Other)
        {
            Name = type.ToString();
            Type = type;
            DisplayName = displayName;
            Category = category;
        }

        public sealed override string ToString() => Name;
        public string ToDisplayString() => DisplayName;
    }

    public enum GameType
    {
        Normal,
        UnityCN,
        GI,
        GI_Pack,
        GI_CB1,
        GI_CB2,
        GI_CB3,
        GI_CB3Pre,
        BH3,
        BH3Pre,
        BH3PrePre,
        SR,
        SR_CB2,
        ZZZ,
        ZZZ_CB1,
        ZZZ_CB2,
        HNA_CB1,
        HYG_CB1,
        TOT,
        Naraka,
        EnsembleStars,
        OPFP,
        FakeHeader,
        FantasyOfWind,
        ShiningNikki,
        HelixWaltz2,
        NetEase,
        AnchorPanic,
        DreamscapeAlbireo,
        ImaginaryFest,
        AliceGearAegis,
        ProjectSekai,
        CodenameJump,
        GirlsFrontline,
        Reverse1999,
        ArknightsEndfield,
        ArknightsEndfieldCB3,
        ArknightsEndfieldCB2,
        ArknightsEndfieldCB1,
        Arknights,
        JJKPhantomParade,
        MuvLuvDimensions,
        PartyAnimals,
        LoveAndDeepspace,
        SchoolGirlStrikers,
        ExAstris,
        PerpetualNovelty,
        PGR_GLB_KR,
        PGR_CN_JP_TW,
        Archeland_KalpaOfUniverse,
        Archeland_1114,
        NeuralCloud,
        NeuralCloudCN,
        HiganEruthyll,
        WhiteCord,
        Mecharashi,
        CastlevaniaMoonNightFantasy,
        HYSXZY,
        DoulaContinent,
        BlessGlobal,
        Starside,
        ResonanceSoltice,
        OblivionOverride,
        Dawnlands,
        BB,
        DynastyLegends2,
        EvernightCN,
        XintianlongBabu,
        FrostpunkBeyondTheIce,
        CatFantasy,
        UnityCNCustomKey,
        RewindingCadence,
        AzurPromiliaCBT2,
        AFKJourney,
    }

    public enum GameCategory
    {
        Hoyo,
        Other,
        Unity,
        Hidden,
    }

    // Only for Classes/*.cs and the code of a game's own folder. Everything else goes through Game.Hooks.
    public static class GameTypes
    {
        public static bool IsGI(this GameType type) => type == GameType.GI;
        public static bool IsGIPack(this GameType type) => type == GameType.GI_Pack;
        public static bool IsGICB1(this GameType type) => type == GameType.GI_CB1;
        public static bool IsGICB2(this GameType type) => type == GameType.GI_CB2;
        public static bool IsGICB3(this GameType type) => type == GameType.GI_CB3;
        public static bool IsGICB3Pre(this GameType type) => type == GameType.GI_CB3Pre;
        public static bool IsBH3(this GameType type) => type == GameType.BH3;
        public static bool IsZZZCB1(this GameType type) => type == GameType.ZZZ_CB1;
        public static bool IsZZZCB2(this GameType type) => type == GameType.ZZZ_CB2;
        public static bool IsZZZ(this GameType type) => type == GameType.ZZZ;
        public static bool IsSR(this GameType type) => type == GameType.SR;
        public static bool IsHNACB1(this GameType type) => type == GameType.HNA_CB1;
        public static bool IsHYGCB1(this GameType type) => type == GameType.HYG_CB1;
        public static bool IsNaraka(this GameType type) => type == GameType.Naraka;
        public static bool IsArknightsEndfield(this GameType type) => type == GameType.ArknightsEndfield;
        public static bool IsArknightsEndfieldCB3(this GameType type) => type == GameType.ArknightsEndfieldCB3;
        public static bool IsArknightsEndfieldCB2(this GameType type) => type == GameType.ArknightsEndfieldCB2;
        public static bool IsArknightsEndfieldCB1(this GameType type) => type == GameType.ArknightsEndfieldCB1;
        public static bool IsLoveAndDeepspace(this GameType type) => type == GameType.LoveAndDeepspace;
        public static bool IsExAstris(this GameType type) => type == GameType.ExAstris;
        public static bool IsRewindingCadence(this GameType type) => type == GameType.RewindingCadence;
        public static bool IsGIGroup(this GameType type) => type switch
        {
            GameType.GI or GameType.GI_Pack or GameType.GI_CB1 or GameType.GI_CB2 or GameType.GI_CB3 or GameType.GI_CB3Pre => true,
            _ => false,
        };

        public static bool IsGISubGroup(this GameType type) => type switch
        {
            GameType.GI or GameType.GI_CB2 or GameType.GI_CB3 or GameType.GI_CB3Pre => true,
            _ => false,
        };

        public static bool IsBH3Group(this GameType type) => type switch
        {
            GameType.BH3 or GameType.BH3Pre => true,
            _ => false,
        };

        public static bool IsSRGroup(this GameType type) => type switch
        {
            GameType.SR_CB2 or GameType.SR => true,
            _ => false,
        };

        public static bool IsArknightsEndfieldGroup(this GameType type) => type switch
        {
            GameType.ArknightsEndfieldCB2 or GameType.ArknightsEndfieldCB3 or GameType.ArknightsEndfield => true,
            _ => false,
        };
    }
}
