using System.IO;
using System.IO.Compression;
using Org.Brotli.Dec;

namespace AnimeStudio
{
    internal static class CompressedFile
    {
        public static FileReader OpenGZip(FileReader reader) => Open(reader, new GZipStream(reader.BaseStream, CompressionMode.Decompress));

        public static FileReader OpenBrotli(FileReader reader) => Open(reader, new BrotliInputStream(reader.BaseStream));

        private static FileReader Open(FileReader reader, Stream decompressed)
        {
            using (reader)
            using (decompressed)
            {
                var stream = new MemoryStream();
                decompressed.CopyTo(stream);
                stream.Position = 0;
                return new FileReader(reader.FullPath, stream);
            }
        }
    }
}
