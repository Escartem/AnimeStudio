using System;
using System.IO;

namespace AnimeStudio
{
    public class ResourceReader
    {
        private readonly string path;
        private readonly SerializedFile assetsFile;
        private readonly long offset;
        private readonly long size;
        private volatile BinaryReader reader;

        public int Size { get => (int)size; }

        public ResourceReader(string path, SerializedFile assetsFile, long offset, long size)
        {
            this.path = path;
            this.assetsFile = assetsFile;
            this.offset = offset;
            this.size = size;
        }

        public ResourceReader(BinaryReader reader, long offset, long size)
        {
            this.reader = reader;
            this.offset = offset;
            this.size = size;
        }

        // set last, sprites of the same texture call this from several threads
        private BinaryReader GetReader() => reader ??= FindReader();

        private BinaryReader FindReader()
        {
            var manager = assetsFile.assetsManager;
            var fileName = Path.GetFileName(path);
            if (manager.TryGetResourceReader(fileName, out var found))
                return found;
            var filePath = SplitFile.Find(Path.GetDirectoryName(assetsFile.fullName), fileName)
                ?? throw new FileNotFoundException($"Can't find the resource file {fileName}");
            var opened = new BinaryReader(SplitFile.OpenRead(filePath));
            if (manager.AddResourceReader(fileName, opened))
                return opened;
            opened.Dispose();
            return manager.TryGetResourceReader(fileName, out found) ? found : throw new FileNotFoundException($"The resource file {fileName} was closed");
        }

        public byte[] GetData()
        {
            var binaryReader = GetReader();
            lock (binaryReader)
            {
                binaryReader.BaseStream.Position = offset;
                return binaryReader.ReadBytes((int)size);
            }
        }

        public void GetData(byte[] buff)
        {
            var binaryReader = GetReader();
            lock (binaryReader)
            {
                binaryReader.BaseStream.Position = offset;
                binaryReader.BaseStream.ReadAtLeast(buff.AsSpan(0, (int)size), (int)size, throwOnEndOfStream: false);
            }
        }

        public void WriteData(string path)
        {
            var binaryReader = GetReader();
            using var writer = File.Create(path);
            lock (binaryReader)
            {
                binaryReader.BaseStream.Position = offset;
                binaryReader.BaseStream.CopyTo(writer, size);
            }
        }
    }
}
