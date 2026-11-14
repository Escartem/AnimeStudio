using System;
using System.IO;
using System.Linq;

namespace AnimeStudio.App
{
    public static class SafePath
    {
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
            return Path.GetInvalidFileNameChars().Aggregate(name, (current, c) => current.Replace(c, '_'));
        }
    }
}
