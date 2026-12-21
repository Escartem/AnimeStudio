namespace AnimeStudio
{
    public sealed class UnityCNGames : IGameModule
    {
        private const string CustomKeyId = "UnityCNCustomKey";

        public void Register(GameRegistry registry)
        {
            var hooks = new UnityCNHooks();
            foreach (var key in UnityCNManager.Keys)
            {
                // the user writes them, a row can be unfinished or use the ID of another game
                if (key.IsComplete && key.Id != CustomKeyId && !registry.Contains(key.Id))
                    registry.Add(new UnityCNGame(key.Id, new(key.Name, key.Key)) { Hooks = hooks });
            }

            registry.Add(new UnityCNGame(CustomKeyId, new("UnityCN Custom Key", ""), GameCategory.Unity) { Hooks = hooks, AsksForKey = true });
        }
    }
}
