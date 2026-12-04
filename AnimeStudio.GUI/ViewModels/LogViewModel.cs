using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.GUI.Collections;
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

        private readonly List<LogLine> all = new();
        public RangeCollection<LogLine> Lines { get; } = new();

        public static IReadOnlyList<string> Levels { get; } = new[] { "All", "Warnings and errors", "Errors" };

        [ObservableProperty] private int level;
        [ObservableProperty] private string searchText = string.Empty;

        [ObservableProperty] private bool autoScroll = true;
        [ObservableProperty] private LogLine selectedLine;

        public LogViewModel(StudioSession session) : base(ToolIds.Log, "Log")
        {
        }

        public int Drain(StatusHub hub)
        {
            var added = new List<LogLine>();
            while (added.Count < MaxPerTick && hub.TryDequeueLog(out var entry))
                added.Add(new LogLine(entry.Time.ToString("HH:mm:ss"), entry.Level, entry.Message));
            if (added.Count == 0)
                return 0;
            all.AddRange(added);
            Lines.InsertRange(Lines.Count, added.Where(IsShown).ToList());
            var extra = all.Count - MaxLines;
            if (extra > 0)
            {
                Lines.RemoveRange(0, all.Take(extra).Count(IsShown));
                all.RemoveRange(0, extra);
            }
            return added.Count(x => x.IsError);
        }

        private bool IsShown(LogLine line) =>
            (Level == 0 || line.IsError || Level == 1 && line.IsWarning) && line.Message.Contains(SearchText, StringComparison.OrdinalIgnoreCase);

        partial void OnLevelChanged(int value) => Lines.Reset(all.Where(IsShown));
        partial void OnSearchTextChanged(string value) => Lines.Reset(all.Where(IsShown));

        [RelayCommand]
        private void ClearSearch() => SearchText = string.Empty;

        public event Action Cleared;

        [RelayCommand]
        private void Clear()
        {
            all.Clear();
            Lines.Clear();
            Cleared?.Invoke();
        }

        public void ShowLastError()
        {
            SearchText = string.Empty;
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
