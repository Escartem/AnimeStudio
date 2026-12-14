using System;
using System.IO;
using System.Runtime.InteropServices;
using AnimeStudio.PInvoke;

namespace ACLLibs
{
    public struct DecompressedClip
    {
        public IntPtr Values;
        public int ValuesCount;
        public IntPtr Times;
        public int TimesCount;

        public readonly void CopyTo(out float[] values, out float[] times)
        {
            values = new float[ValuesCount];
            if (ValuesCount > 0 && Values != IntPtr.Zero)
                Marshal.Copy(Values, values, 0, ValuesCount);
            times = new float[TimesCount];
            if (TimesCount > 0 && Times != IntPtr.Zero)
                Marshal.Copy(Times, times, 0, TimesCount);
        }
    }

    // ACL needs 16 byte aligned buffers, a byte[] is only aligned to 8
    internal sealed class AlignedBuffer : IDisposable
    {
        private IntPtr raw;
        public IntPtr Pointer { get; }

        public AlignedBuffer(byte[] data)
        {
            if (data == null)
                return;
            raw = Marshal.AllocHGlobal(data.Length + 16);
            Pointer = new IntPtr((raw.ToInt64() + 15) & ~15L);
            Marshal.Copy(data, 0, Pointer, data.Length);
        }

        public void Dispose()
        {
            if (raw != IntPtr.Zero)
                Marshal.FreeHGlobal(raw);
            raw = IntPtr.Zero;
        }
    }
    // a prefix per ACL version: MHY_ (GI before 4.0, BH3, ZZZ CB1), SR_ (HSR), DB_ (GI 4.0+, ZZZ), ZZZV2_ (ZZZ 2.0+)
    internal static class ACLLibrary
    {
        public const string Name = "AnimeStudio.ACL";
        private static bool loaded;

        public static void Load()
        {
            if (loaded)
                return;
            DllLoader.PreloadDll(Name, archSpecific: false);
            loaded = true;
        }
    }

    public static class ACL
    {
        private const string DLL_NAME = ACLLibrary.Name;
        static ACL()
        {
            ACLLibrary.Load();
        }
        public static void DecompressClip(byte[] data, out float[] values, out float[] times)
        {
            var decompressedClip = new DecompressedClip();
            using (var buffer = new AlignedBuffer(data))
                DecompressClip(buffer.Pointer, ref decompressedClip, data?.Length ?? 0);

            decompressedClip.CopyTo(out values, out times);
            Dispose(ref decompressedClip);
        }

        #region importfunctions

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "MHY_DecompressClip")]
        private static extern void DecompressClip(nint data, ref DecompressedClip decompressedClip, int size);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "MHY_Dispose")]
        private static extern void Dispose(ref DecompressedClip decompressedClip);

        #endregion
    }

    public static class SRACL
    {
        private const string DLL_NAME = ACLLibrary.Name;
        static SRACL()
        {
            ACLLibrary.Load();
        }
        public static void DecompressClip(byte[] data, out float[] values, out float[] times)
        {
            var decompressedClip = new DecompressedClip();
            using (var buffer = new AlignedBuffer(data))
                DecompressClip(buffer.Pointer, ref decompressedClip, data?.Length ?? 0);

            decompressedClip.CopyTo(out values, out times);
            Dispose(ref decompressedClip);
        }

        #region importfunctions

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "SR_DecompressClip")]
        private static extern void DecompressClip(nint data, ref DecompressedClip decompressedClip, int size);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "SR_Dispose")]
        private static extern void Dispose(ref DecompressedClip decompressedClip);

        #endregion
    }

    public static class DBACL
    {
        private const string DLL_NAME = ACLLibrary.Name;
        static DBACL()
        {
            ACLLibrary.Load();
        }
        public static void DecompressTracksV2(byte[] transform_data, byte[] scalar_data, byte[] db, byte[] db_bulk_data, out float[] values, out float[] times)
        {
            var decompressedClip = new DecompressedClip();
            string error;
            using (var transform = new AlignedBuffer(transform_data))
            using (var scalar = new AlignedBuffer(scalar_data))
            using (var database = new AlignedBuffer(db))
            using (var bulk = new AlignedBuffer(db_bulk_data))
            {
                DecompressTracksZZZV2(transform.Pointer, transform_data?.Length ?? 0,
                    scalar.Pointer, scalar_data?.Length ?? 0,
                    database.Pointer, db?.Length ?? 0,
                    bulk.Pointer, db_bulk_data?.Length ?? 0, ref decompressedClip);
                error = Marshal.PtrToStringAnsi(GetLastDecompressErrorZZZV2());
            }

            try
            {
                // the transforms or scalars can fail alone, only an empty clip is an error
                if (decompressedClip.ValuesCount <= 0 || decompressedClip.TimesCount <= 0)
                    throw new InvalidDataException("ZZZ ACL: " + (string.IsNullOrEmpty(error) ? "no samples decoded" : error));
                if (!string.IsNullOrEmpty(error))
                    AnimeStudio.Logger.Warning("ZZZ ACL: " + error);
                decompressedClip.CopyTo(out values, out times);
            }
            finally
            {
                DisposeZZZV2(ref decompressedClip);
            }
        }

        // for GI the streamed bulk data is appended to the database, aligned to 4, ZZZ decodes from its own tracks
        public static void DecompressTracks(byte[] data, byte[] db, out float[] values, out float[] times, bool isZZZ = false)
        {
            var decompressedClip = new DecompressedClip();
            using (var tracks = new AlignedBuffer(data))
            using (var database = new AlignedBuffer(db))
            {
                var streamer = IntPtr.Zero;
                if (!isZZZ && db != null && db.Length >= 8)
                {
                    var bulkOffset = (BitConverter.ToUInt32(db, 0) + 3) & ~3u;
                    if (bulkOffset < db.Length)
                        streamer = database.Pointer + (int)bulkOffset;
                }

                DecompressTracks(tracks.Pointer, database.Pointer, streamer, ref decompressedClip, data?.Length ?? 0);
            }

            decompressedClip.CopyTo(out values, out times);
            Dispose(ref decompressedClip);
        }

        #region importfunctions

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "DB_DecompressTracks")]
        private static extern void DecompressTracks(nint data, nint db, nint streamer, ref DecompressedClip decompressedClip, int size);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "DB_Dispose")]
        private static extern void Dispose(ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "ZZZV2_DecompressTracks")]
        private static extern void DecompressTracksZZZV2(nint transform_tracks, int transform_size,
            nint scalar_tracks, int scalar_size, nint database, int database_size,
            nint bulk_data, int bulk_size, ref DecompressedClip decompressedClip);

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "ZZZV2_GetLastDecompressError")]
        private static extern nint GetLastDecompressErrorZZZV2();

        [DllImport(DLL_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "ZZZV2_Dispose")]
        private static extern void DisposeZZZV2(ref DecompressedClip decompressedClip);

        #endregion
    }
}
