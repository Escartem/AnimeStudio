using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using AnimeStudio.GUI.Avalonia.ViewModels;
using AnimeStudio.GUI.Avalonia.Views;
using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia
{
    public partial class App : Application
    {
        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            Services.CrashHandler.InstallDispatcher();
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var window = new MainWindow();
                window.DataContext = new MainWindowViewModel(new StudioSession(), window);
                desktop.MainWindow = window;
            }
            base.OnFrameworkInitializationCompleted();
        }

        public static void ApplyTheme(GuiColorTheme theme)
        {
            Current.RequestedThemeVariant = theme switch
            {
                GuiColorTheme.Dark => ThemeVariant.Dark,
                GuiColorTheme.Light => ThemeVariant.Light,
                _ => ThemeVariant.Default,
            };
        }
    }
}
