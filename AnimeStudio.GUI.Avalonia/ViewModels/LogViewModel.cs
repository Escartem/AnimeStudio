using System.Collections.ObjectModel;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public sealed record LogLine(string Time, LoggerEvent Event, string Message)
    {
        public string Level => Event.ToString();
        public bool IsError => Event == LoggerEvent.Error;
        public bool IsWarning => Event == LoggerEvent.Warning;
        public bool IsDebug => Event == LoggerEvent.Debug;
        public bool IsVerbose => Event == LoggerEvent.Verbose;
    }

    public partial class LogViewModel : ToolViewModel
    {
        private const int MaxLines = 10000;
        private const int MaxPerTick = 2000;

        public ObservableCollection<LogLine> Lines { get; } = new();

        [ObservableProperty] private bool autoScroll = true;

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

        [RelayCommand]
        private void Clear() => Lines.Clear();
    }
}
