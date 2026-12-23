using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio.App
{
    // CreateView returns an avalonia control, called again when the panel moves to another window
    public sealed record PluginPanel(string Id, string Title, Func<IPluginHost, object> CreateView);

    // what a task of a plugin needs, it waits for the others that need the same
    public enum PluginTaskUse
    {
        Nothing,
        ReadsAssets,
        ChangesAssets,
    }

    // everything here is for the UI thread, except in RunAsync
    public interface IPluginHost
    {
        string DataDirectory { get; }

        Game Game { get; }
        // the one that was picked ("4.6"), null when it is found automatically
        string GameVersion { get; }
        event Action GameChanged;

        StudioContext Context { get; }
        AssetCatalog Catalog { get; }
        AssetRow Selected { get; }
        IReadOnlyList<AssetRow> SelectedRows { get; }

        event Action CatalogChanged;
        event Action SelectionChanged;

        void SetStatus(string text);

        void ShowNotice(string text);
        Task ShowMessageAsync(string title, string message);
        Task<bool> ConfirmAsync(string title, string message);
        // patterns like *.json, null when nothing is picked
        Task<string> PickFileAsync(string title, string fileType, params string[] patterns);
        void ShowPanel(string id);

        // null when another load stopped it. Not inside of RunAsync.
        Task<int?> ResolveContainersAsync();
        bool SkipsContainers { get; }

        // shows in the task list, assets have to be read through AssetIo
        Task RunAsync(string title, Action<CancellationToken> work);

        // on a worker thread, false when it was cancelled or failed
        Task<bool> RunAsync(string title, Func<CancellationToken, Task> work, PluginTaskUse uses = PluginTaskUse.Nothing);
    }
}
