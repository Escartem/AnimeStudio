using System;

namespace AnimeStudio
{
    // old IDs, still stored in asset maps and states so older versions can open them, new games don't go here
    public static class GameNumbers
    {
        private static readonly string[] ids =
        {
            "Normal", "UnityCN", "GI", "GI_Pack", "GI_CB1", "GI_CB2",
            "GI_CB3", "GI_CB3Pre", "BH3", "BH3Pre", "BH3PrePre", "SR",
            "SR_CB2", "ZZZ", "ZZZ_CB1", "ZZZ_CB2", "HNA_CB1", "HYG_CB1",
            "TOT", "Naraka", "EnsembleStars", "OPFP", "FakeHeader", "FantasyOfWind",
            "ShiningNikki", "HelixWaltz2", "NetEase", "AnchorPanic", "DreamscapeAlbireo", "ImaginaryFest",
            "AliceGearAegis", "ProjectSekai", "CodenameJump", "GirlsFrontline", "Reverse1999", "ArknightsEndfield",
            "ArknightsEndfieldCB3", "ArknightsEndfieldCB2", "ArknightsEndfieldCB1", "Arknights", "JJKPhantomParade", "MuvLuvDimensions",
            "PartyAnimals", "LoveAndDeepspace", "SchoolGirlStrikers", "ExAstris", "PerpetualNovelty", "PGR_GLB_KR",
            "PGR_CN_JP_TW", "Archeland_KalpaOfUniverse", "Archeland_1114", "NeuralCloud", "NeuralCloudCN", "HiganEruthyll",
            "WhiteCord", "Mecharashi", "CastlevaniaMoonNightFantasy", "HYSXZY", "DoulaContinent", "BlessGlobal",
            "Starside", "ResonanceSoltice", "OblivionOverride", "Dawnlands", "BB", "DynastyLegends2",
            "EvernightCN", "XintianlongBabu", "FrostpunkBeyondTheIce", "CatFantasy", "UnityCNCustomKey", "RewindingCadence",
            "AzurPromiliaCBT2", "AFKJourney",
        };

        public static int Of(string id) => Array.IndexOf(ids, id);

        public static string IdOf(int number) => number >= 0 && number < ids.Length ? ids[number] : null;
    }
}
