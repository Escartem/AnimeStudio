using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Core.Tasks;
using Avalonia.Controls;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed class PluginPanelViewModel : ToolViewModel
    {
        private readonly PluginPanel panel;
        private readonly IPluginHost host;

        public PluginPanelViewModel(PluginPanel panel, IPluginHost host) : base($"Plugin.{panel.Id}", panel.Title)
        {
            this.panel = panel;
            this.host = host;
        }

        public Control CreateView()
        {
            try
            {
                return panel.CreateView(host) as Control ?? throw new InvalidOperationException("it didn't return an Avalonia control");
            }
            catch (Exception e)
            {
                Logger.Error($"The plugin panel {panel.Title} can't be shown", e);
                return new TextBlock { Text = $"This panel can't be shown: {e.Message}", Margin = new global::Avalonia.Thickness(8), TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
            }
        }
    }

    public sealed class PluginHost : IPluginHost
    {
        private readonly MainWindowViewModel shell;

        public PluginHost(MainWindowViewModel shell) => this.shell = shell;

        public StudioContext Context => shell.Session.Context;
        public AssetCatalog Catalog => shell.Session.Catalog;
        public AssetRow Selected { get; private set; }
        public IReadOnlyList<AssetRow> SelectedRows => new List<AssetRow>(shell.AssetList.SelectedRows);

        public event Action CatalogChanged;
        public event Action SelectionChanged;

        public void SetStatus(string text) => shell.Session.Status.SetStatus(text);

        public Task RunAsync(string title, Action<CancellationToken> work) =>
            shell.RunTaskAsync(TaskKind.Plugin, title, task => Task.Run(() => work(task.Token), task.Token));

        internal void OnCatalogChanged()
        {
            Selected = null;
            Raise(CatalogChanged);
            Raise(SelectionChanged);
        }

        internal void OnSelected(AssetRow row)
        {
            Selected = row;
            Raise(SelectionChanged);
        }

        // one plugin that throws doesn't keep the others from hearing about it
        private static void Raise(Action handlers)
        {
            foreach (var handler in handlers?.GetInvocationList() ?? Array.Empty<Delegate>())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception e)
                {
                    Logger.Error($"Error in a panel of {handler.Method.DeclaringType?.Assembly.GetName().Name}", e);
                }
            }
        }
    }
}
