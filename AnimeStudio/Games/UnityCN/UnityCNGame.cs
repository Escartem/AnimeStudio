namespace AnimeStudio
{
    public record UnityCNGame : Game
    {
        public UnityCN.Entry Key { get; set; }
        public bool AsksForKey { get; init; }

        public UnityCNGame(GameType type, UnityCN.Entry key, GameCategory category = GameCategory.Other) : base(type, key.Name, category)
        {
            Key = key;
        }
    }
}
