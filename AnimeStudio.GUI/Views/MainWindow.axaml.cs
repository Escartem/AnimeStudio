using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using AnimeStudio.GUI.ViewModels;

namespace AnimeStudio.GUI.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            // the event of the submenus comes here too
            MapsMenu.SubmenuOpened += (_, e) =>
            {
                if (e.Source == MapsMenu)
                    ViewModel?.RefreshCabMaps();
            };
            AddHandler(DragDrop.DragOverEvent, OnDragOver);
            AddHandler(DragDrop.DropEvent, OnDrop);
            AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
            AddHandler(GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble);
            MainMenu.Closed += (_, _) => RestoreFocus();
        }

        private MainWindowViewModel ViewModel => DataContext as MainWindowViewModel;

        // a flyout is outside the window's tree
        protected override void OnDataContextChanged(System.EventArgs e)
        {
            base.OnDataContextChanged(e);
            TaskList.DataContext = ViewModel?.Tasks;
            if (ViewModel != null)
                PluginMenus.Attach(MainMenu, ViewModel.PluginHosts);
        }
        private IInputElement lastFocused;

        // closing a menu gives the focus back to the last control
        private void OnGotFocus(object sender, FocusChangedEventArgs e)
        {
            if (e.Source is Control control && control.FindAncestorOfType<Menu>(includeSelf: true) == null && control is not MenuItem)
                lastFocused = control;
        }

        private void RestoreFocus()
        {
            if (lastFocused is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } control)
                control.Focus();
            else
                DockControl.Focus();
        }

        private void OnExit(object sender, RoutedEventArgs e) => Close();

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.DragEffects = ViewModel is { IsWorking: false } && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private async void OnDrop(object sender, DragEventArgs e)
        {
            var paths = e.DataTransfer.TryGetFiles()?.Select(x => x.TryGetLocalPath()).Where(x => x != null).ToArray();
            if (paths?.Length > 0 && ViewModel is { IsWorking: false } vm)
                await vm.LoadPathsAsync(null, paths);
        }

        private bool RunShortcut(MainWindowViewModel vm, KeyEventArgs e)
        {
            var modifiers = e.KeyModifiers & ~KeyModifiers.Shift;
            if (modifiers != KeyModifiers.Control && modifiers != KeyModifiers.Meta)
                return false;
            var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            switch (e.Key)
            {
                case Key.O when shift: vm.LoadFolderCommand.Execute(null); return true;
                case Key.O: vm.LoadFileCommand.Execute(null); return true;
                case Key.E: vm.ExportCommand.Execute(shift ? "Filtered|Convert" : "Selected|Convert"); return true;
                case Key.F when !shift: return FocusSearch(vm, e.Source as Visual);
                default: return false;
            }
        }

        private static bool FocusSearch(MainWindowViewModel vm, Visual focused)
        {
            if (focused?.FindAncestorOfType<CodeView>(includeSelf: true) != null)
                return false;
            var search = focused?.GetVisualAncestors().OfType<UserControl>().Select(x => x.FindControl<TextBox>("Search")).FirstOrDefault(x => x != null);
            if (search != null)
            {
                search.Focus();
                search.SelectAll();
                return true;
            }
            vm.Factory.Show(ToolIds.AssetList);
            vm.AssetList.RequestSearch();
            return true;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (ViewModel is not { IsWorking: false } vm)
                return;
            if (RunShortcut(vm, e))
                e.Handled = true;
            if (e.Handled || e.Source is TextBox)
                return;
            if (vm.Preview.HandleKey(e.Key, e.KeyModifiers) && e.Key != Key.A)
                e.Handled = true;
        }

        protected override void OnOpened(System.EventArgs e)
        {
            base.OnOpened(e);
            var state = ViewModel?.Session.Settings.Window;
            if (state == null)
                return;
            Width = state.Width;
            Height = state.Height;
            if (state.Maximized)
                WindowState = global::Avalonia.Controls.WindowState.Maximized;
            StartAsync(ViewModel);
        }

        public string[] StartPaths { get; init; }

        private async void StartAsync(MainWindowViewModel vm)
        {
            await vm.WarnAboutPlatformAsync();
            var paths = StartPaths?.Where(x => File.Exists(x) || Directory.Exists(x)).Select(Path.GetFullPath).ToArray();
            if (paths?.Length > 0)
                await vm.LoadPathsAsync(null, paths);
            else
                await vm.RestoreGameStateAsync();
        }

        private bool closeConfirmed;
        private bool isClosing;

        // the dialog is async, the close is cancelled and done again after it
        private async void CloseAfterSavingAsync(MainWindowViewModel vm)
        {
            if (isClosing)
                return;
            isClosing = true;
            try
            {
                closeConfirmed = await vm.PrepareCloseAsync();
            }
            finally
            {
                isClosing = false;
                vm.RestartOnClose &= closeConfirmed;
            }
            if (closeConfirmed)
                Close();
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            if (!closeConfirmed && e.CloseReason == WindowCloseReason.WindowClosing && ViewModel is { } closing)
            {
                e.Cancel = true;
                CloseAfterSavingAsync(closing);
                return;
            }
            base.OnClosing(e);
            if (ViewModel is not { } vm)
                return;
            var state = vm.Session.Settings.Window;
            state.Maximized = WindowState == global::Avalonia.Controls.WindowState.Maximized;
            if (!state.Maximized)
            {
                state.Width = Width;
                state.Height = Height;
            }
            vm.OnClosing();
            if (vm.RestartOnClose)
                StartAgain();
        }

        private static void StartAgain()
        {
            // the new one writes the same log file
            Logger.FileLogging = false;
            var program = System.Environment.ProcessPath;
            var start = new ProcessStartInfo(program) { WorkingDirectory = System.Environment.CurrentDirectory };
            if (Path.GetFileNameWithoutExtension(program) == "dotnet")
                start.ArgumentList.Add(System.Environment.GetCommandLineArgs()[0]);
            try
            {
                Process.Start(start)?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                Logger.Error($"Unable to start {program} again: {e.Message}");
            }
        }
    }
}
