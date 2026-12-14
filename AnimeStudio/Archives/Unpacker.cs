using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    public static class Unpacker
    {
        private const int BufferSize = 128 * 1024;

        // one after the other, on the disk when it's too much for the memory
        public static Stream Unpack(IEnumerable<Stream> parts, long expectedLength = 0)
        {
            var limit = Math.Min(ArchiveFile.SpillBlockSize, Array.MaxLength);
            var memory = new MemoryStream(expectedLength <= limit ? (int)expectedLength : 0);
            TempSource file = null;
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                foreach (var part in parts)
                {
                    using (part)
                    {
                        int read;
                        while ((read = part.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (file == null && Math.Max(memory.Length + read, expectedLength) > limit)
                            {
                                file = new TempSource();
                                file.Append(memory.GetBuffer().AsSpan(0, (int)memory.Length));
                                memory = null;
                            }
                            if (file != null)
                                file.Append(buffer.AsSpan(0, read));
                            else
                                memory.Write(buffer, 0, read);
                        }
                    }
                }
                if (file != null)
                {
                    using var shared = new SharedSource(file);
                    return new SourceStream(shared.Share);
                }
                memory.Position = 0;
                return memory;
            }
            catch
            {
                file?.Dispose();
                throw;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }
}
