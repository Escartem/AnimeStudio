using System;
using System.Globalization;
using Avalonia;

namespace AnimeStudio.GUI.Avalonia
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            AnimeStudio.App.NativeProbing.Install();
            // Invariant numbers everywhere (0.25, not 0,25), like the rest of the tool.
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = new CultureInfo("en-US");
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
    }
}
