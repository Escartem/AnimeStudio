using System;
using System.Collections.ObjectModel;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.ViewModels
{
    public sealed record LogLine(string Time, LoggerEvent Event, string Message)
    {
        public string Level => Event.ToString();
        public bool IsError => Event == LoggerEvent.Error;
        public bool IsWarning => Event == LoggerEvent.Warning;
        public bool IsDebug => Event == LoggerEvent.Debug;
        public bool IsVerbose => Event == LoggerEvent.Verbose;

        public string Summary { get; } = Summarize(Message);

        public System.Collections.Generic.List<LogToken> Tokens => tokens ??= LogHighlighter.Tokenize(Summary);
        private System.Collections.Generic.List<LogToken> tokens;

        private static string Summarize(string message)
        {
            var text = message.TrimEnd();
            var newline = text.IndexOf('\n');
            if (newline < 0)
                return text;
            var more = 0;
            foreach (var c in text.AsSpan(newline))
            {
                if (c == '\n')
                    more++;
            }
            return $"{text[..newline].TrimEnd('\r')}  [+{more} lines]";
        }
    }

    public partial class LogViewModel : ToolViewModel
    {
        private const int MaxLines = 10000;
        private const int MaxPerTick = 2000;

        public ObservableCollection<LogLine> Lines { get; } = new();

        [ObservableProperty] private bool autoScroll = true;
        [ObservableProperty] private LogLine selectedLine;

        public LogViewModel(StudioSession session) : base(ToolIds.Log, "Log")
        {
        }

        public int Drain(StatusHub hub)
        {
            var errors = 0;
            for (var i = 0; i < MaxPerTick && hub.TryDequeueLog(out var entry); i++)
            {
                Lines.Add(new LogLine(entry.Time.ToString("HH:mm:ss"), entry.Level, entry.Message));
                if (entry.Level == LoggerEvent.Error)
                    errors++;
                if (Lines.Count > MaxLines)
                    Lines.RemoveAt(0);
            }
            return errors;
        }

        public event Action Cleared;

        [RelayCommand]
        private void Clear()
        {
            Lines.Clear();
            Cleared?.Invoke();
        }

        public void ShowLastError()
        {
            for (var i = Lines.Count - 1; i >= 0; i--)
            {
                if (!Lines[i].IsError)
                    continue;
                AutoScroll = false;
                SelectedLine = Lines[i];
                return;
            }
        }
    }
}
