using System;
using Avalonia.Threading;
using AnimeStudio.GUI.Core.Audio;
using AnimeStudio.GUI.Core.Preview;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnimeStudio.GUI.Avalonia.ViewModels
{
    public partial class AudioViewModel : ObservableObject, IDisposable
    {
        public const double PositionMaximum = 1000;

        private readonly AudioPlayer player = new();
        private readonly DispatcherTimer timer;
        private bool initialized;
        private bool ready;
        private bool updating;

        [ObservableProperty] private string state = "Stopped";
        [ObservableProperty] private string time = "0:00.0 / 0:00.0";
        [ObservableProperty] private string frequency = string.Empty;
        [ObservableProperty] private double position;
        [ObservableProperty] private double volume = 8;
        [ObservableProperty] private bool loop;
        [ObservableProperty] private bool isSeeking;

        public event Action<string> Error;

        public AudioViewModel()
        {
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => Update());
            player.Error += message =>
            {
                Error?.Invoke(message);
                Reset();
            };
        }

        public bool Load(AudioPreview clip)
        {
            if (!initialized)
            {
                initialized = true;
                ready = player.Initialize();
                player.Volume = (float)(Volume / 10);
            }
            if (!ready || !player.Load(clip.Data, clip.Name))
                return false;
            player.Loop = Loop;
            Frequency = player.Frequency + " Hz";
            timer.Start();
            Update();
            return true;
        }

        public void Unload()
        {
            timer.Stop();
            player.Unload();
            Reset();
        }

        private void Reset()
        {
            updating = true;
            Position = 0;
            updating = false;
            Time = "0:00.0 / 0:00.0";
            State = "Stopped";
            Frequency = string.Empty;
        }

        private uint SeekPosition => (uint)(player.LengthMs * Position / PositionMaximum);

        [RelayCommand]
        private void Play() => player.Play(player.State == PlaybackState.Stopped ? SeekPosition : 0);

        [RelayCommand]
        private void Pause() => player.TogglePause();

        [RelayCommand]
        private void Stop()
        {
            player.Stop();
            updating = true;
            Position = 0;
            updating = false;
        }

        partial void OnLoopChanged(bool value) => player.Loop = value;

        partial void OnVolumeChanged(double value) => player.Volume = (float)(value / 10);

        partial void OnPositionChanged(double value)
        {
            if (updating)
                return;
            Time = $"{AudioPlayer.FormatTime(SeekPosition)} / {AudioPlayer.FormatTime(player.LengthMs)}";
            if (!IsSeeking && player.State != PlaybackState.Stopped)
                player.PositionMs = SeekPosition;
        }

        partial void OnIsSeekingChanged(bool value)
        {
            if (!value && player.State != PlaybackState.Stopped)
                player.PositionMs = SeekPosition;
        }

        private void Update()
        {
            if (!player.IsLoaded)
                return;
            var current = player.State;
            State = current.ToString();
            if (IsSeeking)
                return;
            var ms = current == PlaybackState.Stopped ? 0 : player.PositionMs;
            Time = $"{AudioPlayer.FormatTime(ms)} / {AudioPlayer.FormatTime(player.LengthMs)}";
            updating = true;
            Position = player.LengthMs == 0 ? 0 : Math.Min(PositionMaximum, (double)ms * PositionMaximum / player.LengthMs);
            updating = false;
        }

        public void Dispose()
        {
            timer.Stop();
            player.Dispose();
        }
    }
}
