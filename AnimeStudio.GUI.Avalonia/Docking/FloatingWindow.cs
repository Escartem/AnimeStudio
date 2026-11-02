using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dock.Avalonia.Controls;

namespace AnimeStudio.GUI.Avalonia.Docking
{
    // The window of a floating panel, owned by the main window: Windows keeps an owned window above its owner, so a
    // panel can't fall behind the app, and it minimizes and restores with it instead of having its own taskbar button.
    // It has the system title bar to move and resize it by: docked panels show no title, only their tabs.
    internal sealed partial class FloatingWindow : HostWindow
    {
        private const int OwnerIndex = -8;

        [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static partial nint SetWindowLongPtr(nint window, int index, nint value);

        private const int ImmersiveDarkMode = 20;

        [LibraryImport("dwmapi.dll")]
        private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

        protected override Type StyleKeyOverride => typeof(HostWindow);

        public FloatingWindow()
        {
            ShowInTaskbar = false;
            UseSystemTitleBar();
            ActualThemeVariantChanged += (_, _) => MatchTitleBarTheme();
        }

        // The system title bar is light unless asked otherwise, follow the app's theme.
        private void MatchTitleBarTheme()
        {
            if (!OperatingSystem.IsWindows() || TryGetPlatformHandle()?.Handle is not { } handle)
                return;
            var dark = ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark ? 1 : 0;
            DwmSetWindowAttribute(handle, ImmersiveDarkMode, ref dark, sizeof(int));
        }

        private void UseSystemTitleBar()
        {
            WindowDecorations = global::Avalonia.Controls.WindowDecorations.Full;
            ExtendClientAreaToDecorationsHint = false;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            UseSystemTitleBar();
            MatchTitleBarTheme();
            var main = (global::Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            if (main == null || main == this || !OperatingSystem.IsWindows())
                return;
            if (TryGetPlatformHandle()?.Handle is { } own && main.TryGetPlatformHandle()?.Handle is { } owner)
                SetWindowLongPtr(own, OwnerIndex, owner);
        }
    }
}
