using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dock.Avalonia.Controls;

namespace AnimeStudio.GUI.Docking
{
    // with KeepOnTop it is owned by the main window: always above it, minimized with it and not in the taskbar
    internal sealed partial class FloatingWindow : HostWindow
    {
        private const int OwnerIndex = -8;

        [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static partial nint SetWindowLongPtr(nint window, int index, nint value);

        private const uint NoSize = 1, NoMove = 2, NoActivate = 0x10;

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

        public static bool KeepOnTop { get; set; } = true;

        protected override Type StyleKeyOverride => typeof(HostWindow);

        public FloatingWindow()
        {
            UseDrawnTitleBar();
            ShowInTaskbar = !KeepOnTop;
        }

        // local values, the HostWindow theme hides the title bar when there is only one tool
        private void UseDrawnTitleBar()
        {
            WindowDecorations = global::Avalonia.Controls.WindowDecorations.Full;
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 26;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == WindowDecorationMarginProperty || change.Property == IsToolWindowProperty)
                Padding = IsToolWindow ? WindowDecorationMargin : default;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            UseDrawnTitleBar();
            if (MainWindow is { } main && main != this)
                Icon = main.Icon;
            ApplyKeepOnTop();
        }

        private static Window MainWindow =>
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

        public void ApplyKeepOnTop()
        {
            ShowInTaskbar = !KeepOnTop;
            if (!OperatingSystem.IsWindows() || TryGetPlatformHandle()?.Handle is not { } own)
                return;
            nint owner = 0;
            if (KeepOnTop && MainWindow is { } main && main != this && main.TryGetPlatformHandle()?.Handle is { } handle)
                owner = handle;
            SetWindowLongPtr(own, OwnerIndex, owner);
        }

        public void BringToFront()
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            if (OperatingSystem.IsWindows() && TryGetPlatformHandle()?.Handle is { } own)
                SetWindowPos(own, 0, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
            else
                Activate();
        }
    }
}
