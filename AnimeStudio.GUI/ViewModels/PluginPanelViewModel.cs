using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AnimeStudio.App;
using AnimeStudio.GUI.Core.Tasks;
using AnimeStudio.GUI.Services;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed class PluginPanelViewModel : ToolViewModel
    {
        private readonly PluginPanel panel;
        private readonly IPluginHost host;

        public PluginPanelViewModel(PluginPanel panel, IPluginHost host) : base(IdOf(panel.Id), panel.Title)
        {
            this.panel = panel;
            this.host = host;
        }

        public static string IdOf(string panel) => $"Plugin.{panel}";

        public Control CreateView()
        {
            try
            {
                var view = panel.CreateView(host) as Control ?? throw new InvalidOperationException("it didn't return an Avalonia control");
                return new Panel { Children = { view, CreateNotice() } };
            }
            catch (Exception e)
            {
                Logger.Error($"The plugin panel {panel.Title} can't be shown", e);
                return new TextBlock { Text = $"This panel can't be shown: {e.Message}", Margin = new global::Avalonia.Thickness(8), TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
            }
        }

        private static Control CreateNotice() => new Border
        {
            Classes = { "notice" },
            Child = new TextBlock { [!TextBlock.TextProperty] = new Binding(nameof(Notice)), TextWrapping = global::Avalonia.Media.TextWrapping.Wrap },
            [!Control.IsVisibleProperty] = new Binding(nameof(Notice)) { Converter = ObjectConverters.IsNotNull },
        };
    }

    public sealed class PluginHost : IPluginHost
    {
        private readonly MainWindowViewModel shell;
        private readonly PluginInfo plugin;

        public PluginHost(MainWindowViewModel shell, PluginInfo plugin)
        {
            this.shell = shell;
            this.plugin = plugin;
            Panels = plugin.Panels.Select(x => new PluginPanelViewModel(x, this)).ToList();
        }

        public IReadOnlyList<PluginPanelViewModel> Panels { get; }
        public IReadOnlyList<PluginMenu> Menus => plugin.Menus;

        public string DataDirectory => Directory.CreateDirectory(Path.Combine(AppPaths.PluginDataDirectory, Path.GetFileNameWithoutExtension(plugin.FileName))).FullName;

        public Game Game => shell.Session.Game;
        public string GameVersion => shell.Session.GameVersion;
        public StudioContext Context => shell.Session.Context;
        public AssetCatalog Catalog => shell.Session.Catalog;
        public AssetRow Selected { get; private set; }
        public IReadOnlyList<AssetRow> SelectedRows => new List<AssetRow>(shell.AssetList.SelectedRows);

        public event Action GameChanged;
        public event Action CatalogChanged;
        public event Action SelectionChanged;

        public void SetStatus(string text) => shell.Session.Status.SetStatus(text);

        public void ShowNotice(string text)
        {
            SetStatus(text);
            foreach (var panel in Panels)
                panel.ShowNotice(text);
        }

        public Task ShowMessageAsync(string title, string message) => shell.Dialogs.ShowMessageAsync(title, message);

        public Task<bool> ConfirmAsync(string title, string message) => shell.Dialogs.ConfirmAsync(title, message);

        public async Task<string> PickFileAsync(string title, string fileType, params string[] patterns) =>
            (await shell.Dialogs.PickFilesAsync(title, false, null, new FileFilter(fileType, patterns)))?[0];

        public void ShowPanel(string id) => shell.Factory.Show(PluginPanelViewModel.IdOf(id));

        public Task RunAsync(string title, Action<CancellationToken> work) =>
            shell.RunTaskAsync(TaskKind.Plugin, title, task => Task.Run(() => work(task.Token), task.Token));

        public Task<bool> RunAsync(string title, Func<CancellationToken, Task> work, PluginTaskUse uses = PluginTaskUse.Nothing) =>
            shell.RunTaskAsync(uses switch
            {
                PluginTaskUse.ReadsAssets => TaskKind.Plugin,
                PluginTaskUse.ChangesAssets => TaskKind.PluginChange,
                _ => TaskKind.PluginAlone,
            }, title, task => Task.Run(() => work(task.Token), task.Token));

        public bool SkipsContainers => shell.Session.Settings.SkipContainer;

        public Task<int?> ResolveContainersAsync() => StudioTask.Current == null
            ? shell.ResolveContainersAsync()
            : throw new InvalidOperationException($"{nameof(ResolveContainersAsync)} has to be called after {nameof(RunAsync)}, not inside of it");

        internal void Start() => plugin.Start(this);

        internal void OnGameChanged() => Raise(GameChanged);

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

        // one that throws doesn't keep the others from hearing about it
        private static void Raise(Action handlers)
        {
            // what a plugin starts from here isn't a part of the task that is running
            var task = StudioTask.Current;
            StudioTask.Current = null;
            foreach (var handler in handlers?.GetInvocationList() ?? Array.Empty<Delegate>())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception e)
                {
                    Logger.Error($"Error in {handler.Method.DeclaringType?.Assembly.GetName().Name}", e);
                }
            }
            StudioTask.Current = task;
        }
    }
}
