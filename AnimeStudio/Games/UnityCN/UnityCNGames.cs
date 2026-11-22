namespace AnimeStudio
{
    public sealed class UnityCNGames : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            var hooks = new UnityCNHooks();
            foreach (var entry in UnityCNManager.ReadJson())
            {
                // the user edits the IDs, keep them unique
                var id = entry[0];
                for (int i = 2; registry.Contains(id); i++)
                    id = $"{entry[0]}_{i}";
                registry.Add(new UnityCNGame(id, new(entry[1], entry[2])) { Hooks = hooks });
            }

            registry.Add(new UnityCNGame("UnityCNCustomKey", new("UnityCN Custom Key", ""), GameCategory.Unity) { Hooks = hooks, AsksForKey = true });
        }
    }
}
