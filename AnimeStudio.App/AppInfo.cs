using System.Linq;
using System.Reflection;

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
    }
}
