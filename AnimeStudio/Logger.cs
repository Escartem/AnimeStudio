using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace AnimeStudio
{
    public static class Logger
    {
        private static bool _fileLogging;

        public static ILogger Default = new DummyLogger();
        public static ILogger File;

        public static bool Silent { get; set; }
        public static LoggerEvent Flags { get; set; }

        // Where log.txt is written, the GUI points it at its settings folder.
        public static string LogDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;

        public static bool FileLogging
        {
            get => _fileLogging;
            set
            {
                _fileLogging = value;
                if (_fileLogging)
                {
                    try
                    {
                        File = new FileLogger();
                    }
                    catch
                    {
                        _fileLogging = false;
                        Error("log file is already in use, disabling...");
                        return;
                    }
                }
                else
                {
                    ((FileLogger)File)?.Dispose();
                    File = null;
                }
            }
        }

        public static bool IsVerbose => (Flags & LoggerEvent.Verbose) != 0 && !Silent;

        public static void Verbose(string message, [CallerFilePath] string callerFile = "")
        {
            if (!IsVerbose)
                return;

            // walking the stack is slow
            var caller = Path.GetFileNameWithoutExtension(callerFile);
            if (!string.IsNullOrEmpty(caller))
            {
                message = $"[{caller}] {message}";
            }
            if (FileLogging) File.Log(LoggerEvent.Verbose, message);
            Default.Log(LoggerEvent.Verbose, message);
        }

        // Verbose($"...") binds here, the string isn't built when verbose is off
        public static void Verbose(ref VerboseMessage message,[CallerFilePath] string callerFile = "")
        {
            if (!IsVerbose)
                return;
            Verbose(message.ToStringAndClear(), callerFile);
        }
        public static void Debug(string message)
        {
            if (!Flags.HasFlag(LoggerEvent.Debug) || Silent)
                return;

            if (FileLogging) File.Log(LoggerEvent.Debug, message);
            Default.Log(LoggerEvent.Debug, message);
        }
        public static void Info(string message)
        {
            if (!Flags.HasFlag(LoggerEvent.Info) || Silent)
                return;

            if (FileLogging) File.Log(LoggerEvent.Info, message);
            Default.Log(LoggerEvent.Info, message);
        }
        public static void Warning(string message)
        {
            if (!Flags.HasFlag(LoggerEvent.Warning) || Silent)
                return;

            if (FileLogging) File.Log(LoggerEvent.Warning, message);
            Default.Log(LoggerEvent.Warning, message);
        }
        public static void Error(string message)
        {
            if (!Flags.HasFlag(LoggerEvent.Error) || Silent)
                return;

            if (FileLogging) File.Log(LoggerEvent.Error, message);
            Default.Log(LoggerEvent.Error, message);
        }

        public static void Error(string message, Exception e)
        {
            if (!Flags.HasFlag(LoggerEvent.Error) || Silent)
                return;

            var sb = new StringBuilder();
            sb.AppendLine(message);
            sb.AppendLine(e.ToString());

            message = sb.ToString();
            if (FileLogging) File.Log(LoggerEvent.Error, message);
            Default.Log(LoggerEvent.Error, message);
        }
    }
    [InterpolatedStringHandler]
    public ref struct VerboseMessage
    {
        private DefaultInterpolatedStringHandler builder;
        private readonly bool enabled;

        public VerboseMessage(int literalLength, int formattedCount, out bool shouldAppend)
        {
            enabled = shouldAppend = Logger.IsVerbose;
            builder = enabled ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
        }

        public void AppendLiteral(string value) => builder.AppendLiteral(value);
        public void AppendFormatted<T>(T value) => builder.AppendFormatted(value);
        public void AppendFormatted<T>(T value, string format) => builder.AppendFormatted(value, format);
        public void AppendFormatted<T>(T value, int alignment) => builder.AppendFormatted(value, alignment);
        public void AppendFormatted<T>(T value, int alignment, string format) => builder.AppendFormatted(value, alignment, format);
        public void AppendFormatted(string value) => builder.AppendFormatted(value);

        public string ToStringAndClear() => enabled ? builder.ToStringAndClear() : string.Empty;
    }
}
