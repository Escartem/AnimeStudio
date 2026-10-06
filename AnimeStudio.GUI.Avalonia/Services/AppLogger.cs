using System;
using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.Services
{
    public sealed class AppLogger : ILogger
    {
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
            if (consoleEnabled())
                console.Log(loggerEvent, message);
        }

        public static void ShowConsole(bool show)
        {
            if (!OperatingSystem.IsWindows())
                return;
            if (show)
            {
                ConsoleHelper.AllocConsole();
                ConsoleHelper.SetConsoleTitle("Debug Console");
            }
            var handle = ConsoleHelper.GetConsoleWindow();
            if (handle != IntPtr.Zero)
                ConsoleHelper.ShowWindow(handle, show ? ConsoleHelper.SW_SHOW : ConsoleHelper.SW_HIDE);
        }
    }
}
