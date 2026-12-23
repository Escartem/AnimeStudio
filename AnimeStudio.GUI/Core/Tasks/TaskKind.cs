using System;

namespace AnimeStudio.GUI.Core.Tasks
{
    // tasks writing a resource wait for the others using it, readers run together
    [Flags]
    public enum TaskResource
    {
        None = 0,
        Assets = 1,
        Maps = 2,
        Game = 4,
        Output = 8,
        Browser = 16,
    }

    // Supersedes: users of these are cancelled when the task is queued, Modal: covers the panels, Brief: not listed once finished
    public sealed record TaskKind(string Name, TaskResource Reads, TaskResource Writes, TaskResource Supersedes = TaskResource.None, bool Modal = false, bool Brief = false)
    {
        public static readonly TaskKind AssetList = new("Asset list", TaskResource.Assets | TaskResource.Maps, TaskResource.None, Modal: true, Brief: true);
        public static readonly TaskKind Measure = new("Measure", TaskResource.None, TaskResource.None, Brief: true);
        public static readonly TaskKind Load = new("Load", TaskResource.Game | TaskResource.Maps, TaskResource.Assets, TaskResource.Assets, Modal: true);
        public static readonly TaskKind RestoreState = new("Restore state", TaskResource.None, TaskResource.Assets | TaskResource.Game, TaskResource.Assets, Modal: true);
        public static readonly TaskKind Reset = new("Reset", TaskResource.None, TaskResource.Assets | TaskResource.Maps | TaskResource.Browser, TaskResource.Assets, Modal: true);
        public static readonly TaskKind Unload = new("Unload", TaskResource.None, TaskResource.Assets, TaskResource.Assets, Modal: true);
        public static readonly TaskKind SaveState = new("Save state", TaskResource.Assets, TaskResource.None);
        public static readonly TaskKind SaveOnClose = new("Save state", TaskResource.Assets, TaskResource.None, Modal: true);
        public static readonly TaskKind Export = new("Export", TaskResource.Assets, TaskResource.Output);
        public static readonly TaskKind Plugin = new("Plugin", TaskResource.Assets, TaskResource.None);
        public static readonly TaskKind PluginAlone = new("Plugin", TaskResource.None, TaskResource.None);
        public static readonly TaskKind PluginChange = new("Plugin", TaskResource.None, TaskResource.Assets);
        public static readonly TaskKind Hashes = new("Hashes", TaskResource.Assets, TaskResource.None);
        public static readonly TaskKind Extract = new("Extract", TaskResource.Game, TaskResource.Output);
        public static readonly TaskKind CabMap = new("CAB map", TaskResource.None, TaskResource.Maps);
        public static readonly TaskKind BuildMaps = new("Build maps", TaskResource.Game, TaskResource.Maps | TaskResource.Output);
        public static readonly TaskKind Containers = new("Containers", TaskResource.None, TaskResource.Assets, Brief: true);
        public static readonly TaskKind AssetMap = new("Asset map", TaskResource.None, TaskResource.Browser);
        public static readonly TaskKind BrowserExport = new("Browser export", TaskResource.Browser | TaskResource.Game, TaskResource.Assets | TaskResource.Output, TaskResource.Assets, Modal: true);

        public TaskResource Uses => Reads | Writes;

        public bool ConflictsWith(TaskKind other) => (Writes & other.Uses) != 0 || (other.Writes & Uses) != 0;
    }
}
