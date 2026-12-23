using System.Collections.Generic;

namespace AnimeStudio
{
    // the path of a container that is only a number in the game files, null when it isn't known
    public delegate string ContainerFinder(string container, string sourcePath);

    public interface IContainerNames
    {
        bool Supports(Game game);

        // null while there are no names. It is called for every asset and always has to give the same answers,
        // so other names need another one.
        ContainerFinder GetFinder();

        void Load(string path);
    }

    public static class ContainerNames
    {
        private static readonly List<IContainerNames> added = new();

        public static bool Any => added.Count > 0;

        public static void Add(IContainerNames names) => added.Add(names);

        public static IContainerNames For(Game game) => added.Find(x => x.Supports(game));
    }
}
