using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using AnimeStudio.PInvoke;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace AnimeStudio.App
{
    // the native libraries are checked with the hashes in the exe before they are loaded (Natives.targets), releases keep them in bin/
    public static partial class NativeProbing
    {
        private const string HashPrefix = "AnimeStudio.Native:";
        private const string SingleFileKey = "AnimeStudio.SingleFile";

        public static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, "bin");

        private static readonly Dictionary<string, (string File, string Hash)> expected = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, IntPtr> loaded = new(StringComparer.OrdinalIgnoreCase);
        private static bool isRelease;

        public static void Install()
        {
            // what is opened by name only comes from Windows, a DLL next to the exe is never used
            if (OperatingSystem.IsWindows())
                SetDefaultDllDirectories(SearchSystem32 | SearchUserDirs);

            foreach (var attribute in Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>() ?? [])
            {
                if (attribute.Key == SingleFileKey)
                    isRelease = true;
                else if (attribute.Key.StartsWith(HashPrefix, StringComparison.Ordinal))
                    expected[Key(attribute.Key[HashPrefix.Length..])] = (attribute.Key[HashPrefix.Length..], attribute.Value);
            }

            DllLoader.IsVerified = name => isRelease || expected.ContainsKey(Key(name));
            AppDomain.CurrentDomain.AssemblyLoad += (_, e) => Attach(e.LoadedAssembly);
            foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
                Attach(assembly);
        }

        // throws when one of them can't be used
        public static void Load(params string[] names)
        {
            foreach (var name in names)
            {
                if (expected.TryGetValue(Key(name), out var library))
                    LoadVerified(library.File, library.Hash);
            }
        }

        // instead of the default probing, which looks next to the exe first
        private static void Attach(Assembly assembly)
        {
            // this one only uses System32, the runtime has no resolver for its own, plugins load theirs from their folder
            if (assembly == typeof(NativeProbing).Assembly || assembly == typeof(object).Assembly || AssemblyLoadContext.GetLoadContext(assembly) != AssemblyLoadContext.Default)
                return;
            // sets its own, a second one is an error
            if (assembly.GetName().Name == "Avalonia.FreeDesktop.AtSpi")
                return;
            try
            {
                NativeLibrary.SetDllImportResolver(assembly, Resolve);
            }
            catch (InvalidOperationException) { }
        }

        private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (expected.TryGetValue(Key(name), out var library))
                return LoadVerified(library.File, library.Hash);
            // the runtime has its own libraries in its folder
            if (!isRelease)
                return IntPtr.Zero;
            if (NativeLibrary.TryLoad(name, assembly, DllImportSearchPath.System32, out var handle))
                return handle;
            throw new DllNotFoundException($"Unable to load {name}.");
        }

        private static IntPtr LoadVerified(string file, string hash)
        {
            lock (loaded)
            {
                if (loaded.TryGetValue(file, out var handle))
                    return handle;

                var path = Path.Combine(System.IO.Directory.Exists(Directory) ? Directory : AppContext.BaseDirectory, file);
                if (!File.Exists(path))
                    throw new DllNotFoundException($"{file} is missing, reinstall AnimeStudio.");

                // stays open until loaded, so the file can't be replaced after the check
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                {
                    if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                        throw new DllNotFoundException($"{file} does not match this build of AnimeStudio, reinstall it.");
                    handle = LoadFile(path);
                }
                loaded[file] = handle;
                return handle;
            }
        }

        private static IntPtr LoadFile(string path)
        {
            if (!OperatingSystem.IsWindows())
                return NativeLibrary.Load(path);
            // NativeLibrary.Load would take the DLLs it needs from its folder
            var handle = LoadLibraryEx(path, IntPtr.Zero, SearchSystem32);
            if (handle == IntPtr.Zero)
                throw new DllNotFoundException($"{Path.GetFileName(path)} can't be loaded: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
            return handle;
        }

        // the same for libSkiaSharp, libSkiaSharp.dll and libSkiaSharp.so
        private static string Key(string name)
        {
            foreach (var extension in new[] { ".dll", ".so", ".dylib" })
            {
                if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    name = name[..^extension.Length];
            }
            return name.StartsWith("lib", StringComparison.Ordinal) ? name[3..] : name;
        }

        private const uint SearchUserDirs = 0x400, SearchSystem32 = 0x800;

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetDefaultDllDirectories(uint flags);

        [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        private static partial IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    }
}
