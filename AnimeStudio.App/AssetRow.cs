using System;
using System.Collections.Concurrent;
using System.ComponentModel;

namespace AnimeStudio.App
{
    public sealed class AssetRow : INotifyPropertyChanged
    {
        private static readonly ConcurrentDictionary<ClassIDType, string> typeNames = new();

        public readonly Object Asset;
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
            Asset = asset;
            Name = asset.Name;
            SourceFile = asset.assetsFile;
            Type = asset.type;
            PathID = asset.m_PathID;
            FullSize = asset.byteSize;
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

        public string Hash => hash ??= Asset.GetHash();
        public bool HasHash => hash != null;
        public string CachedHash => hash;

        public void NotifyDisplayChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        public string SourcePath => SourceFile?.originalPath ?? SourceFile?.fullName ?? ExternalPath;

        public static string GetTypeName(ClassIDType type) => typeNames.GetOrAdd(type, t => t.ToString());
    }
}
