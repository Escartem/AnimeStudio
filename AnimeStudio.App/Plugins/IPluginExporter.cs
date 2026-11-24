using System;
using System.IO;

namespace AnimeStudio.App
{
    // used on several threads, except for the types that can't be shared (AssetIo.IsShareable)
    public interface IPluginExporter
    {
        // called for every exported asset, don't read them here
        bool CanExport(AssetRow asset);

        bool Export(PluginExport export);
    }

    public sealed class PluginExport
    {
        private readonly Func<string, string> newFile;

        public AssetRow Row { get; }
        public Object Asset { get; }
        public StudioContext Context { get; }
        public string Folder { get; }

        internal PluginExport(AssetRow row, Object asset, StudioContext context, string folder, Func<string, string> newFile)
        {
            Row = row;
            Asset = asset;
            Context = context;
            Folder = folder;
            this.newFile = newFile;
        }

        // null when the file is already there and duplicates aren't allowed
        public string NewFile(string extension) => newFile(extension);

        public bool Write(string extension, byte[] data)
        {
            if (NewFile(extension) is not { } path)
                return false;
            File.WriteAllBytes(path, data);
            return true;
        }

        public bool Write(string extension, string text)
        {
            if (NewFile(extension) is not { } path)
                return false;
            File.WriteAllText(path, text);
            return true;
        }
    }
}
