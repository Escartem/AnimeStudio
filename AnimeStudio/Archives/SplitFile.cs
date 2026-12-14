using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnimeStudio
{
    // level0.split0, level0.split1... from android builds
    public static class SplitFile
    {
        private const string FirstPart = ".split0";
        private static readonly Regex partName = new(@"\.split\d+$", RegexOptions.IgnoreCase);

        public static bool Exists(string path) => File.Exists(path) || File.Exists(path + FirstPart);

        public static Stream OpenRead(string path)
        {
            try
            {
                return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            }
            catch (FileNotFoundException) when (File.Exists(path + FirstPart))
            {
                return new SourceStream(() => new SplitSource(path));
            }
        }

        public static string Find(string directory, string name)
        {
            var path = Path.Combine(directory, name);
            if (Exists(path))
                return path;
            if (!Directory.Exists(directory))
                return null;
            string split = null;
            foreach (var file in FileSearch.All(directory, name + "*"))
            {
                var found = Path.GetFileName(file);
                if (found.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return file;
                if (found.Equals(name + FirstPart, StringComparison.OrdinalIgnoreCase))
                    split ??= file[..^FirstPart.Length];
            }
            return split;
        }

        public static (long Length, DateTime LastWriteUtc)? GetInfo(string path)
        {
            if (!Exists(path))
                return null;
            var files = (File.Exists(path) ? new[] { path } : GetParts(path)).Select(x => new FileInfo(x)).Where(x => x.Exists).ToArray();
            return (files.Sum(x => x.Length), files.Max(x => x.LastWriteTimeUtc));
        }

        public static string[] Join(IEnumerable<string> files)
        {
            var all = files.ToLookup(x => partName.IsMatch(x));
            return all[false].Concat(all[true].Select(x => partName.Replace(x, string.Empty)).Distinct().Where(Exists)).Distinct().ToArray();
        }

        internal static string[] GetParts(string path)
        {
            var count = Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFileName(path) + ".split*").Count(x => partName.IsMatch(x));
            return Enumerable.Range(0, count).Select(i => $"{path}.split{i}").ToArray();
        }
    }

    public sealed class SplitSource : IByteSource
    {
        private readonly List<FileSource> parts = new();
        private readonly List<long> starts = new();

        public long Length { get; }

        public SplitSource(string path)
        {
            try
            {
                foreach (var part in SplitFile.GetParts(path))
                {
                    var source = FileSource.Open(part);
                    parts.Add(source);
                    starts.Add(Length);
                    Length += source.Length;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public int ReadAt(long offset, Span<byte> buffer)
        {
            var index = starts.BinarySearch(offset);
            if (index < 0)
                index = ~index - 1;
            var total = 0;
            while (index < parts.Count && total < buffer.Length)
            {
                var read = parts[index].ReadAt(offset + total - starts[index], buffer[total..]);
                total += read;
                if (read == 0)
                    index++;
            }
            return total;
        }

        public void Dispose() => parts.ForEach(x => x.Dispose());
    }
}
