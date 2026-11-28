using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace AnimeStudio.App
{
    public static class AppInfo
    {
        private static readonly string informational =
            typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

        public static string Version { get; } = informational.Split('+')[0];

        public static string Commit { get; } = informational.Contains('+')
            ? informational[(informational.IndexOf('+') + 1)..] is { Length: > 7 } sha ? sha[..7] : informational[(informational.IndexOf('+') + 1)..]
            : string.Empty;

        public static string BuildDate { get; } =
            typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "BuildDate")?.Value ?? string.Empty;

        public static string DisplayVersion { get; } = Commit.Length > 0 ? $"{Version} ({Commit})" : Version;

        // same as the release names, win-x64
        public static string Platform { get; } =
            (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux" : "unknown")
            + "-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
    }
}
