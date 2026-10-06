using System.ComponentModel;
using Avalonia.Controls;
using AnimeStudio.GUI.Avalonia.ViewModels;

namespace AnimeStudio.GUI.Avalonia.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private MainWindowViewModel ViewModel => DataContext as MainWindowViewModel;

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
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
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
