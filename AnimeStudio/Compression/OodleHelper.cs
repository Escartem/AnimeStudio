using System;
using System.IO;
using System.Runtime.InteropServices;

namespace AnimeStudio;
public static class OodleHelper
{
    [DllImport("AnimeStudio.Ooz", CallingConvention = CallingConvention.StdCall)]
    static extern int Ooz_Decompress(ref byte compressedBuffer, int compressedBufferSize, ref byte decompressedBuffer, nint decompressedBufferSize, int fuzzSafe, int checkCRC, int verbosity, IntPtr rawBuffer, nint rawBufferSize, IntPtr fpCallback, IntPtr callbackUserData, IntPtr decoderMemory, IntPtr decoderMemorySize, int threadPhase);

    public static int Decompress(Span<byte> compressed, Span<byte> decompressed)
    {
        try
        {
            return Ooz_Decompress(ref MemoryMarshal.GetReference(compressed), compressed.Length, ref MemoryMarshal.GetReference(decompressed), decompressed.Length, 1, 0, 0, 0, 0, 0, 0, 0, 0, 3);
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new IOException($"The Oodle library can't be loaded: {e.Message}", e);
        }
    }
}