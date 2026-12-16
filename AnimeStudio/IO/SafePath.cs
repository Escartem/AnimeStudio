using System;
using System.Buffers;
using System.IO;
using System.Linq;

namespace AnimeStudio
{
    public static class SafePath
    {
        private static readonly SearchValues<char> invalid = SearchValues.Create(Path.GetInvalidFileNameChars());

        public static string Combine(string root, string path)
            => (path ?? string.Empty).Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(x => x != ".")
                .Aggregate(root, (current, name) => Path.Combine(current, FolderName(name)));

        public static string FileName(string name)
        {
            if (name.Length >= 260)
                return Path.GetRandomFileName();
            // ".." and the like would leave the folder
            if (name.Length > 0 && name.All(x => x is '.' or ' '))
                return new string('_', name.Length);
            if (name.AsSpan().ContainsAny(invalid))
                name = string.Create(name.Length, name, static (result, source) => source.AsSpan().ReplaceAny(result, invalid, '_'));
            return IsDevice(name) ? "_" + name : name;
        }

        // Windows drops the dots and spaces at the end of folders, the files inside of them are not found then
        public static string FolderName(string name)
        {
            name = FileName(name);
            var end = name.AsSpan().TrimEnd(". ").Length;
            return end == name.Length ? name : name[..end].PadRight(name.Length, '_');
        }

        // Windows writes to the device, with any extension
        private static bool IsDevice(string name)
        {
            var stem = name.AsSpan(0, name.IndexOf('.') is var dot and >= 0 ? dot : name.Length).TrimEnd(' ');
            return stem.Length switch
            {
                3 => stem.Equals("con", StringComparison.OrdinalIgnoreCase) || stem.Equals("nul", StringComparison.OrdinalIgnoreCase)
                    || stem.Equals("aux", StringComparison.OrdinalIgnoreCase) || stem.Equals("prn", StringComparison.OrdinalIgnoreCase),
                4 => char.IsDigit(stem[3]) && (stem.StartsWith("com", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("lpt", StringComparison.OrdinalIgnoreCase)),
                _ => false,
            };
        }
    }
}
