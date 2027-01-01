using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace AnimeStudio
{
    internal sealed class AssetMapScanner
    {
        // the size is enough to tell big objects apart
        private const uint MaxHashedSize = 16 * 1024 * 1024;

        private readonly AssetsManager manager;
        private readonly MapBuildRequest request;
        private readonly ContainerFinder finder;
        private readonly CancellationToken token;

        private readonly List<(PPtr<Object> Target, string Container)> containers = new();
        private readonly List<(PPtr<Object> Target, string Name)> binDataNames = new();
        private readonly List<(PPtr<Object> GameObject, AssetEntry Entry)> animators = new();
        private Dictionary<(SerializedFile, long), AssetEntry> entries;
        private Dictionary<(SerializedFile, long), string> gameObjectNames;

        public AssetMapScanner(AssetsManager manager, MapBuildRequest request, ContainerFinder finder, CancellationToken token)
        {
            this.manager = manager;
            this.request = request;
            this.finder = finder;
            this.token = token;
        }

        public IEnumerable<AssetEntry> Scan(string file)
        {
            containers.Clear();
            binDataNames.Clear();
            animators.Clear();
            // clearing them is slow after a big bundle
            entries = new();
            gameObjectNames = new();

            var listed = new List<AssetEntry>();
            foreach (var assetsFile in manager.assetsFileList)
            {
                foreach (var info in assetsFile.m_Objects)
                {
                    token.ThrowIfCancellationRequested();
                    var reader = assetsFile.CreateObjectReader(info);
                    var raw = new Object(reader);
                    var entry = new AssetEntry
                    {
                        Source = file,
                        PathID = info.m_PathID,
                        Type = reader.type,
                        Container = "",
                        Offset = assetsFile.offset,
                    };

                    var list = false;
                    // bundle and index objects aren't in their own container
                    var canBeTarget = true;
                    try
                    {
                        list = Describe(entry, reader, out canBeTarget);
                    }
                    catch (Exception e)
                    {
                        Logger.Error(new StringBuilder()
                            .AppendLine("Unable to load object")
                            .AppendLine($"Assets {assetsFile.fileName}")
                            .AppendLine($"Path {assetsFile.originalPath}")
                            .AppendLine($"Type {reader.type}")
                            .AppendLine($"PathID {info.m_PathID}")
                            .Append(e).ToString());
                        manager.Report?.ObjectError(assetsFile.fileName, info.m_PathID);
                    }
                    if (canBeTarget)
                        entries.TryAdd((assetsFile, info.m_PathID), entry);
                    if (list)
                    {
                        entry.Hash = raw.byteSize >= MaxHashedSize ? $"size:{raw.byteSize:x}" : raw.GetHash();
                        listed.Add(entry);
                    }
                }
            }
            ResolveReferences();
            if (finder != null)
                NameContainers(listed);
            return listed.Where(IsWanted);
        }

        private bool Describe(AssetEntry entry, ObjectReader reader, out bool canBeTarget)
        {
            canBeTarget = true;
            var type = reader.type;
            entry.Name = type.ToString();
            switch (type)
            {
                case ClassIDType.AssetBundle when type.CanParse():
                    if (ObjectFactory.Create(reader) is not AssetBundle m_AssetBundle)
                        return false;
                    canBeTarget = false;
                    AddContainers(m_AssetBundle);
                    entry.Name = m_AssetBundle.m_Name;
                    return type.CanExport();
                case ClassIDType.GameObject when type.CanParse():
                    if (ObjectFactory.Create(reader) is not GameObject m_GameObject)
                        return false;
                    entry.Name = m_GameObject.m_Name;
                    gameObjectNames[(reader.assetsFile, reader.m_PathID)] = m_GameObject.m_Name;
                    return type.CanExport();
                case ClassIDType.Shader when type.CanParse():
                    entry.Name = reader.ReadAlignedString();
                    // the name is in the parsed form, but some HSR shaders are over 100MB and take GBs to parse
                    if (string.IsNullOrEmpty(entry.Name))
                        entry.Name = $"Shader #{reader.m_PathID}";
                    return type.CanExport();
                case ClassIDType.Animator when type.CanParse():
                    animators.Add((new PPtr<Object>(reader), entry));
                    return type.CanExport();
                case ClassIDType.MiHoYoBinData when type.CanParse():
                    return type.CanExport();
                case ClassIDType.NapAssetBundleIndexAsset when type.CanParse():
                    entry.Name = new NapAssetBundleIndexAsset(reader).Name;
                    return type.CanExport();
                case ClassIDType.IndexObject when type.CanParse():
                    if (ObjectFactory.Create(reader) is not IndexObject m_IndexObject)
                        return false;
                    canBeTarget = false;
                    foreach (var index in m_IndexObject.AssetMap)
                        binDataNames.Add((index.Value.Object, index.Key));
                    return type.CanExport();
                case ClassIDType.Font when type.CanExport():
                case ClassIDType.Material when type.CanExport():
                case ClassIDType.Texture when type.CanExport():
                case ClassIDType.Mesh when type.CanExport():
                case ClassIDType.Sprite when type.CanExport():
                case ClassIDType.TextAsset when type.CanExport():
                case ClassIDType.Texture2D when type.CanExport():
                case ClassIDType.VideoClip when type.CanExport():
                case ClassIDType.AudioClip when type.CanExport():
                case ClassIDType.AnimationClip when type.CanExport():
                    entry.Name = reader.ReadAlignedString();
                    return true;
                case ClassIDType.MonoBehaviour when type.CanParse():
                    var name = new MonoBehaviour(reader).Name;
                    if (!string.IsNullOrWhiteSpace(name))
                        entry.Name = name;
                    return true;
                default:
                    return !request.OnlyExportable;
            }
        }

        private void AddContainers(AssetBundle m_AssetBundle)
        {
            var preload = m_AssetBundle.m_PreloadTable;
            foreach (var (container, info) in m_AssetBundle.m_Container)
            {
                var end = Math.Min(info.preloadIndex + info.preloadSize, preload.Count);
                for (int i = Math.Max(info.preloadIndex, 0); i < end; i++)
                    containers.Add((preload[i], container));
            }
        }

        private void ResolveReferences()
        {
            foreach (var (gameObject, entry) in animators)
            {
                if (gameObject.TryGetInfo(out var file, out var info) && gameObjectNames.TryGetValue((file, info.m_PathID), out var name))
                    entry.Name = name;
            }
            foreach (var (target, name) in binDataNames)
            {
                if (!TryGetEntry(target, out var entry) || entry.Type != ClassIDType.MiHoYoBinData)
                    continue;
                if (int.TryParse(name, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash))
                {
                    entry.Name = name;
                    entry.Container = hash.ToString();
                }
                else
                {
                    entry.Name = $"BinFile #{entry.PathID}";
                }
            }
            foreach (var (target, container) in containers)
            {
                if (TryGetEntry(target, out var entry))
                    entry.Container = container;
            }
        }

        // before the filters, they are for the paths
        private void NameContainers(List<AssetEntry> listed)
        {
            var paths = new Dictionary<string, string>();
            foreach (var entry in listed)
            {
                if (string.IsNullOrEmpty(entry.Container))
                    continue;
                if (!paths.TryGetValue(entry.Container, out var path))
                    paths.Add(entry.Container, path = finder(entry.Container, entry.Source));
                if (string.IsNullOrEmpty(path))
                    continue;
                entry.Container = path;
                if (entry.Type == ClassIDType.MiHoYoBinData)
                    entry.Name = Path.GetFileNameWithoutExtension(path);
            }
        }

        private bool TryGetEntry(PPtr<Object> target, out AssetEntry entry)
        {
            entry = null;
            return target.TryGetInfo(out var file, out var info) && entries.TryGetValue((file, info.m_PathID), out entry);
        }

        private bool IsWanted(AssetEntry entry) =>
            (request.NameFilters.IsNullOrEmpty() || request.NameFilters.Any(x => x.IsMatch(entry.Name)))
            && (request.TypeFilters.IsNullOrEmpty() || request.TypeFilters.Contains(entry.Type))
            && (request.ContainerFilters.IsNullOrEmpty() || request.ContainerFilters.Any(x => x.IsMatch(entry.Container)));
    }
}
