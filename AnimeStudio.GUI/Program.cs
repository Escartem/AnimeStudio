using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace AnimeStudio.GUI
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            Services.CrashHandler.Install();
            AnimeStudio.App.NativeProbing.Install();
            try
            {
                AnimeStudio.App.NativeProbing.Load("libSkiaSharp", "libHarfBuzzSharp");
            }
            catch (DllNotFoundException e)
            {
                Services.CrashHandler.NativeMessage(e.Message, "AnimeStudio");
                Environment.ExitCode = 1;
                return;
            }
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            // big asset maps take hundreds of MB, a full collection would freeze the UI
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            Dock.Settings.DockSettings.CloseFloatingWindowsOnMainWindowClose = true;
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = RenderingModes() })
            .LogToTrace();

        // with ANGLE every menu and popup has its own GPU surface, memory goes from 300 to 800 MB
        private static Win32RenderingMode[] RenderingModes() => Environment.GetEnvironmentVariable("ANIMESTUDIO_RENDER")?.ToLowerInvariant() switch
        {
            "angle" => new[] { Win32RenderingMode.AngleEgl, Win32RenderingMode.Software },
            "software" => new[] { Win32RenderingMode.Software },
            _ => new[] { Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl, Win32RenderingMode.Software },
        };
    }
}
