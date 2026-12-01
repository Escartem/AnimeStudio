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

        public static string LogDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "logs");

        // messages of this thread go there instead of the log
        [ThreadStatic]
        internal static ILogger Redirect;

        public static bool FileLogging
        {
            get => _fileLogging;
            set
            {
                if (_fileLogging == value)
                    return;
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
                    var file = File as FileLogger;
                    File = null;
                    file?.Dispose();
                }
            }
        }

        public static bool IsVerbose => IsLogged(LoggerEvent.Verbose) && Redirect == null;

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
            Write(LoggerEvent.Verbose, message);
        }

        // Verbose($"...") binds here, the string isn't built when verbose is off
        public static void Verbose(ref VerboseMessage message, [CallerFilePath] string callerFile = "")
        {
            if (!IsVerbose)
                return;
            Verbose(message.ToStringAndClear(), callerFile);
        }

        public static void Debug(string message) => Write(LoggerEvent.Debug, message);
        public static void Info(string message) => Write(LoggerEvent.Info, message);
        public static void Warning(string message) => Write(LoggerEvent.Warning, message);
        public static void Error(string message) => Write(LoggerEvent.Error, message);

        public static void Error(string message, Exception e)
        {
            var sb = new StringBuilder();
            sb.AppendLine(message);
            sb.AppendLine(e.ToString());
            Write(LoggerEvent.Error, sb.ToString());
        }

        private static bool IsLogged(LoggerEvent loggerEvent) => (Flags & loggerEvent) != 0 && !Silent;

        private static void Write(LoggerEvent loggerEvent, string message)
        {
            if (Redirect is { } redirect)
            {
                redirect.Log(loggerEvent, message);
                return;
            }
            if (!IsLogged(loggerEvent))
                return;
            File?.Log(loggerEvent, message);
            Default.Log(loggerEvent, message);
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
