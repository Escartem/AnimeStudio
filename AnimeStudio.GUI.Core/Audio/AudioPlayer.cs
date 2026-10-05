using System;
using AnimeStudio.Audio;

namespace AnimeStudio.GUI.Core.Audio
{
    public enum PlaybackState
    {
        Stopped,
        Playing,
        Paused
    }

    // vgmstream decodes, miniaudio plays
    public sealed class AudioPlayer : IDisposable
    {
        private IntPtr handle;
        private bool loop;
        private float volume = 0.8f;

        public event Action<string> Error;

        public uint LengthMs { get; private set; }
        public int Frequency { get; private set; }
        public string Codec { get; private set; }
        public bool IsLoaded { get; private set; }

        public bool Initialize()
        {
            try
            {
                handle = AsAudio.as_player_create();
            }
            catch (DllNotFoundException e)
            {
                Error?.Invoke($"Audio preview unavailable, AnimeStudio.Audio could not be loaded: {e.Message}");
                return false;
            }
            if (handle == IntPtr.Zero)
                return false;
            AsAudio.as_player_set_volume(handle, volume);
            return true;
        }

        // only the extension of the name matters (".fsb", ".ogg"...)
        public bool Load(byte[] data, string name)
        {
            Unload();
            if (handle == IntPtr.Zero)
                return false;
            if (AsAudio.as_player_load(handle, data, data.Length, name) == 0)
            {
                Error?.Invoke($"Unable to play audio: {AsAudio.LastError}");
                return false;
            }
            AsAudio.as_player_get_info(handle, out var info);
            Frequency = info.SampleRate;
            Codec = info.Codec;
            LengthMs = (uint)Math.Max(0, AsAudio.as_player_get_length(handle));
            AsAudio.as_player_set_loop(handle, loop ? 1 : 0);
            IsLoaded = true;
            return true;
        }

        public void Unload()
        {
            if (handle != IntPtr.Zero && IsLoaded)
                AsAudio.as_player_unload(handle);
            IsLoaded = false;
            LengthMs = 0;
            Frequency = 0;
            Codec = null;
        }

        public PlaybackState State => IsLoaded ? (PlaybackState)AsAudio.as_player_get_state(handle) : PlaybackState.Stopped;

        public uint PositionMs
        {
            get => IsLoaded ? (uint)Math.Max(0, AsAudio.as_player_get_position(handle)) : 0;
            set
            {
                if (IsLoaded)
                    AsAudio.as_player_seek(handle, Math.Min(value, LengthMs));
            }
        }

        public void Play(uint fromMs = 0)
        {
            if (!IsLoaded)
                return;
            AsAudio.as_player_stop(handle);
            if (fromMs > 0)
                PositionMs = fromMs;
            AsAudio.as_player_play(handle);
        }

        public void TogglePause()
        {
            if (IsLoaded)
                AsAudio.as_player_pause(handle);
        }

        public void Stop()
        {
            if (IsLoaded)
                AsAudio.as_player_stop(handle);
        }

        public bool Loop
        {
            get => loop;
            set
            {
                loop = value;
                if (handle != IntPtr.Zero)
                    AsAudio.as_player_set_loop(handle, value ? 1 : 0);
            }
        }

        public float Volume
        {
            get => volume;
            set
            {
                volume = Math.Clamp(value, 0f, 1f);
                if (handle != IntPtr.Zero)
                    AsAudio.as_player_set_volume(handle, volume);
            }
        }

        public static string FormatTime(uint ms) => $"{ms / 60000}:{ms / 1000 % 60:00}.{ms / 100 % 10}";

        public void Dispose()
        {
            if (handle == IntPtr.Zero)
                return;
            AsAudio.as_player_destroy(handle);
            handle = IntPtr.Zero;
            IsLoaded = false;
        }
    }
}
