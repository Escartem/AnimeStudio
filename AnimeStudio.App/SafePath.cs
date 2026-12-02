using System;
using System.Buffers;
using System.IO;
using System.Linq;

namespace AnimeStudio.App
{
    public static class SafePath
    {
        private static readonly SearchValues<char> invalid = SearchValues.Create(Path.GetInvalidFileNameChars());

        public static string Combine(string root, string path)
            => (path ?? string.Empty).Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(x => x != ".")
                .Aggregate(root, (current, name) => Path.Combine(current, FileName(name)));

        public static string FileName(string name)
        {
            if (name.Length >= 260)
                return Path.GetRandomFileName();
            // ".." and the like would leave the folder
            if (name.Length > 0 && name.All(x => x is '.' or ' '))
                return new string('_', name.Length);
            if (!name.AsSpan().ContainsAny(invalid))
                return name;
            return string.Create(name.Length, name, static (result, source) => source.AsSpan().ReplaceAny(result, invalid, '_'));
        }
    }
}
