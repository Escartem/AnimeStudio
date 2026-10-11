using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace AnimeStudio.App
{
    // Release builds put the single-file executables at the root and native libraries in bin/, which the runtime does not probe.
    public static partial class NativeProbing
    {
        public static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, "bin");

        public static void Install()
        {
            if (!System.IO.Directory.Exists(Directory))
                return;
            // for libraries opened with LoadLibrary, like Avalonia's ANGLE
            if (OperatingSystem.IsWindows())
                SetDllDirectory(Directory);
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += Resolve;
        }

        private static IntPtr Resolve(Assembly assembly, string name)
        {
            foreach (var candidate in Candidates(name))
            {
                var path = Path.Combine(Directory, candidate);
                if (File.Exists(path) && NativeLibrary.TryLoad(path, out var handle))
                    return handle;
            }
            return IntPtr.Zero;
        }

        private static string[] Candidates(string name)
        {
            var bare = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
            if (OperatingSystem.IsWindows())
                return [bare + ".dll", name];
            var ext = OperatingSystem.IsMacOS() ? ".dylib" : ".so";
            return [bare + ext, "lib" + bare + ext, name];
        }

        [LibraryImport("kernel32.dll", EntryPoint = "SetDllDirectoryW", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetDllDirectory(string path);
    }
}
