using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace AnimeStudio.App
{
    public sealed class CatalogOptions
    {
        public bool DisplayAll { get; init; }
        public bool IncludeExportableTypes { get; init; }
        public bool IncludeModelGameObjects { get; init; }
        public bool SkipContainer { get; init; }
        public bool UseBundleContainerName { get; init; }
        public bool BuildScene { get; init; } = true;
    }

    public sealed class CatalogBuilder
    {
        private static readonly HashSet<Type> ExportableClasses = new()
        {
            typeof(Texture2D), typeof(AudioClip), typeof(VideoClip), typeof(Mesh), typeof(TextAsset), typeof(AnimationClip),
            typeof(Font), typeof(MovieTexture), typeof(Material), typeof(MiHoYoBinData), typeof(Shader), typeof(MonoBehaviour),
        };

        private readonly StudioContext context;
        private readonly CatalogOptions options;
        private readonly Action<string> status;

        public CatalogBuilder(StudioContext context, CatalogOptions options, Action<string> status = null)
        {
            this.context = context;
            this.options = options;
            this.status = status ?? (_ => { });
        }

        public AssetCatalog Build(CancellationToken token, int startIndex = 0)
        {
            var latencyMode = System.Runtime.GCSettings.LatencyMode;
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.Batch;
            try
            {
                return BuildCore(token, startIndex);
            }
            finally
            {
                System.Runtime.GCSettings.LatencyMode = latencyMode;
            }
        }

        private AssetCatalog BuildCore(CancellationToken token, int startIndex)
        {
            var manager = context.AssetsManager;
            var rows = BuildRows(manager, token, startIndex, out var productName);
            var scene = options.BuildScene ? BuildScene(manager, rows, token) : new SceneGraph();
            foreach (var assetsFile in manager.assetsFileList)
                assetsFile.ReleaseSceneRecords();
            var classes = options.BuildScene ? BuildClassStructures(manager, token) : Array.Empty<ClassStructureGroup>();
            manager.ReleaseParkedObjectTables();
            return NameContainers(new AssetCatalog(rows, scene, classes, productName));
        }

        private AssetCatalog NameContainers(AssetCatalog catalog)
        {
            if (!options.SkipContainer)
                ContainerResolver.Update(catalog, context.Game, context.Z3Paths);
            return catalog;
        }

        public AssetCatalog Rebuild(AssetCatalog current, CancellationToken token)
        {
            ContainerResolver.Restore(current);
            var known = new Dictionary<(SerializedFile, long), AssetRow>(current.Rows.Count);
            foreach (var row in current.Rows)
            {
                if (row.SourceFile != null)
                    known.TryAdd(row.Key, row);
            }
            // the scene is already built, new rows of components are linked from their GameObject
            var nodes = options.DisplayAll ? current.Scene.GameObjectNodes() : null;
            var links = new List<(PPtr<Component> Component, int Node)>();
            var rows = BuildRows(context.AssetsManager, token, 0, out _, known, m_GameObject =>
            {
                if (nodes != null && nodes.TryGetValue((m_GameObject.assetsFile, m_GameObject.m_PathID), out var node))
                    links.AddRange(m_GameObject.m_Components.Select(x => (x, node)));
            });
            if (links.Count > 0)
            {
                var unlinked = rows.Where(x => x.SceneNode < 0).ToDictionary(x => x.Key);
                foreach (var (component, node) in links)
                {
                    if (component.TryGetInfo(out var file, out var info) && unlinked.TryGetValue((file, info.m_PathID), out var row))
                        row.SceneNode = node;
                }
            }
            rows.AddRange(current.Rows.Where(x => x.IsVirtual));
            return NameContainers(current.WithRows(rows));
        }

        private List<AssetRow> BuildRows(AssetsManager manager, CancellationToken token, int index, out string productName,
            Dictionary<(SerializedFile, long), AssetRow> known = null, Action<GameObject> onGameObject = null)
        {
            status("Building asset list...");
            productName = null;

            var objectCount = manager.assetsFileList.Sum(x => x.m_Objects.Count);
            var rows = new List<AssetRow>();
            var binDataNames = new List<(PPtr<Object>, string)>();
            var containerSources = new List<Object>();
            var assetBundleName = string.Empty;
            var filter = new HashSet<AssetFilterDataItem>(manager.FilterData.Items, new AssetFilterDataItemEqualityComparer());
            var scriptNames = new Dictionary<(SerializedFile, long), string>();
            string NameOf(SerializedFile file, in ObjectSummary summary)
            {
                if (summary.Name != null)
                    return summary.Name;
                var script = summary.Script;
                if (!file.TryResolve(script.FileID, out var scriptFile) || !scriptFile.TryGetInfo(script.PathID, out var scriptInfo))
                    return string.Empty;
                if (!scriptNames.TryGetValue((scriptFile, script.PathID), out var name))
                    scriptNames[(scriptFile, script.PathID)] = name = manager.Intern(scriptFile.ReadObjectUncached(scriptInfo)?.Name ?? string.Empty);
                return name;
            }
            var probe = new AssetFilterDataItem();
            var processed = 0;

            Progress.Reset();
            Logger.Info($"Loading {objectCount} objects from {manager.assetsFileList.Count} files.");
            foreach (var assetsFile in manager.assetsFileList)
            {
                foreach (var info in assetsFile.ObjectInfos)
                {
                    token.ThrowIfCancellationRequested();
                    Progress.Report(++processed, objectCount);

                    // types that can't be exported aren't read, kept ones are since bundle and index objects feed the other rows
                    var type = SerializedFile.TypeOf(info);
                    var keep = ObjectFactory.IsKept(type) || ObjectFactory.IsCatalogOnly(type);
                    var sceneObject = !keep && ObjectFactory.IsSceneType(type);
                    var modelGameObject = type == ClassIDType.GameObject && options.IncludeModelGameObjects && type.CanExport();
                    if (sceneObject && !options.DisplayAll && !modelGameObject && !(options.IncludeExportableTypes && type.CanExport()))
                    {
                        // still counted, or the numbers of unnamed assets would depend on the memory strategy
                        if (filter.Count == 0)
                            index++;
                        continue;
                    }
                    if (!options.DisplayAll && !keep && !sceneObject && !type.CanExport())
                        continue;
                    AssetRow listed = null;
                    if (known != null && !keep && !sceneObject && known.TryGetValue((assetsFile, info.m_PathID), out listed))
                    {
                        if (options.DisplayAll || ExportableClasses.Contains(ObjectFactory.ClassOf(type)))
                        {
                            listed.Index = index++;
                            listed.Container = string.Empty;
                            rows.Add(listed);
                        }
                        continue;
                    }
                    Object asset = null;
                    var recorded = keep || sceneObject ? null : assetsFile.SummaryOf(info);
                    if (recorded == null)
                    {
                        asset = modelGameObject && sceneObject
                            ? (assetsFile.TryGetObject(info.m_PathID, out var linked) ? linked : null)
                            : assetsFile.ReadObjectUncached(info);
                        if (asset == null)
                            continue;
                        recorded = ObjectSummary.From(asset);
                    }
                    var summary = recorded.Value;

                    if (filter.Count > 0 && summary.ParsedType != typeof(AssetBundle) && summary.ParsedType != typeof(ResourceManager))
                    {
                        probe.Source = assetsFile.fullName;
                        probe.Name = NameOf(assetsFile, summary);
                        probe.PathID = info.m_PathID;
                        probe.Type = type;
                        if (!filter.Contains(probe))
                            continue;
                    }

                    var rowIndex = index++;
                    var exportable = false;
                    if (keep || sceneObject)
                    {
                        switch (asset)
                        {
                            case GameObject m_GameObject:
                                exportable = options.IncludeModelGameObjects && ClassIDType.GameObject.CanExport() && m_GameObject.HasModel();
                                break;
                            case PlayerSettings m_PlayerSettings:
                                productName = m_PlayerSettings.productName;
                                exportable = ClassIDType.PlayerSettings.CanExport();
                                break;
                            case AssetBundle m_AssetBundle:
                                assetBundleName = m_AssetBundle.Name;
                                containerSources.Add(m_AssetBundle);
                                exportable = ClassIDType.AssetBundle.CanExport();
                                break;
                            case IndexObject m_IndexObject:
                                foreach (var entry in m_IndexObject.AssetMap)
                                    binDataNames.Add((entry.Value.Object, entry.Key));
                                exportable = ClassIDType.IndexObject.CanExport();
                                break;
                            case ResourceManager m_ResourceManager:
                                containerSources.Add(m_ResourceManager);
                                exportable = ClassIDType.ResourceManager.CanExport();
                                break;
                            case Sprite _ when ClassIDType.Sprite.CanExport():
                            case NapAssetBundleIndexAsset _ when ClassIDType.NapAssetBundleIndexAsset.CanExport():
                            case Animator _ when ClassIDType.Animator.CanExport():
                                exportable = true;
                                break;
                        }
                    }
                    else
                    {
                        exportable = ExportableClasses.Contains(summary.ParsedType) && type.CanExport();
                    }
                    if (!exportable && options.IncludeExportableTypes && type.CanExport())
                        exportable = true;
                    if (!exportable && !options.DisplayAll)
                        continue;

                    var row = asset != null ? new AssetRow(asset) : new AssetRow(assetsFile, info, NameOf(assetsFile, summary));
                    row.Index = rowIndex;
                    if (known != null && known.TryGetValue(row.Key, out listed))
                        row.SceneNode = listed.SceneNode;
                    if (asset is GameObject listedObject)
                        onGameObject?.Invoke(listedObject);
                    row.FullSize = summary.FullSize;
                    if (row.Name == "")
                        row.Name = row.TypeString + "#" + rowIndex;
                    rows.Add(row);
                }
            }

            var finder = new RowFinder(rows);
            if (binDataNames.Count > 0)
            {
                status("Naming binary data...");
                Progress.Reset();
            }
            for (var i = 0; i < binDataNames.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                Progress.Report(i + 1, binDataNames.Count);
                var (pptr, name) = binDataNames[i];
                if (pptr.TryGetInfo(out var binFile, out var binInfo) && finder.TryGet(binFile, binInfo.m_PathID, out var row)
                    && row.Type == ClassIDType.MiHoYoBinData && ClassIDType.MiHoYoBinData.CanParse())
                {
                    if (int.TryParse(name, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash))
                    {
                        row.Name = name;
                        row.Container = options.UseBundleContainerName ? assetBundleName : hash.ToString();
                    }
                    else
                    {
                        row.Name = $"BinFile #{row.PathID}";
                    }
                }
            }

            if (!options.SkipContainer)
            {
                status("Resolving containers...");
                Progress.Reset();
                for (var i = 0; i < containerSources.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    Progress.Report(i + 1, containerSources.Count);
                    SetContainers(containerSources[i], finder);
                }
            }

            foreach (var assetsFile in manager.assetsFileList)
            {
                foreach (var obj in assetsFile.KeptObjects.Where(x => ObjectFactory.IsCatalogOnly(x.type)).ToList())
                    assetsFile.Release(obj);
            }

            return rows;
        }

        private void SetContainers(Object source, RowFinder finder)
        {
            void Set(FileRef reference, string container)
            {
                if (source.assetsFile.TryResolve(reference.FileID, out var file) && finder.TryGet(file, reference.PathID, out var row))
                    row.Container = container;
            }

            if (source is ResourceManager m_ResourceManager)
            {
                foreach (var (container, pptr) in m_ResourceManager.m_Container)
                    Set(FileRef.Of(pptr), container);
                return;
            }
            var m_AssetBundle = (AssetBundle)source;
            foreach (var m_Container in m_AssetBundle.m_Container)
            {
                var preloadIndex = m_Container.Value.preloadIndex;
                if (preloadIndex < 0)
                {
                    Logger.Warning($"preloadIndex {preloadIndex} is out of preloadTable range");
                    continue;
                }

                var containerName = options.UseBundleContainerName && int.TryParse(m_Container.Key, out _)
                    ? m_AssetBundle.Name
                    : m_Container.Key;
                var preloadEnd = Math.Min(preloadIndex + m_Container.Value.preloadSize, m_AssetBundle.m_PreloadTable.Count);
                if (preloadEnd < preloadIndex + m_Container.Value.preloadSize)
                    Logger.Info($"Failed to add container {m_Container.Key}");
                for (int k = preloadIndex; k < preloadEnd; k++)
                    Set(m_AssetBundle.m_PreloadTable.ReferenceAt(k), containerName);
            }
        }

        private SceneGraph BuildScene(AssetsManager manager, List<AssetRow> rows, CancellationToken token)
        {
            status("Building tree structure...");

            var scene = new SceneGraph();
            var resolver = new SceneResolver();
            var finder = new RowFinder(rows);
            // node of each GameObject plus one, 0 until it has one
            var nodes = new Dictionary<SerializedFile, int[]>();
            int NodeOf(SerializedFile file, in SceneObject gameObject)
            {
                if (!nodes.TryGetValue(file, out var ofFile))
                    nodes.Add(file, ofFile = new int[file.GameObjectCount]);
                ref var node = ref ofFile[gameObject.Ordinal];
                if (node == 0)
                    node = scene.AddNode(gameObject.Name, file, gameObject.PathID, resolver.HasModel(file, gameObject)) + 1;
                return node - 1;
            }
            void Link(SerializedFile from, FileRef reference, int node)
            {
                if (from.TryResolve(reference.FileID, out var file) && finder.TryGet(file, reference.PathID, out var row))
                    row.SceneNode = node;
            }

            var components = new List<FileRef>();
            var files = manager.assetsFileList.GroupBy(x => x.originalPath ?? string.Empty).OrderBy(x => x.Key).ToList();
            Progress.Reset();
            for (var f = 0; f < files.Count; f++)
            {
                var group = files[f];
                var fileNode = !string.IsNullOrEmpty(group.Key) ? scene.AddNode(Path.GetFileName(group.Key)) : -1;
                foreach (var assetsFile in group)
                {
                    var assetsFileNode = scene.AddNode(assetsFile.fileName);
                    foreach (var pathID in assetsFile.GameObjectPathIDs)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!assetsFile.TryGetSceneObject(pathID, out var m_GameObject, components))
                            continue;

                        var current = NodeOf(assetsFile, m_GameObject);
                        foreach (var component in components)
                        {
                            Link(assetsFile, component, current);
                            if (resolver.TryGet(assetsFile, component, out var componentFile, out var m_Component)
                                && m_Component.Type is ClassIDType.MeshFilter or ClassIDType.SkinnedMeshRenderer)
                            {
                                Link(componentFile, m_Component.Target, current);
                            }
                        }

                        var parent = assetsFileNode;
                        if (resolver.TryGetComponent(assetsFile, components, x => x.IsTransform, out var transformFile, out var m_Transform)
                            && resolver.TryGet(transformFile, m_Transform.Target, out var fatherFile, out var m_Father) && m_Father.IsTransform
                            && resolver.TryGet(fatherFile, m_Father.GameObject, out var parentFile, out var parentGameObject) && parentGameObject.Type == ClassIDType.GameObject)
                        {
                            parent = NodeOf(parentFile, parentGameObject);
                            // the links of damaged files can form a loop
                            if (scene.IsInside(parent, current))
                                parent = assetsFileNode;
                        }
                        scene.AddChild(parent, current);
                    }
                    resolver.Forget();

                    if (scene.GetChildCount(assetsFileNode) > 0)
                    {
                        if (fileNode == -1)
                            scene.AddRoot(assetsFileNode);
                        else
                            scene.AddChild(fileNode, assetsFileNode);
                    }
                }

                if (fileNode != -1 && scene.GetChildCount(fileNode) > 0)
                    scene.AddRoot(fileNode);

                Progress.Report(f + 1, files.Count);
            }

            scene.Seal();
            return scene;
        }

        private sealed class SceneResolver
        {
            private Dictionary<(SerializedFile, long), bool> hasMesh = new();

            public void Forget() => hasMesh = new();

            public bool TryGet(SerializedFile from, FileRef reference, out SerializedFile file, out SceneObject record, List<FileRef> list = null)
            {
                record = default;
                return from.TryResolve(reference.FileID, out file) && file.TryGetSceneObject(reference.PathID, out record, list);
            }

            public bool TryGetComponent(SerializedFile gameObjectFile, List<FileRef> components, Func<SceneObject, bool> kind, out SerializedFile file, out SceneObject component)
            {
                file = null;
                component = default;
                var found = false;
                foreach (var reference in components)
                {
                    if (TryGet(gameObjectFile, reference, out var candidateFile, out var candidate) && kind(candidate))
                    {
                        file = candidateFile;
                        component = candidate;
                        found = true;
                    }
                }
                return found;
            }

            private bool TryGetComponent(SerializedFile gameObjectFile, in SceneObject gameObject, Func<SceneObject, bool> kind, out SerializedFile file, out SceneObject component)
            {
                var components = new List<FileRef>();
                gameObjectFile.TryGetSceneObject(gameObject.PathID, out _, components);
                return TryGetComponent(gameObjectFile, components, kind, out file, out component);
            }

            public bool HasModel(SerializedFile file, in SceneObject gameObject)
            {
                if (!TryGetComponent(file, gameObject, x => x.IsTransform, out var transformFile, out var transform))
                {
                    Logger.Warning($"Unable to verify if {gameObject.Name} has meshes, it has no Transform");
                    return false;
                }
                return HasMesh(transformFile, transform);
            }

            private sealed class Visit
            {
                public (SerializedFile, long) Key;
                public SerializedFile File;
                public List<FileRef> Children;
                public int Next;
                public bool Result;
            }

            // iterative, hierarchies can be thousands of transforms deep
            private bool HasMesh(SerializedFile file, in SceneObject transform)
            {
                if (hasMesh.TryGetValue((file, transform.PathID), out var known))
                    return known;
                var stack = new Stack<Visit>();
                if (Enter(file, transform) is { } root)
                    stack.Push(root);
                while (stack.Count > 0)
                {
                    var visit = stack.Peek();
                    if (visit.Next < visit.Children.Count)
                    {
                        if (TryGet(visit.File, visit.Children[visit.Next++], out var childFile, out var child) && child.IsTransform)
                        {
                            if (hasMesh.TryGetValue((childFile, child.PathID), out known))
                                visit.Result |= known;
                            else if (Enter(childFile, child) is { } next)
                                stack.Push(next);
                        }
                        continue;
                    }
                    stack.Pop();
                    hasMesh[visit.Key] = visit.Result;
                    if (stack.Count > 0)
                        stack.Peek().Result |= visit.Result;
                }
                return hasMesh[(file, transform.PathID)];
            }

            private Visit Enter(SerializedFile file, in SceneObject transform)
            {
                var key = (file, transform.PathID);
                hasMesh[key] = false;
                if (!TryGet(file, transform.GameObject, out var gameObjectFile, out var gameObject) || gameObject.Type != ClassIDType.GameObject)
                {
                    Logger.Warning($"Transform {transform.PathID} of {file.fileName} has no GameObject, its meshes are left out");
                    return null;
                }
                var result = false;
                if (TryGetComponent(gameObjectFile, gameObject, x => x.Type == ClassIDType.MeshRenderer, out var rendererFile, out var renderer))
                {
                    // the mesh is in the MeshFilter of the same GameObject
                    if (!TryGet(rendererFile, renderer.GameObject, out var ownerFile, out var owner) || owner.Type != ClassIDType.GameObject)
                    {
                        Logger.Warning($"The MeshRenderer of {gameObject.Name} belongs to no GameObject, its mesh is left out");
                        return null;
                    }
                    result |= TryGetComponent(ownerFile, owner, x => x.Type == ClassIDType.MeshFilter, out var filterFile, out var filter)
                        && filter.Target.In<Mesh>(filterFile).Exists();
                }
                if (TryGetComponent(gameObjectFile, gameObject, x => x.Type == ClassIDType.SkinnedMeshRenderer, out var skinnedFile, out var skinned))
                    result |= skinned.Target.In<Mesh>(skinnedFile).Exists();

                var children = new List<FileRef>();
                file.TryGetSceneObject(transform.PathID, out _, children);
                return new Visit { Key = key, File = file, Children = children, Result = result };
            }
        }

        // rows of a file follow each other, usually in PathID order, so no dictionary of them all
        private sealed class RowFinder
        {
            private readonly struct Run
            {
                public int Start { get; init; }
                public int Count { get; init; }
                public Dictionary<long, AssetRow> ByPathID { get; init; }
            }

            private readonly List<AssetRow> rows;
            private readonly Dictionary<SerializedFile, Run> runs = new();

            public RowFinder(List<AssetRow> rows)
            {
                this.rows = rows;
                for (int start = 0, end; start < rows.Count; start = end)
                {
                    var file = rows[start].SourceFile;
                    var sorted = true;
                    for (end = start + 1; end < rows.Count && rows[end].SourceFile == file; end++)
                        sorted &= rows[end - 1].PathID < rows[end].PathID;
                    if (file == null)
                        continue;
                    var known = runs.TryGetValue(file, out var earlier);
                    Dictionary<long, AssetRow> byPathID = null;
                    if (known || !sorted)
                    {
                        byPathID = earlier.ByPathID ?? new Dictionary<long, AssetRow>();
                        for (int i = earlier.Start; i < earlier.Start + earlier.Count; i++)
                            byPathID.TryAdd(rows[i].PathID, rows[i]);
                        for (int i = start; i < end; i++)
                            byPathID.TryAdd(rows[i].PathID, rows[i]);
                    }
                    runs[file] = new Run { Start = start, Count = end - start, ByPathID = byPathID };
                }
            }

            public bool TryGet(SerializedFile file, long pathID, out AssetRow row)
            {
                row = null;
                if (!runs.TryGetValue(file, out var run))
                    return false;
                if (run.ByPathID != null)
                    return run.ByPathID.TryGetValue(pathID, out row);
                int lo = run.Start, hi = run.Start + run.Count - 1;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    row = rows[mid];
                    if (row.PathID == pathID)
                        return true;
                    if (row.PathID < pathID)
                        lo = mid + 1;
                    else
                        hi = mid - 1;
                }
                row = null;
                return false;
            }
        }

        private static IReadOnlyList<ClassStructureGroup> BuildClassStructures(AssetsManager manager, CancellationToken token)
        {
            var typeMap = new Dictionary<string, SortedDictionary<int, ClassStructure>>();
            foreach (var assetsFile in manager.assetsFileList)
            {
                token.ThrowIfCancellationRequested();
                if (!typeMap.TryGetValue(assetsFile.unityVersion, out var items))
                {
                    items = new SortedDictionary<int, ClassStructure>();
                    typeMap.Add(assetsFile.unityVersion, items);
                }
                if (assetsFile.ClassTrees == null)
                    continue;
                foreach (var (key, tree) in assetsFile.ClassTrees)
                {
                    items[key] = new ClassStructure(key, tree);
                }
            }
            return typeMap.Select(x => new ClassStructureGroup(x.Key, x.Value.Values.ToList())).ToList();
        }

        public static List<AssetRow> CollectLooseFiles(GameHooks hooks, IEnumerable<string> sourcePaths, IEnumerable<AssetRow> existing)
        {
            var known = new HashSet<string>(existing.Where(x => x.IsVirtual).Select(x => x.ExternalPath), StringComparer.OrdinalIgnoreCase);
            var result = new List<AssetRow>();
            foreach (var sourcePath in sourcePaths.Where(path => !string.IsNullOrEmpty(path)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Directory.Exists(sourcePath))
                {
                    var root = Path.GetFullPath(sourcePath);
                    foreach (var file in FileSearch.All(sourcePath))
                    {
                        var kind = hooks.GetLooseAssetKind(file);
                        if (kind == LooseAssetKind.None)
                            continue;
                        var directory = Path.GetDirectoryName(Path.GetFullPath(file)) ?? root;
                        var container = Path.GetRelativePath(root, directory);
                        Add(file, kind, container == "." ? string.Empty : container);
                    }
                }
                else if (File.Exists(sourcePath) && hooks.GetLooseAssetKind(sourcePath) is var kind and not LooseAssetKind.None)
                {
                    Add(sourcePath, kind, string.Empty);
                }
            }
            return result;

            void Add(string file, LooseAssetKind kind, string container)
            {
                if (!known.Add(file))
                    return;
                var type = kind == LooseAssetKind.Text ? ClassIDType.TextAsset : ClassIDType.Texture2D;
                result.Add(new AssetRow(Path.GetFileName(file), type, file, new FileInfo(file).Length, container) { InfoText = $"Path: {file}" });
            }
        }
    }
}
