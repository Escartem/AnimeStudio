using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimeStudio.Audio
{
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct AsInfo
    {
        public int Channels;
        public int SampleRate;
        public long Samples;
        public int LoopFlag;
        public long LoopStart;
        public long LoopEnd;
        public int SubsongCount;
        private fixed byte codec[128];
        private fixed byte format[128];

        public string Codec
        {
            get { fixed (byte* p = codec) return Marshal.PtrToStringUTF8((IntPtr)p); }
        }

        public string Format
        {
            get { fixed (byte* p = format) return Marshal.PtrToStringUTF8((IntPtr)p); }
        }
    }

    public static partial class AsAudio
    {
        private const string Library = "AnimeStudio.Audio";

        public const int Stopped = 0;
        public const int Playing = 1;
        public const int Paused = 2;

        [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
        public static partial IntPtr as_stream_open(byte[] data, long size, string name, int subsong);
        [LibraryImport(Library)]
        public static partial void as_stream_get_info(IntPtr stream, out AsInfo info);
        [LibraryImport(Library)]
        public static partial int as_stream_read(IntPtr stream, short[] buffer, int frames);
        [LibraryImport(Library)]
        public static partial void as_stream_seek(IntPtr stream, long frame);
        [LibraryImport(Library)]
        public static partial void as_stream_close(IntPtr stream);

        [LibraryImport(Library)]
        public static partial IntPtr as_player_create();
        [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
        public static partial int as_player_load(IntPtr player, byte[] data, long size, string name);
        [LibraryImport(Library)]
        public static partial void as_player_unload(IntPtr player);
        [LibraryImport(Library)]
        public static partial void as_player_get_info(IntPtr player, out AsInfo info);
        [LibraryImport(Library)]
        public static partial void as_player_play(IntPtr player);
        [LibraryImport(Library)]
        public static partial void as_player_pause(IntPtr player);
        [LibraryImport(Library)]
        public static partial void as_player_stop(IntPtr player);
        [LibraryImport(Library)]
        public static partial int as_player_get_state(IntPtr player);
        [LibraryImport(Library)]
        public static partial void as_player_seek(IntPtr player, long ms);
        [LibraryImport(Library)]
        public static partial long as_player_get_position(IntPtr player);
        [LibraryImport(Library)]
        public static partial long as_player_get_length(IntPtr player);
        [LibraryImport(Library)]
        public static partial void as_player_set_loop(IntPtr player, int loop);
        [LibraryImport(Library)]
        public static partial void as_player_set_volume(IntPtr player, float volume);
        [LibraryImport(Library)]
        public static partial void as_player_destroy(IntPtr player);

        [LibraryImport(Library)]
        private static partial IntPtr as_get_last_error();

        public static string LastError => Marshal.PtrToStringUTF8(as_get_last_error());

        public static byte[] DecodeToWav(byte[] data, string name)
        {
            using var output = new MemoryStream();
            return DecodeToWav(data, name, () => output) ? output.ToArray() : null;
        }

        public static bool DecodeToWav(byte[] data, string name, Func<Stream> create)
        {
            var stream = as_stream_open(data, data.Length, name, 0);
            if (stream == IntPtr.Zero)
                return false;
            try
            {
                as_stream_get_info(stream, out var info);
                if (info.Channels <= 0 || info.SampleRate <= 0)
                    return false;
                if (info.Samples > (int.MaxValue - 44) / (info.Channels * 2))
                    throw new InvalidDataException($"The sound has {info.Samples} samples, that's too long for a wav file");

                using var output = create();
                output.Write(new byte[44]);
                const int frames = 4096;
                var buffer = new short[frames * info.Channels];
                var bytes = new byte[buffer.Length * 2];
                int read;
                while ((read = as_stream_read(stream, buffer, frames)) > 0)
                {
                    var count = read * info.Channels * 2;
                    Buffer.BlockCopy(buffer, 0, bytes, 0, count);
                    output.Write(bytes, 0, count);
                }

                var dataLength = (int)output.Length - 44;
                output.Position = 0;
                using (var writer = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true))
                {
                    writer.Write("RIFF"u8);
                    writer.Write(dataLength + 36);
                    writer.Write("WAVEfmt "u8);
                    writer.Write(16);
                    writer.Write((short)1);
                    writer.Write((short)info.Channels);
                    writer.Write(info.SampleRate);
                    writer.Write(info.SampleRate * info.Channels * 2);
                    writer.Write((short)(info.Channels * 2));
                    writer.Write((short)16);
                    writer.Write("data"u8);
                    writer.Write(dataLength);
                }
                return true;
            }
            finally
            {
                as_stream_close(stream);
            }
        }
    }
}
