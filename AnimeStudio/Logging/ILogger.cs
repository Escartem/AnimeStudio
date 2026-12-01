using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    [Flags]
    public enum LoggerEvent
    {
        None = 0,
        Verbose = 1,
        Debug = 2,
        Info = 4,
        Warning = 8,
        Error = 16,
        All = Verbose | Debug | Info | Warning | Error,
    }

    public interface ILogger
    {
        void Log(LoggerEvent loggerEvent, string message);
    }

    public sealed class DummyLogger : ILogger
    {
        public void Log(LoggerEvent loggerEvent, string message) { }
    }

    public sealed class ConsoleLogger : ILogger
    {
        public void Log(LoggerEvent loggerEvent, string message)
        {
            Console.WriteLine("[{0}] {1}", loggerEvent, message);
        }
    }

    public sealed class FileLogger : ILogger, IDisposable
    {
        private const string LogFileName = "log.txt";
        private const string PrevLogFileName = "log_prev.txt";
        private readonly object LockWriter = new object();
        private StreamWriter Writer;
        public FileLogger()
        {
            Directory.CreateDirectory(Logger.LogDirectory);
            var logPath = Path.Combine(Logger.LogDirectory, LogFileName);
            var prevLogPath = Path.Combine(Logger.LogDirectory, PrevLogFileName);

            if (File.Exists(logPath))
            {
                File.Move(logPath, prevLogPath, true);
            }
            Writer = new StreamWriter(logPath, true) { AutoFlush = true };
        }
        public void Log(LoggerEvent loggerEvent, string message)
        {
            lock (LockWriter)
            {
                try
                {
                    Writer?.WriteLine($"[{DateTime.Now}][{loggerEvent}] {message}");
                }
                catch (IOException)
                {
                    // disk full, what is logged must not fail because of it
                    Dispose();
                }
            }
        }

        public void Dispose()
        {
            lock (LockWriter)
            {
                try
                {
                    Writer?.Dispose();
                }
                catch (IOException) { }
                Writer = null;
            }
        }
    }
}
