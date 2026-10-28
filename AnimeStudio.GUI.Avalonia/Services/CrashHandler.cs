using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace AnimeStudio.GUI.Avalonia.Services
{
    // Saves a report of every unhandled exception next to log.txt. UI thread ones are shown and can be ignored, others
    // end the process after a native message box. Stack overflows and native crashes can't be caught.
    internal static partial class CrashHandler
    {
        private const int TailLines = 200;
        private static readonly Queue<string> tail = new();
        private static int showing;

        public static void Install()
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) => OnFatal(e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                e.SetObserved();
                Logger.Error("Unobserved task exception", e.Exception);
            };
        }

        public static void InstallDispatcher() => Dispatcher.UIThread.UnhandledException += OnUiException;

        public static void Record(LoggerEvent level, string message)
        {
            lock (tail)
            {
                tail.Enqueue($"{DateTime.Now:HH:mm:ss} [{level}] {message}");
                while (tail.Count > TailLines)
                    tail.Dequeue();
            }
        }

        private static void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            var report = BuildReport(e.Exception, "UI thread");
            var path = Save(report);
            Logger.Error("Unhandled exception", e.Exception);
            if (Interlocked.Exchange(ref showing, 1) == 1)
                return;
            try
            {
                var window = new ReportWindow("Unhandled exception",
                    "An unhandled exception occurred. Continue to ignore it and keep working, things may not behave from here on. Quit to close AnimeStudio.",
                    report, path, quit: true);
                window.Closed += (_, _) => Interlocked.Exchange(ref showing, 0);
                if (MainWindow is { IsVisible: true } owner)
                    window.ShowDialog(owner);
                else
                    window.Show();
            }
            catch (Exception inner)
            {
                Interlocked.Exchange(ref showing, 0);
                NativeMessage(report + Environment.NewLine + "While showing it: " + inner);
            }
        }

        private static void OnFatal(Exception exception)
        {
            var report = BuildReport(exception, $"thread \"{Thread.CurrentThread.Name}\" ({Environment.CurrentManagedThreadId}), the process ends");
            var path = Save(report);
            try { Logger.Error("Fatal unhandled exception", exception); } catch { }
            NativeMessage((path != null ? $"Saved to {path}{Environment.NewLine}{Environment.NewLine}" : "") + report);
        }

        private static Window MainWindow => (global::Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

        public static string BuildReport(Exception exception, string where)
        {
            var sb = new StringBuilder();
            var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            sb.AppendLine($"AnimeStudio {version}");
            sb.AppendLine($"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}), {RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}");
            sb.AppendLine($"Memory: {Environment.WorkingSet / (1024 * 1024)} MB");
            sb.AppendLine($"Where: {where}");
            sb.AppendLine();
            sb.AppendLine(exception?.ToString() ?? "(no exception object)");
            for (var e = exception; e != null; e = e.InnerException)
            {
                if (e.Data.Count == 0)
                    continue;
                sb.AppendLine().AppendLine($"Data of {e.GetType().Name}:");
                foreach (System.Collections.DictionaryEntry entry in e.Data)
                    sb.AppendLine($"  {entry.Key} = {entry.Value}");
            }
            lock (tail)
            {
                if (tail.Count > 0)
                {
                    sb.AppendLine().AppendLine($"Last {tail.Count} log lines:");
                    foreach (var line in tail)
                        sb.AppendLine(line);
                }
            }
            return sb.ToString();
        }

        private static string Save(string report)
        {
            try
            {
                Directory.CreateDirectory(Logger.LogDirectory);
                var path = Path.Combine(Logger.LogDirectory, $"crash-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt");
                File.WriteAllText(path, report);
                return path;
            }
            catch
            {
                return null;
            }
        }

        [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial int MessageBoxW(IntPtr owner, string text, string caption, uint type);

        // works without the UI, from any thread
        private static void NativeMessage(string text)
        {
            const uint IconError = 0x10, TopMost = 0x40000;
            try
            {
                if (OperatingSystem.IsWindows())
                    MessageBoxW(IntPtr.Zero, text, "AnimeStudio crashed", IconError | TopMost);
                else
                    Console.Error.WriteLine(text);
            }
            catch { }
        }
    }
}
