namespace AnimeStudio
{
    public record UnityCNGame : Game
    {
        public UnityCN.Entry Key { get; set; }
        public bool AsksForKey { get; init; }

        public UnityCNGame(string id, UnityCN.Entry key, GameCategory category = GameCategory.Other) : base(id, key.Name, category)
        {
            Key = key;
        }
    }
}
