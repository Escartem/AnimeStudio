using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio.App
{
    // CreateView returns an avalonia control, called again when the panel moves to another window
    public sealed record PluginPanel(string Id, string Title, Func<IPluginHost, object> CreateView);

    // everything here is for the UI thread, except in RunAsync
    public interface IPluginHost
    {
        StudioContext Context { get; }
        AssetCatalog Catalog { get; }
        AssetRow Selected { get; }
        IReadOnlyList<AssetRow> SelectedRows { get; }

        event Action CatalogChanged;
        event Action SelectionChanged;

        void SetStatus(string text);

        // shows in the task list, assets have to be read through AssetIo
        Task RunAsync(string title, Action<CancellationToken> work);
    }
}
