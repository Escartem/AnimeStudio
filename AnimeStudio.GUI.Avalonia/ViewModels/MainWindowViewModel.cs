using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using AnimeStudio.GUI.Avalonia.Docking;
using AnimeStudio.GUI.Avalonia.Services;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;

namespace AnimeStudio.GUI.Avalonia.ViewModels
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
        public ExportOptionsViewModel ExportOptions { get; }
        public GameViewModel Game { get; }
        public UnityCNKeysViewModel UnityCNKeys { get; }
        public AboutViewModel About { get; }

        private const string ReadyText = "Ready to go";

        [ObservableProperty] private IRootDock layout;
        [ObservableProperty] private string title = BaseTitle;
        [ObservableProperty] private string statusText = ReadyText;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBusy))] private int progress;

        public bool IsBusy => Progress > 0 && Progress < 100;

        // Files of a multi-file load, above the bar of the current step. Hidden for a single item.
        [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOverall))] private int overallTotal;
        [ObservableProperty] private int overallValue;
        [ObservableProperty] private string overallText;

        public bool HasOverall => OverallTotal > 1;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(HasErrors))] private int errorCount;

        public bool HasErrors => ErrorCount > 0;

        // Title of the long operation shown over the panels, null when idle.
        [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWorking))] private string busyTitle;
        [ObservableProperty] private string busyElapsed;
        private System.Diagnostics.Stopwatch busyClock;

        public bool IsWorking => BusyTitle != null;

        public async Task RunBusyAsync(string title, Func<Task> work)
        {
            if (IsWorking)
            {
                await work();
                return;
            }
            BusyTitle = title;
            BusyElapsed = "0:00";
            busyClock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await work();
            }
            finally
            {
                busyClock = null;
                BusyTitle = null;
            }
        }

        public static string BaseTitle => $"AnimeStudio v{AnimeStudio.App.AppInfo.Version}";

        private StudioSettings Settings => Session.Settings;

        public MainWindowViewModel(StudioSession session, Window window)
        {
            Session = session;
            Dialogs = new DialogService(window);

            Logger.Default = new AppLogger(session.Status, () => Settings.EnableConsole);
            session.Initialize();
            session.Status.ShowErrorMessages = false;
            AppLogger.ShowConsole(Settings.EnableConsole);
            App.ApplyTheme(Settings.Theme);

            SceneHierarchy = new SceneHierarchyViewModel(session, ToolIds.SceneHierarchy, "Scene Hierarchy", x => x.Scene);
            NameHierarchy = new SceneHierarchyViewModel(session, ToolIds.NameHierarchy, "GameObjects", x => x.Names);
            AssetList = new AssetListViewModel(session);
            AssetClasses = new AssetClassesViewModel(session);
            Preview = new PreviewViewModel(session);
            Dump = new DumpViewModel(session);
            Log = new LogViewModel(session);
            AssetBrowser = new AssetBrowserViewModel(session);
            ExportOptions = new ExportOptionsViewModel(session);
            Game = new GameViewModel(session);
            UnityCNKeys = new UnityCNKeysViewModel(session);
            About = new AboutViewModel(session);
            Tools = new ToolViewModel[] { SceneHierarchy, NameHierarchy, AssetList, AssetClasses, Preview, Dump, Log, AssetBrowser, ExportOptions, Game, UnityCNKeys, About };

            foreach (var tool in Tools)
                tool.Shell = this;
            SceneHierarchy.ChecksChanged += NameHierarchy.RefreshAllChecks;
            NameHierarchy.ChecksChanged += SceneHierarchy.RefreshAllChecks;
            AssetList.RowSelected += row =>
            {
                Preview.Show(row);
                Dump.Show(row);
            };
            session.Context.RequestAssemblyFolder = RequestAssemblyFolder;

            InitializeOptions();
            Game.Refresh();

            Factory = new DockFactory(Tools);
            ApplyLayout(Settings.DockLayout);

            statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => PollStatus());
            statusTimer.Start();
        }

        private void ApplyLayout(DockLayoutState state)
        {
            var root = Factory.Build(state ?? DockFactory.DefaultLayout());
            Factory.InitLayout(root);
            Layout = root;
        }

        [RelayCommand]
        private void ResetLayout()
        {
            Settings.DockLayout = null;
            Session.SaveSettings();
            ApplyLayout(null);
        }

        [RelayCommand]
        private void ShowTool(string id) => Factory.Show(id);

        public void OnClosing()
        {
            statusTimer.Stop();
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
                Progress = status.ProgressValue;
                var (current, total) = status.Overall;
                OverallTotal = total;
                OverallValue = current;
                OverallText = total > 1 ? $"File {Math.Min(current + 1, total)} of {total}" : null;
            }
            if (busyClock != null)
                BusyElapsed = busyClock.Elapsed.ToString(busyClock.Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
            var errors = Log.Drain(status);
            if (errors > 0)
            {
                if (ErrorCount == 0 && Settings.ShowErrorMessages)
                    Factory.Show(ToolIds.Log);
                ErrorCount += errors;
            }
        }

        [RelayCommand]
        private void ShowErrors()
        {
            ErrorCount = 0;
            Factory.Show(ToolIds.Log);
        }
    }
}
