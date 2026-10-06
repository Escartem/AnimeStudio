using System.Collections.ObjectModel;
using AnimeStudio.GUI.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public sealed record LogLine(string Time, string Level, string Message);

    public partial class LogViewModel : ToolViewModel
    {
        private const int MaxLines = 10000;
        private const int MaxPerTick = 2000;

        public ObservableCollection<LogLine> Lines { get; } = new();

        [ObservableProperty] private bool autoScroll = true;

        public LogViewModel(StudioSession session) : base(ToolIds.Log, "Log")
        {
        }

        public void Drain(StatusHub hub)
        {
            for (var i = 0; i < MaxPerTick && hub.TryDequeueLog(out var entry); i++)
            {
                Lines.Add(new LogLine(entry.Time.ToString("HH:mm:ss"), entry.Level.ToString(), entry.Message));
                if (Lines.Count > MaxLines)
                    Lines.RemoveAt(0);
            }
        }

        [RelayCommand]
        private void Clear() => Lines.Clear();
    }
}
