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
                return new SplitStream(path);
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

    public sealed class SplitStream : Stream
    {
        private readonly SplitSource source;
        private readonly byte[] buffer = new byte[64 * 1024];
        private long bufferStart;
        private int bufferLength;

        public string Path { get; }

        public SplitStream(string path)
        {
            Path = path;
            source = new SplitSource(path);
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => source.Length;
        public override long Position { get; set; }

        public override int Read(byte[] destination, int offset, int count) => Read(destination.AsSpan(offset, count));

        // like FileStream, only short at the end of the file
        public override int Read(Span<byte> destination)
        {
            var total = 0;
            while (total < destination.Length)
            {
                var left = destination[total..];
                int read;
                if (Position >= bufferStart && Position < bufferStart + bufferLength)
                {
                    var start = (int)(Position - bufferStart);
                    read = Math.Min(left.Length, bufferLength - start);
                    buffer.AsSpan(start, read).CopyTo(left);
                }
                else if (left.Length >= buffer.Length)
                {
                    read = source.ReadAt(Position, left);
                }
                else
                {
                    bufferStart = Position;
                    bufferLength = source.ReadAt(Position, buffer);
                    if (bufferLength == 0)
                        break;
                    continue;
                }
                if (read == 0)
                    break;
                Position += read;
                total += read;
            }
            return total;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            _ => Length + offset,
        };

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                source.Dispose();
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] source, int offset, int count) => throw new NotSupportedException();
    }
}
