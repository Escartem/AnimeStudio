using System;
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
        private bool showingError;

        public StudioSession Session { get; }
        public DialogService Dialogs { get; }
        public DockFactory Factory { get; }
        public IReadOnlyList<ToolViewModel> Tools { get; }

        public SceneHierarchyViewModel SceneHierarchy { get; }
        public AssetListViewModel AssetList { get; }
        public AssetClassesViewModel AssetClasses { get; }
        public PreviewViewModel Preview { get; }
        public DumpViewModel Dump { get; }
        public LogViewModel Log { get; }
        public AssetBrowserViewModel AssetBrowser { get; }
        public ExportOptionsViewModel ExportOptions { get; }
        public GameViewModel Game { get; }
        public AboutViewModel About { get; }

        [ObservableProperty] private IRootDock layout;
        [ObservableProperty] private string title = BaseTitle;
        [ObservableProperty] private string statusText = "Ready to go";
        [ObservableProperty] private int progress;

        public static string BaseTitle => $"AnimeStudio v{typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString(3)}";

        private StudioSettings Settings => Session.Settings;

        public MainWindowViewModel(StudioSession session, Window window)
        {
            Session = session;
            Dialogs = new DialogService(window);

            Logger.Default = new AppLogger(session.Status, () => Settings.EnableConsole);
            session.Initialize();
            AppLogger.ShowConsole(Settings.EnableConsole);
            App.ApplyTheme(Settings.Theme);

            SceneHierarchy = new SceneHierarchyViewModel(session);
            AssetList = new AssetListViewModel(session);
            AssetClasses = new AssetClassesViewModel(session);
            Preview = new PreviewViewModel(session);
            Dump = new DumpViewModel(session);
            Log = new LogViewModel(session);
            AssetBrowser = new AssetBrowserViewModel(session);
            ExportOptions = new ExportOptionsViewModel(session);
            Game = new GameViewModel(session);
            About = new AboutViewModel(session);
            Tools = new ToolViewModel[] { SceneHierarchy, AssetList, AssetClasses, Preview, Dump, Log, AssetBrowser, ExportOptions, Game, About };

            foreach (var tool in Tools)
                tool.Shell = this;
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
                StatusText = status.Status;
                Progress = status.ProgressValue;
            }
            Log.Drain(status);
            ShowPendingErrors();
        }

        private async void ShowPendingErrors()
        {
            if (showingError || Session.Status.PendingErrors.IsEmpty)
                return;
            var errors = new List<string>();
            while (Session.Status.PendingErrors.TryDequeue(out var error))
                errors.Add(error);
            showingError = true;
            try
            {
                var text = errors.Count == 1 ? errors[0] : $"{errors[0]}\n\n... and {errors.Count - 1} more errors, see the Log panel.";
                await Dialogs.ShowMessageAsync("Error", text);
            }
            finally
            {
                showingError = false;
            }
        }
    }
}
