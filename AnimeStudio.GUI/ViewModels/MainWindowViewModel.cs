using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using AnimeStudio.App;
using AnimeStudio.GUI.Docking;
using AnimeStudio.GUI.Services;
using AnimeStudio.GUI.Core;
using AnimeStudio.GUI.Core.Tasks;
using AnimeStudio.GUI.Core.Theming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;

namespace AnimeStudio.GUI.ViewModels
{
    public partial class MainWindowViewModel : ObservableObject
    {
        private readonly DispatcherTimer statusTimer;
        private int lastStatusVersion = -1;

        public StudioSession Session { get; }
        public DialogService Dialogs { get; }
        public DockFactory Factory { get; }
        public IReadOnlyList<ToolViewModel> Tools { get; }

        public SceneHierarchyViewModel SceneHierarchy { get; }
        public SceneHierarchyViewModel NameHierarchy { get; }
        public AssetListViewModel AssetList { get; }
        public AssetClassesViewModel AssetClasses { get; }
        public PreviewViewModel Preview { get; }
        public DumpViewModel Dump { get; }
        public LogViewModel Log { get; }
        public AssetBrowserViewModel AssetBrowser { get; }
        public SettingsViewModel SettingsPanel { get; }
        public GameViewModel Game { get; }
        public PluginsViewModel Plugins { get; }
        public AboutViewModel About { get; }
        public IReadOnlyList<PluginPanelViewModel> PluginPanels { get; }
        public bool HasPluginPanels => PluginPanels.Count > 0;
        internal IReadOnlyList<PluginHost> PluginHosts { get; }

        private const string ReadyText = "Ready to go";

        [ObservableProperty] private IRootDock layout;
        [ObservableProperty] private string title = BaseTitle;
        [ObservableProperty] private string statusText = ReadyText;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(HasErrors)), NotifyPropertyChangedFor(nameof(ErrorsText))] private int errorCount;

        public bool HasErrors => ErrorCount > 0;
        public string ErrorsText => ErrorCount == 1 ? "1 error" : $"{ErrorCount} errors";

        public TasksViewModel Tasks { get; }
        public ResourceUsageViewModel Resources { get; } = new();
        private readonly Window window;
        private TaskbarProgress taskbar;
        private bool taskbarTried;
        private int lastFinishedVersion = -1;
        private DateTime failedUntil;

        public bool IsWorking => Tasks.HasModal;

        // work started inside a task is part of it, false when it was refused, cancelled or failed
        public async Task<bool> RunTaskAsync(TaskKind kind, string title, Func<StudioTask, Task> work)
        {
            if (StudioTask.Current is { } current)
            {
                await work(current);
                return !current.IsCancellationRequested;
            }
            // asks before stopping an export, not before replacing a load
            var stopping = Tasks.Queue.WouldCancel(kind).Where(x => !x.Kind.Modal).ToList();
            if (stopping.Count > 0)
            {
                var list = string.Join(Environment.NewLine, stopping.Select(x => $"- {x.Title}{(x.State == TaskState.Queued ? " (queued)" : "")}"));
                if (!await Dialogs.ConfirmAsync("Stop running tasks ?", $"{title} replaces what is loaded, these tasks will be cancelled:{Environment.NewLine}{Environment.NewLine}{list}{Environment.NewLine}{Environment.NewLine}Continue ?"))
                    return false;
            }
            var task = Tasks.Queue.Enqueue(kind, title, work);
            Tasks.Refresh();
            await task.Completion;
            if (task.State == TaskState.Failed)
                Session.Status.SetStatus($"{title} failed, see the Log");
            else if (task.State == TaskState.Cancelled && Session.Status.Status == task.Status && !task.Status.Contains("cancelled"))
                Session.Status.SetStatus($"{title} cancelled");
            return task.State == TaskState.Completed;
        }

        public static string BaseTitle => $"AnimeStudio v{AnimeStudio.App.AppInfo.Version}";

        private StudioSettings Settings => Session.Settings;

        public MainWindowViewModel(StudioSession session, Window window)
        {
            Session = session;
            this.window = window;
            Dialogs = new DialogService(window);
            Tasks = new TasksViewModel(new TaskQueue());
            Tasks.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(TasksViewModel.HasModal))
                    return;
                OnPropertyChanged(nameof(IsWorking));
                Factory.SetFloatingEnabled(!IsWorking);
            };

            Logger.Default = new AppLogger(session.Status);
            session.Initialize();
            session.Status.ShowErrorMessages = false;
            AppLogger.ShowConsole(Settings.EnableConsole);
            ThemeManager.Load();
            ThemeManager.Apply(Settings.Theme);

            SceneHierarchy = new SceneHierarchyViewModel(session, ToolIds.SceneHierarchy, "Scene Hierarchy", x => x.Scene);
            NameHierarchy = new SceneHierarchyViewModel(session, ToolIds.NameHierarchy, "GameObjects", x => x.Names);
            AssetList = new AssetListViewModel(session);
            AssetClasses = new AssetClassesViewModel(session);
            Preview = new PreviewViewModel(session);
            Dump = new DumpViewModel(session);
            Log = new LogViewModel(session);
            AssetBrowser = new AssetBrowserViewModel(session);
            SettingsPanel = new SettingsViewModel(session);
            Game = new GameViewModel(session);
            Plugins = new PluginsViewModel();
            About = new AboutViewModel(session);
            PluginHosts = PluginManager.Loaded.Select(x => new PluginHost(this, x)).ToList();
            PluginPanels = PluginHosts.SelectMany(x => x.Panels).DistinctBy(x => x.Id).ToList();
            Tools = new ToolViewModel[] { SceneHierarchy, NameHierarchy, AssetList, AssetClasses, Preview, Dump, Log, AssetBrowser, SettingsPanel, Game, Plugins, About }.Concat(PluginPanels).ToArray();

            foreach (var tool in Tools)
                tool.Shell = this;
            SceneHierarchy.ChecksChanged += NameHierarchy.RefreshAllChecks;
            NameHierarchy.ChecksChanged += SceneHierarchy.RefreshAllChecks;
            AssetList.RowSelected += row =>
            {
                Preview.Show(row);
                Dump.Show(row);
                foreach (var host in PluginHosts)
                    host.OnSelected(row);
            };
            Log.Cleared += () => ErrorCount = 0;
            Game.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(GameViewModel.ShortName))
                    return;
                foreach (var host in PluginHosts)
                    host.OnGameChanged();
            };

            RefreshRecentLoads();
            RefreshCabMaps();
            Game.Refresh();

            Factory = new DockFactory(Tools);
            Factory.SetFloatingOnTop(Settings.FloatingPanelsOnTop);
            ApplyLayout(Settings.DockLayout);

            statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => PollStatus());
            statusTimer.Start();
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var host in PluginHosts)
                    host.Start();
            }, DispatcherPriority.Background);
        }

        private void ApplyLayout(DockLayoutState state)
        {
            var root = Factory.Build(state ?? DockFactory.DefaultLayout());
            Factory.InitLayout(root);
            Layout = root;
        }

        [RelayCommand]
        private void DockFloating() => Factory.DockFloating();

        [RelayCommand]
        private void ResetLayout()
        {
            Settings.DockLayout = null;
            Session.SaveSettings();
            ApplyLayout(null);
        }

        [RelayCommand]
        private void ShowTool(string id) => Factory.Show(id);

        [RelayCommand]
        private void ShowSettings(SettingsTab tab)
        {
            SettingsPanel.SelectedTab = (int)tab;
            Factory.Show(ToolIds.Settings);
        }

        public bool RestartOnClose { get; set; }

        internal void Restart()
        {
            RestartOnClose = true;
            window.Close();
        }

        public void OnClosing()
        {
            statusTimer.Stop();
            Tasks.Queue.CancelAll();
            Resources.Dispose();
            Session.Abort();
            Settings.DockLayout = Factory.Capture();
            Session.SaveSettings();
            Preview.Dispose();
        }

        private void PollStatus()
        {
            var status = Session.Status;
            if (status.Version != lastStatusVersion)
            {
                lastStatusVersion = status.Version;
                StatusText = string.IsNullOrEmpty(status.Status) ? ReadyText : status.Status;
            }
            Tasks.Refresh();
            UpdateTaskbar();
            var errors = Log.Drain(status);
            if (errors > 0)
            {
                if (ErrorCount == 0 && Settings.ShowErrorMessages)
                    Factory.Show(ToolIds.Log);
                ErrorCount += errors;
            }
        }

        private void UpdateTaskbar()
        {
            if (taskbar == null && !taskbarTried && window.IsVisible)
            {
                taskbarTried = true;
                taskbar = TaskbarProgress.Create(window);
            }
            if (taskbar == null)
                return;
            if (Tasks.Queue.Version != lastFinishedVersion)
            {
                lastFinishedVersion = Tasks.Queue.Version;
                if (Tasks.Finished.FirstOrDefault() is { IsFailed: true } last && (DateTime.Now - last.Task.FinishedAt).TotalSeconds < 1)
                    failedUntil = DateTime.Now.AddSeconds(4);
            }
            taskbar.Update(Tasks.HasActive, Tasks.OverallProgress, failed: DateTime.Now < failedUntil);
        }

        [RelayCommand]
        private void ShowErrors()
        {
            Factory.Show(ToolIds.Log);
            Log.ShowLastError();
        }
    }
}
