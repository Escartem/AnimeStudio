using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using AnimeStudio.GUI.ViewModels;
using AnimeStudio.GUI.Views;
using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI
{
    public partial class App : Application
    {
        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            Services.CrashHandler.InstallDispatcher();
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var window = new MainWindow { StartPaths = desktop.Args };
                window.DataContext = new MainWindowViewModel(new StudioSession(), window);
                desktop.MainWindow = window;
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
