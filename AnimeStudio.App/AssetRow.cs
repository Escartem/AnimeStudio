using System.Collections.Concurrent;
using System.ComponentModel;

namespace AnimeStudio.App
{
    // a big game has millions of these, what few rows need is in Extra
    public sealed class AssetRow : INotifyPropertyChanged
    {
        private static readonly ConcurrentDictionary<ClassIDType, string> typeNames = new();

        private sealed class Extra
        {
            public string InfoText;
            public string ExternalPath;
            public string VirtualContent;
            public PropertyChangedEventHandler Changed;
        }

        private Extra extra;
        private Extra Extras => extra ??= new Extra();

        public readonly SerializedFile SourceFile;
        public long PathID { get; }
        public string Name { get; set; }
        public string Container { get; set; } = string.Empty;
        public long FullSize { get; set; }
        private string hash;
        public ClassIDType Type { get; }
        public int Index { get; set; }
        public int SceneNode { get; set; } = -1;
        public int ViewPosition { get; set; } = -1;

        public bool IsVirtual => extra?.ExternalPath != null;
        public string ExternalPath => extra?.ExternalPath;
        public string VirtualContent { get => extra?.VirtualContent; set => Extras.VirtualContent = value; }
        public string InfoText
        {
            get => extra?.InfoText;
            set
            {
                if (value != null || extra != null)
                    Extras.InfoText = value;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged
        {
            add => Extras.Changed += value;
            remove
            {
                if (extra != null)
                    extra.Changed -= value;
            }
        }

        public AssetRow(Object asset)
        {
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
            Extras.ExternalPath = externalPath ?? string.Empty;
            hash = string.Empty;
        }

        public string TypeString => GetTypeName(Type);

        // null for virtual rows, can read the object so callers hold AssetIo
        public Object Asset => SourceFile != null && SourceFile.TryGetObject(PathID, out var asset) ? asset : null;

        public (SerializedFile File, long PathID) Key => (SourceFile, PathID);

        public string Hash => hash ??= SourceFile.TryGetInfo(PathID, out var info) ? SourceFile.GetRawHash(info) : string.Empty;
        public bool HasHash => hash != null;
        public string CachedHash => hash;

        public void NotifyDisplayChanged() => extra?.Changed?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        public string SourcePath => SourceFile?.originalPath ?? SourceFile?.fullName ?? ExternalPath;

        public static string GetTypeName(ClassIDType type) => typeNames.GetOrAdd(type, t => t.ToString());
    }
}
