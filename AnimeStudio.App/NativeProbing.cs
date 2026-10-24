using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using AnimeStudio.PInvoke;

namespace AnimeStudio.App
{
    // release builds keep the native libraries in bin/, where the runtime doesn't look
    public static partial class NativeProbing
    {
        private const string HashPrefix = "AnimeStudio.Native:";

        public static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, "bin");

        private static readonly Dictionary<string, (string File, string Hash)> expected = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, IntPtr> loaded = new(StringComparer.OrdinalIgnoreCase);

        public static void Install()
        {
            InstallVerification();
            if (!System.IO.Directory.Exists(Directory))
                return;
            // for libraries opened with LoadLibrary, like Avalonia's ANGLE
            if (OperatingSystem.IsWindows())
                SetDllDirectory(Directory);
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += Resolve;
        }

        private static void InstallVerification()
        {
            foreach (var attribute in Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>() ?? [])
            {
                if (!attribute.Key.StartsWith(HashPrefix, StringComparison.Ordinal))
                    continue;
                var file = attribute.Key[HashPrefix.Length..];
                var name = Path.GetFileNameWithoutExtension(file);
                if (!OperatingSystem.IsWindows() && name.StartsWith("lib", StringComparison.Ordinal))
                    name = name[3..];
                expected[name] = (file, attribute.Value);
            }
            if (expected.Count == 0)
                return;

            DllLoader.IsVerified = expected.ContainsKey;
            // before the default probing, which would take a file of the same name next to the exe
            foreach (var assembly in new[] { typeof(OodleHelper).Assembly, typeof(ACLLibs.ACL).Assembly, typeof(Fbx).Assembly })
                NativeLibrary.SetDllImportResolver(assembly, ResolveVerified);
        }

        private static IntPtr ResolveVerified(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (!expected.TryGetValue(name, out var library))
                return IntPtr.Zero;

            lock (loaded)
            {
                if (loaded.TryGetValue(name, out var handle))
                    return handle;

                var dir = System.IO.Directory.Exists(Directory) ? Directory : AppContext.BaseDirectory;
                var path = Path.Combine(dir, library.File);
                if (!File.Exists(path))
                    throw new DllNotFoundException($"{library.File} is missing, reinstall AnimeStudio.");

                // stays open until loaded, so the file can't be replaced after the check
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(library.Hash, StringComparison.OrdinalIgnoreCase))
                        throw new DllNotFoundException($"{library.File} does not match this build of AnimeStudio and was not loaded, reinstall AnimeStudio.");
                    handle = NativeLibrary.Load(path);
                }
                loaded[name] = handle;
                return handle;
            }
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
