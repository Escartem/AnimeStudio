using System;

namespace AnimeStudio
{
    public sealed class UnityCNGames : IGameModule
    {
        public void Register(GameRegistry registry)
        {
            var hooks = new UnityCNHooks();
            foreach (var entry in UnityCNManager.ReadJson())
            {
                string enumName = entry[0];
                string name = entry[1];
                string key = entry[2];

                GameType type = Enum.TryParse(enumName, out GameType parsed) ? parsed : GameType.UnityCN;

                registry.Add(new UnityCNGame(type, new(name, key), GameCategory.Other) { Hooks = hooks });
            }

            registry.Add(new UnityCNGame(GameType.UnityCNCustomKey, new("UnityCN Custom Key", ""), GameCategory.Unity) { Hooks = hooks, AsksForKey = true });
        }
    }
}
