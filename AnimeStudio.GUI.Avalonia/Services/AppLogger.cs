using System;
using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.Services
{
    public sealed partial class AppLogger : ILogger
    {
        private const uint ScClose = 0xF060;
        private const uint MfByCommand = 0x0;

        [System.Runtime.InteropServices.LibraryImport("user32.dll")]
        private static partial IntPtr GetSystemMenu(IntPtr hWnd, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool revert);

        [System.Runtime.InteropServices.LibraryImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static partial bool DeleteMenu(IntPtr menu, uint position, uint flags);

        private const int MaxBacklog = 5000;

        private readonly HubLogger hub;

        private static readonly System.Collections.Generic.Queue<(DateTime Time, LoggerEvent Level, string Message)> backlog = new();
        private static readonly object consoleGate = new();
        private static bool consoleAttached;

        public AppLogger(StatusHub status)
        {
            hub = new HubLogger(status);
        }

        public void Log(LoggerEvent loggerEvent, string message)
        {
            hub.Log(loggerEvent, message);
            CrashHandler.Record(loggerEvent, message);
            lock (consoleGate)
            {
                if (consoleAttached)
                {
                    ColorConsole.Write(DateTime.Now, loggerEvent, message);
                    return;
                }
                backlog.Enqueue((DateTime.Now, loggerEvent, message));
                if (backlog.Count > MaxBacklog)
                    backlog.Dequeue();
            }
        }

        public static void ShowConsole(bool show)
        {
            if (!OperatingSystem.IsWindows())
                return;
            if (show && ConsoleHelper.GetConsoleWindow() == IntPtr.Zero)
            {
                ConsoleHelper.AllocConsole();
                ConsoleHelper.SetConsoleTitle("Debug Console");
                // Console.Out goes nowhere in a GUI process until it is set again
                ColorConsole.Attach();
                // closing the console would kill the process
                var menu = GetSystemMenu(ConsoleHelper.GetConsoleWindow(), false);
                if (menu != IntPtr.Zero)
                    DeleteMenu(menu, ScClose, MfByCommand);
                ColorConsole.Banner();
                lock (consoleGate)
                {
                    foreach (var (time, level, message) in backlog)
                        ColorConsole.Write(time, level, message);
                    backlog.Clear();
                    consoleAttached = true;
                }
            }
            var handle = ConsoleHelper.GetConsoleWindow();
            if (handle != IntPtr.Zero)
                ConsoleHelper.ShowWindow(handle, show ? ConsoleHelper.SW_SHOW : ConsoleHelper.SW_HIDE);
        }
    }
}
