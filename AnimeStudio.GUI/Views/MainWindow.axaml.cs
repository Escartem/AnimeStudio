using System.Linq;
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
            CabMapMenu.SubmenuOpened += (_, _) => ViewModel?.RefreshCabMaps();
            AiMenu.SubmenuOpened += (_, _) => ViewModel?.RefreshAiVersions();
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

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Source is TextBox || ViewModel is not { IsWorking: false } vm)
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

        private static async void StartAsync(MainWindowViewModel vm)
        {
            await vm.WarnAboutPlatformAsync();
            await vm.RestoreGameStateAsync();
        }

        private bool closeConfirmed;

        // the dialog is async, the close is cancelled and done again after it
        private async void CloseAfterSavingAsync(MainWindowViewModel vm)
        {
            if (!await vm.PrepareCloseAsync())
                return;
            closeConfirmed = true;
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
        }
    }
}
