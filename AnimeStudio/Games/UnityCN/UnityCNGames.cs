namespace AnimeStudio
{
    public sealed class UnityCNGames : IGameModule
    {
        private const string CustomKeyId = "UnityCNCustomKey";

        public void Register(GameRegistry registry)
        {
            var hooks = new UnityCNHooks();
            foreach (var entry in UnityCNManager.ReadJson())
            {
                // the user edits the IDs, keep them unique
                var id = entry[0];
                for (int i = 2; registry.Contains(id) || id == CustomKeyId; i++)
                    id = $"{entry[0]}_{i}";
                registry.Add(new UnityCNGame(id, new(entry[1], entry[2])) { Hooks = hooks });
            }

            registry.Add(new UnityCNGame(CustomKeyId, new("UnityCN Custom Key", ""), GameCategory.Unity) { Hooks = hooks, AsksForKey = true });
        }
    }
}
