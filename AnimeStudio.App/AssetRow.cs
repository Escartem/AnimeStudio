using System;
using System.Collections.Concurrent;
using System.ComponentModel;

namespace AnimeStudio.App
{
    public sealed class AssetRow : INotifyPropertyChanged
    {
        private static readonly ConcurrentDictionary<ClassIDType, string> typeNames = new();

        // Kept objects are held, the others are read again when asked for.
        private readonly Object keptAsset;
        public readonly SerializedFile SourceFile;
        public ClassIDType Type { get; }
        public long PathID { get; }
        public string Name { get; set; }
        public string Container { get; set; } = string.Empty;
        public long FullSize { get; set; }
        public int Index { get; set; }
        public int SceneNode { get; set; } = -1;
        public string InfoText { get; set; }
        public int ViewPosition { get; set; } = -1;

        public readonly bool IsVirtual;
        public readonly string ExternalPath;
        public string VirtualContent;

        private string hash;

        public event PropertyChangedEventHandler PropertyChanged;

        public AssetRow(Object asset)
        {
            keptAsset = ObjectFactory.IsAlwaysKept(asset.type) ? asset : null;
            Name = asset.Name;
            SourceFile = asset.assetsFile;
            Type = asset.type;
            PathID = asset.m_PathID;
            FullSize = asset.byteSize;
        }

        public AssetRow(SerializedFile file, ObjectInfo info, string name)
        {
            Name = name;
            SourceFile = file;
            Type = SerializedFile.TypeOf(info);
            PathID = info.m_PathID;
            FullSize = info.byteSize;
        }

        internal AssetRow(SerializedFile file, ClassIDType type, long pathID, string name, long fullSize, string hash)
        {
            Name = name;
            SourceFile = file;
            Type = type;
            PathID = pathID;
            FullSize = fullSize;
            this.hash = hash;
        }

        public AssetRow(string name, ClassIDType type, string externalPath, long fullSize, string container = "")
        {
            Name = name;
            Type = type;
            FullSize = fullSize;
            Container = container ?? string.Empty;
            IsVirtual = true;
            ExternalPath = externalPath;
            hash = string.Empty;
        }

        public string TypeString => GetTypeName(Type);

        // null for virtual rows, can read the object so callers hold AssetIo
        public Object Asset => keptAsset ?? (SourceFile != null && SourceFile.TryGetObject(PathID, out var asset) ? asset : null);

        public (SerializedFile File, long PathID) Key => (SourceFile, PathID);

        public string Hash => hash ??= SourceFile.TryGetInfo(PathID, out var info) ? SourceFile.GetRawHash(info) : string.Empty;
        public bool HasHash => hash != null;
        public string CachedHash => hash;

        public void NotifyDisplayChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        public string SourcePath => SourceFile?.originalPath ?? SourceFile?.fullName ?? ExternalPath;

        public static string GetTypeName(ClassIDType type) => typeNames.GetOrAdd(type, t => t.ToString());
    }
}
