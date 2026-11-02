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
            Services.CrashHandler.Install();
            AnimeStudio.App.NativeProbing.Install();
            // Invariant numbers everywhere (0.25, not 0,25), like the rest of the tool.
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = new CultureInfo("en-US");
            // Big asset maps keep hundreds of MB alive; avoid blocking full collections that freeze the UI.
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            // Floating panels close with the main window (their owner, see FloatingWindow).
            Dock.Settings.DockSettings.CloseFloatingWindowsOnMainWindowClose = true;
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = RenderingModes() })
            .LogToTrace();

        // OpenGL first: with ANGLE every menu and popup gets its own GPU surface (300 MB to 800 MB while clicking around).
        // ANIMESTUDIO_RENDER=angle or software picks another mode if a driver has trouble with OpenGL.
        private static Win32RenderingMode[] RenderingModes() => Environment.GetEnvironmentVariable("ANIMESTUDIO_RENDER")?.ToLowerInvariant() switch
        {
            "angle" => new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Software },
            "software" => new[] { Win32RenderingMode.Software },
            _ => new[] { Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl, Win32RenderingMode.Software },
        };
    }
}
