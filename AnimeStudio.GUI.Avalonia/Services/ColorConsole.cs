using System;
using System.Runtime.InteropServices;
using System.Text;
using AnimeStudio.GUI.Core;

namespace AnimeStudio.GUI.Avalonia.Services
{
    internal static partial class ColorConsole
    {
        private const string Reset = "\u001b[0m";
        private static readonly object gate = new();

        [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        private static partial nint CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetConsoleMode(nint console, out uint mode);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetConsoleMode(nint console, uint mode);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetConsoleOutputCP(uint codePage);

        private const uint VirtualTerminalProcessing = 0x4;
        private const uint GenericReadWrite = 0xC0000000;
        private const uint ShareReadWrite = 0x3;
        private const uint OpenExisting = 3;

        // CONOUT$, the standard output can be redirected
        public static void Attach()
        {
            if (!OperatingSystem.IsWindows())
                return;
            SetConsoleOutputCP(65001);
            var handle = CreateFile("CONOUT$", GenericReadWrite, ShareReadWrite, 0, OpenExisting, 0, 0);
            if (handle == -1)
                return;
            if (GetConsoleMode(handle, out var mode))
                SetConsoleMode(handle, mode | VirtualTerminalProcessing);
            var stream = new System.IO.FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(handle, true), System.IO.FileAccess.Write);
            Console.SetOut(new System.IO.StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true });
        }

        private static string Fg(int rgb) => $"\u001b[38;2;{rgb >> 16 & 0xFF};{rgb >> 8 & 0xFF};{rgb & 0xFF}m";
        private static string Bg(int rgb) => $"\u001b[48;2;{rgb >> 16 & 0xFF};{rgb >> 8 & 0xFF};{rgb & 0xFF}m";

        public static void Write(DateTime time, LoggerEvent level, string message)
        {
            var (tag, badge, text) = level switch
            {
                LoggerEvent.Error => ("ERROR", 0xF14C4C, 0xF48771),
                LoggerEvent.Warning => ("WARN ", 0xCCA700, 0xDCDCAA),
                LoggerEvent.Debug => ("DEBUG", 0x3794FF, 0xCCCCCC),
                LoggerEvent.Verbose => ("TRACE", 0x5A5A5A, 0x8A8A8A),
                _ => ("INFO ", 0x388A34, 0xDCDCDC),
            };
            var sb = new StringBuilder(message.Length + 128);
            sb.Append(Fg(0x808080)).Append(time.ToString("HH:mm:ss.fff")).Append(Reset).Append(' ');
            sb.Append(Bg(badge)).Append(Fg(0x1E1E1E)).Append(' ').Append(tag).Append(' ').Append(Reset).Append(' ');
            var baseColor = Fg(text);
            foreach (var token in LogHighlighter.Tokenize(message))
            {
                sb.Append(token.Kind switch
                {
                    LogTokenKind.Path => Fg(0x4FC1FF),
                    LogTokenKind.Url => "\u001b[4m" + Fg(0x3794FF),
                    LogTokenKind.Number => Fg(0xB5CEA8),
                    LogTokenKind.Quoted => Fg(0xCE9178),
                    LogTokenKind.Type => Fg(0x4EC9B0),
                    LogTokenKind.Good => Fg(0x89D185),
                    LogTokenKind.Bad => Fg(0xF48771),
                    _ => baseColor,
                });
                sb.Append(message, token.Start, token.Length).Append(Reset);
            }
            lock (gate)
                Console.Out.WriteLine(sb.ToString());
        }

        public static void Banner()
        {
            string[][] letters =
            {
                new[] { "▄▀█", "█▀█" }, new[] { "█▄ █", "█ ▀█" }, new[] { "█", "█" }, new[] { "█▀▄▀█", "█ ▀ █" }, new[] { "█▀▀", "██▄" },
                new[] { "  ", "  " },
                new[] { "█▀", "▄█" }, new[] { "▀█▀", " █ " }, new[] { "█ █", "█▄█" }, new[] { "█▀▄", "█▄▀" }, new[] { "█", "█" }, new[] { "█▀█", "█▄█" },
            };
            var rows = new[] { new StringBuilder(), new StringBuilder() };
            foreach (var letter in letters)
            {
                for (var r = 0; r < 2; r++)
                    rows[r].Append(letter[r]).Append(' ');
            }
            var width = rows[0].Length;
            var sb = new StringBuilder().AppendLine();
            foreach (var row in rows)
            {
                sb.Append("  ");
                for (var i = 0; i < row.Length; i++)
                    sb.Append(Fg(Gradient(i / (double)Math.Max(width - 1, 1)))).Append(row[i]);
                sb.Append(Reset).AppendLine();
            }
            sb.AppendLine();
            const string hello = "Hello world!";
            sb.Append("  \u001b[1m");
            for (var i = 0; i < hello.Length; i++)
                sb.Append(Fg(Gradient(i / (double)(hello.Length - 1)))).Append(hello[i]);
            sb.Append(Reset).Append(Fg(0xDCDCDC)).Append(" Made by @Escartem <3").Append(Reset).AppendLine();
            sb.Append("  ").Append(Fg(0x808080))
                .Append($"AnimeStudio v{AnimeStudio.App.AppInfo.Version} · {RuntimeInformation.FrameworkDescription} · {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture} · pid {Environment.ProcessId}")
                .Append(Reset).AppendLine();
            lock (gate)
                Console.Out.WriteLine(sb.ToString());
        }

        private static int Gradient(double t)
        {
            (int R, int G, int B)[] stops = { (0xFF, 0x4F, 0xD8), (0xA8, 0x55, 0xF7), (0x4F, 0x9D, 0xFF) };
            var scaled = Math.Clamp(t, 0, 1) * (stops.Length - 1);
            var i = Math.Min((int)scaled, stops.Length - 2);
            var f = scaled - i;
            int Mix(int a, int b) => (int)Math.Round(a + (b - a) * f);
            return Mix(stops[i].R, stops[i + 1].R) << 16 | Mix(stops[i].G, stops[i + 1].G) << 8 | Mix(stops[i].B, stops[i + 1].B);
        }
    }
}
