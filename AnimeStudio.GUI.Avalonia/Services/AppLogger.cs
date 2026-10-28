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

        private readonly HubLogger hub;
        private readonly ConsoleLogger console = new();
        private readonly Func<bool> consoleEnabled;

        public AppLogger(StatusHub status, Func<bool> consoleEnabled)
        {
            hub = new HubLogger(status);
            this.consoleEnabled = consoleEnabled;
        }

        public void Log(LoggerEvent loggerEvent, string message)
        {
            hub.Log(loggerEvent, message);
            CrashHandler.Record(loggerEvent, message);
            if (consoleEnabled())
                console.Log(loggerEvent, message);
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
                Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
                // closing the console would kill the process
                var menu = GetSystemMenu(ConsoleHelper.GetConsoleWindow(), false);
                if (menu != IntPtr.Zero)
                    DeleteMenu(menu, ScClose, MfByCommand);
            }
            var handle = ConsoleHelper.GetConsoleWindow();
            if (handle != IntPtr.Zero)
                ConsoleHelper.ShowWindow(handle, show ? ConsoleHelper.SW_SHOW : ConsoleHelper.SW_HIDE);
        }
    }
}
