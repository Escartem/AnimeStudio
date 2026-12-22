using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace AnimeStudio.App
{
    // programs are started with their full path, the folder of the exe comes first in the search
    public static class Shell
    {
        public static void OpenFolder(string path)
        {
            if (!Directory.Exists(path))
            {
                Logger.Warning($"Unable to open {path}: the folder doesn't exist");
                return;
            }
            // for the folder x without the slash Windows starts the x.exe next to it
            path = Path.GetFullPath(path);
            Open(Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar);
        }

        public static void OpenUrl(string url)
        {
            // a file would be run
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                Open(url);
        }

        public static void RevealFile(string path)
        {
            if (!File.Exists(path) && File.Exists(path + ".split0"))
                path += ".split0";
            try
            {
                if (OperatingSystem.IsWindows())
                    Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select, \"{path}\"");
                else if (OperatingSystem.IsMacOS())
                    Process.Start("/usr/bin/open", new[] { "-R", path });
                else
                    OpenFolder(Path.GetDirectoryName(path));
            }
            catch (Exception e)
            {
                Logger.Warning($"Unable to reveal {path}: {e.Message}");
            }
        }

        private static void Open(string target)
        {
            try
            {
                if (OperatingSystem.IsLinux())
                    Process.Start(FindInPath("xdg-open"), new[] { target });
                else
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception e)
            {
                Logger.Warning($"Unable to open {target}: {e.Message}");
            }
        }

        private static string FindInPath(string program) => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator)
            .Where(Path.IsPathRooted).Select(x => Path.Combine(x, program)).FirstOrDefault(File.Exists) ?? "/usr/bin/" + program;
    }
}
