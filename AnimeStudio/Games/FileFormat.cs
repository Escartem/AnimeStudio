using System;

namespace AnimeStudio
{
    // on the signature, before the compressed and serialized checks, or after the zip one
    public enum FormatStage { Signature, Early, Late }

    public abstract class FileFormat
    {
        public abstract FormatStage Stage { get; }

        // null when the file isn't in this format, with the reader back at 0
        public abstract FileType? Detect(FileReader reader, string signature);

        public virtual FileType? Type => null;

        public virtual ArchiveFile Open(FileReader reader, Game game) => throw new NotSupportedException($"Unsupported game block file type {reader.FileType}");

        public virtual OffsetStream OpenBlocks(FileReader reader, Game game) => null;

        public virtual bool MayHoldManyArchives => false;

        public virtual string ExpectedGameClass => nameof(Mr0k);
    }
}
