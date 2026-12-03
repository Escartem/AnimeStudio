using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    public static class FileSearch
    {
        private static readonly EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
            MatchCasing = MatchCasing.CaseInsensitive,
        };

        public static IEnumerable<FileInfo> Infos(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", options);

        public static IEnumerable<string> All(string folder, string pattern = "*") => Directory.EnumerateFiles(folder, pattern, options);
    }
}
