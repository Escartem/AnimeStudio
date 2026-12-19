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
        public override void Initialize()
        {
            // The fade of Dock often stops at 0.85, the panel then stays half transparent
            Dock.Controls.DeferredContentControl.DeferredContentPresentationSettings.RevealDuration = System.TimeSpan.Zero;
            AvaloniaXamlLoader.Load(this);
        }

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
