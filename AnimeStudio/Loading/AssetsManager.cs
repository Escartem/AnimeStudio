using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;

namespace AnimeStudio
{
    public partial class AssetsManager
    {
        public Game Game;
        public bool Silent = false;
        public bool SkipProcess = false;
        public bool ResolveDependencies = false;
        public string SpecifyUnityVersion;
        // one of GameLayout.VersionsOf, for files that don't tell which layouts they use
        public string SpecifyGameVersion;
        // map builds release each bundle before the next one
        public Action AfterBundleLoaded;
        // set by the processed-file list while it follows an input file
        public FileReport Report { get; set; }

        // Clear can dispose it at the same time
        public void Abort()
        {
            try
            {
                tokenSource.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public int ResourceFileCount => resourceFileReaders.Count + resourceSources.Count;
        public CancellationTokenSource tokenSource = new CancellationTokenSource();
        public List<SerializedFile> assetsFileList = new List<SerializedFile>();

        internal Dictionary<string, int> assetsFileIndexCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        internal ConcurrentDictionary<TypeTreeKey, TypeTree> TypeTrees = new ConcurrentDictionary<TypeTreeKey, TypeTree>();
        internal ConcurrentDictionary<SerializedType, SerializedType> SerializedTypes = new ConcurrentDictionary<SerializedType, SerializedType>(SerializedTypeComparer.Instance);
        private ConcurrentDictionary<string, string> strings = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private readonly ConcurrentDictionary<FileIdentifier, FileIdentifier> externals = new ConcurrentDictionary<FileIdentifier, FileIdentifier>();

        public string Intern(string value) => value == null ? null : strings.GetOrAdd(value, value);
        internal FileIdentifier Share(FileIdentifier external) => externals.GetOrAdd(external, external);
        internal Dictionary<string, BinaryReader> resourceFileReaders = new Dictionary<string, BinaryReader>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ArchiveRange> resourceSources = new Dictionary<string, ArchiveRange>(StringComparer.OrdinalIgnoreCase);
        internal readonly OpenFileList OpenFiles = new OpenFileList();

        [ThreadStatic]
        private static string loadingSource;
        private readonly Dictionary<string, string> resourceOrigins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal DiskCache DiskCache;
        internal readonly SpilledFileList SpilledFiles = new SpilledFileList();
        public long DiskCacheBytes => DiskCache?.Length ?? 0;
        // once the list is built, parked files drop their object table and read it again when needed
        internal bool ReleaseObjectTables;

        public static int LoadThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

        private sealed class LoadBatch
        {
            public int Index;
            public readonly List<SerializedFile> Files = new List<SerializedFile>();
            public readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        [ThreadStatic]
        private static LoadBatch currentBatch;
        private ConcurrentDictionary<string, int> loadedNames;
        private readonly List<ArchiveFile> archives = new List<ArchiveFile>();

        internal List<string> importFiles = new List<string>();
        internal HashSet<string> importFilesHash = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> noexistFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> assetsFileListHash = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public AssetFilterData FilterData = new AssetFilterData { Items = new List<AssetFilterDataItem>() };

        private Dictionary<string, List<AssetFilterDataItem>> filterBySource;
        private List<AssetFilterDataItem> filterBySourceList;
        private int filterBySourceCount;

        public void LoadFiles(params string[] files) => Load(files, ResolveDependencies);

        // dependencies are expected to be in the folder
        public void LoadFolder(string path) => Load(FileSearch.All(path).ToArray(), false);

        private void Load(string[] files, bool addDependencies)
        {
            if (Silent)
            {
                Logger.Silent = true;
                Progress.Silent = true;
            }
            // lots of short-lived allocations, blocking collections keep the peak down
            var latencyMode = GCSettings.LatencyMode;
            GCSettings.LatencyMode = GCLatencyMode.Batch;
            try
            {
                files = SplitFile.Join(Game?.Hooks.OrderFiles(files) ?? files);
                LoadCore(addDependencies ? CabMap.AddDependencies(files) : files);
            }
            finally
            {
                GCSettings.LatencyMode = latencyMode;
                if (Silent)
                {
                    Logger.Silent = false;
                    Progress.Silent = false;
                }
            }
        }

        private void LoadCore(string[] files)
        {
            // decided once per load, never under loaded files
            if (assetsFileList.Count == 0)
            {
                ObjectFactory.KeepScene = MemoryPolicy.KeepScene(Game);
                var useDisk = MemoryPolicy.Strategy == MemoryStrategy.Disk && !SkipProcess;
                ObjectFactory.KeepCatalogObjects = !useDisk;
                DiskCache?.Dispose();
                DiskCache = useDisk ? new DiskCache() : null;
            }
            foreach (var file in files)
            {
                Logger.Verbose($"caching {file} path and name to filter out duplicates");
                importFiles.Add(file);
                importFilesHash.Add(Path.GetFileName(file));
            }

            if (CanLoadInParallel())
            {
                LoadInParallel();
            }
            else
            {
                // use a for loop because list size can change
                for (var i = 0; i < importFiles.Count; i++)
                {
                    Progress.ReportOverall(i, importFiles.Count);
                    Progress.Reset();
                    LoadFile(importFiles[i]);
                    if (tokenSource.IsCancellationRequested)
                    {
                        Logger.Info("Loading files has been aborted !!");
                        break;
                    }
                }
            }
            Progress.ClearOverall();

            importFiles.Clear();
            importFilesHash.Clear();
            noexistFiles.Clear();
            assetsFileListHash.Clear();
            CabMap.ClearOffsets();

            if (!SkipProcess && !tokenSource.IsCancellationRequested)
            {
                foreach (var assetsFile in assetsFileList)
                {
                    assetsFile.ReadPendingObjects();
                }
                ProcessAssets();
            }
        }

        // not when order matters (filters, map builds) or the crypto keeps global state
        private bool CanLoadInParallel() =>
            LoadThreads > 1 && importFiles.Count > 1 && !SkipProcess && FilterData.Items.Count == 0
            && Game != null
            && Game.Hooks.LoadsFilesInParallel;

        private void LoadInParallel()
        {
            var files = importFiles.ToArray();
            var batches = new LoadBatch[files.Length];
            var done = 0;
            loadedNames = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Progress.ReportOverall(0, files.Length);
            try
            {
                var options = new ParallelOptions { MaxDegreeOfParallelism = LoadThreads, CancellationToken = tokenSource.Token };
                // one at a time from the start, ranges would read repeated CABs before the one that is kept
                var indices = Partitioner.Create(Enumerable.Range(0, files.Length), EnumerablePartitionerOptions.NoBuffering);
                Parallel.ForEach(indices, options, i =>
                {
                    var batch = currentBatch = new LoadBatch { Index = i };
                    Progress.Muted = true;
                    try
                    {
                        LoadFile(files[i]);
                    }
                    catch (Exception e)
                    {
                        LoadError($"Error while reading {files[i]}", e);
                    }
                    finally
                    {
                        currentBatch = null;
                        Progress.Muted = false;
                    }
                    batches[i] = batch;
                    Progress.ReportOverall(Interlocked.Increment(ref done), files.Length);
                });
            }
            catch (OperationCanceledException)
            {
                Logger.Info("Loading files has been aborted !!");
            }
            loadedNames = null;

            // in file order, so a repeated CAB keeps the same winner as a sequential load
            MergeBatches(batches);

            if (importFiles.Count > files.Length && !tokenSource.IsCancellationRequested)
            {
                importFiles.Sort(files.Length, importFiles.Count - files.Length, StringComparer.OrdinalIgnoreCase);
                for (var i = files.Length; i < importFiles.Count; i++)
                {
                    Progress.ReportOverall(i, importFiles.Count);
                    Progress.Reset();
                    LoadFile(importFiles[i]);
                    if (tokenSource.IsCancellationRequested)
                        break;
                }
            }
        }

        private void MergeBatches(LoadBatch[] batches)
        {
            foreach (var batch in batches)
            {
                if (batch == null)
                    continue;
                foreach (var assetsFile in batch.Files)
                {
                    if (assetsFileListHash.Contains(assetsFile.fileName))
                    {
                        Logger.Info($"Skipping {assetsFile.originalPath ?? assetsFile.fullName} ({assetsFile.fileName})");
                        assetsFile.ClearObjects();
                        assetsFile.Close();
                        continue;
                    }
                    AddAssetsFile(assetsFile);
                }
            }
        }

        private bool IsAssetsFileLoaded(string name)
        {
            if (currentBatch == null)
                return assetsFileListHash.Contains(name);
            return currentBatch.Names.Contains(name) || (loadedNames.TryGetValue(name, out var index) && index < currentBatch.Index);
        }

        private void AddAssetsFile(SerializedFile assetsFile)
        {
            if (currentBatch != null)
            {
                currentBatch.Files.Add(assetsFile);
                currentBatch.Names.Add(assetsFile.fileName);
                loadedNames.AddOrUpdate(assetsFile.fileName, currentBatch.Index, (_, index) => Math.Min(index, currentBatch.Index));
                return;
            }
            assetsFileList.Add(assetsFile);
            assetsFileIndexCache.Add(assetsFile.fileName, assetsFileList.Count - 1);
            assetsFileListHash.Add(assetsFile.fileName);
        }

        internal bool AddResourceReader(string name, BinaryReader reader)
        {
            lock (resourceFileReaders)
            {
                if (loadingSource != null)
                    resourceOrigins.TryAdd(name, loadingSource);
                return resourceFileReaders.TryAdd(name, reader);
            }
        }

        private void AddResourceSource(string name, ArchiveRange range)
        {
            lock (resourceFileReaders)
            {
                if (loadingSource != null)
                    resourceOrigins.TryAdd(name, loadingSource);
                if (!resourceFileReaders.ContainsKey(name))
                    resourceSources.TryAdd(name, range);
            }
        }

        private static bool IsResourceName(string name) =>
            name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase);

        internal bool TryGetResourceReader(string name, out BinaryReader reader)
        {
            if (TryGetRegisteredResource(name, out reader))
                return true;
            string source;
            lock (resourceFileReaders)
            {
                if (spriteAtlases == null || !resourceOrigins.TryGetValue(name, out source))
                    return false;
            }
            LocateSource(source);
            return TryGetRegisteredResource(name, out reader);
        }

        private bool TryGetRegisteredResource(string name, out BinaryReader reader)
        {
            lock (resourceFileReaders)
            {
                if (resourceFileReaders.TryGetValue(name, out reader))
                    return true;
                if (!resourceSources.Remove(name, out var range))
                    return false;
                reader = new BinaryReader(range.Open());
                resourceFileReaders.Add(name, reader);
                return true;
            }
        }

        public void CheckStrippedVersion(SerializedFile assetsFile)
        {
            if (Game?.Hooks.StrippedUnityVersion is { } strippedVersion && assetsFile.IsVersionStripped)
            {
                SpecifyUnityVersion = strippedVersion;
            }

            if (Game != null && Game.Hooks.PinsUnityVersion && !assetsFile.IsVersionStripped && string.IsNullOrEmpty(SpecifyUnityVersion) && !string.IsNullOrEmpty(assetsFile.unityVersion) && assetsFile.unityVersion != "0.0.0")
            {
                SpecifyUnityVersion = assetsFile.unityVersion;
            }

            if (assetsFile.IsVersionStripped && string.IsNullOrEmpty(SpecifyUnityVersion))
            {
                throw new Exception("The Unity version has been stripped, please set the version in the options");
            }
            if (!string.IsNullOrEmpty(SpecifyUnityVersion))
            {
                assetsFile.SetVersion(SpecifyUnityVersion);
            }
        }

        // keeps assetsFileListHash so the next bundles skip CABs already read
        public void ClearLoadedAssets()
        {
            Logger.Verbose("Cleaning loaded assets...");

            foreach (var assetsFile in assetsFileList)
            {
                assetsFile.ClearObjects();
                assetsFile.Close();
            }
            OpenFiles.Clear();
            assetsFileList.Clear();

            foreach (var resourceFileReader in resourceFileReaders)
            {
                resourceFileReader.Value.Close();
            }
            resourceFileReaders.Clear();
            resourceSources.Clear();
            resourceOrigins.Clear();
            spriteAtlases = null;
            lock (locatedSources)
            {
                foreach (var files in locatedSources.Values)
                {
                    foreach (var located in files.Values)
                        located.Reader?.Dispose();
                }
                locatedSources.Clear();
            }

            foreach (var archive in archives)
            {
                archive.Dispose();
            }
            archives.Clear();

            assetsFileIndexCache.Clear();
        }

        public void Clear()
        {
            BlockCache.Clear();
            Release();
        }

        internal void Release()
        {
            Logger.Verbose("Cleaning up...");

            ReleaseObjectTables = false;
            SpilledFiles.Clear();
            ClearLoadedAssets();
            DiskCache?.Dispose();
            DiskCache = null;
            assetsFileListHash.Clear();
            TypeTrees.Clear();
            SerializedTypes.Clear();
            externals.Clear();
            strings = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

            tokenSource.Dispose();
            tokenSource = new CancellationTokenSource();

            // the LOH isn't compacted unless asked
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        }

        public void ReleaseParkedObjectTables()
        {
            if (MemoryPolicy.Strategy == MemoryStrategy.Ram)
                return;
            ReleaseObjectTables = true;
            foreach (var assetsFile in assetsFileList)
                assetsFile.ReleaseObjectTable();
        }

        public static void ReleaseMemory()
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }

        // runs while the blocks of the file are still cached
        private void ReadObjects(SerializedFile assetsFile)
        {
            if (!SkipProcess)
            {
                assetsFile.ReadObjects(type => type.CanExport(), () => { }, tokenSource.Token);
                assetsFile.SpillToDisk();
            }
        }

        private void ProcessAssets()
        {
            Logger.Info("Process Assets...");

            var processor = Game.Hooks.CreateAssetProcessor(this);
            if (processor != null && !processor.Begin())
            {
                return;
            }
            
            Progress.Reset();
            for (var f = 0; f < assetsFileList.Count; f++)
            {
                var assetsFile = assetsFileList[f];
                Progress.Report(f + 1, assetsFileList.Count);
                foreach (var obj in assetsFile.KeptObjects)
                {
                    if (tokenSource.IsCancellationRequested)
                    {
                        Logger.Info("Processing assets has been cancelled !!");
                        return;
                    }
                    if (obj is GameObject m_GameObject)
                    {
                        m_GameObject.LinkComponents();
                        processor?.OnGameObject(m_GameObject);
                    }
                    else if (obj is SpriteAtlas m_SpriteAtlas)
                    {
                        if (m_SpriteAtlas.m_RenderDataMap.Count > 0)
                        {
                            Logger.Verbose($"SpriteAtlas with {m_SpriteAtlas.m_PathID} in file {m_SpriteAtlas.assetsFile.fileName} has {m_SpriteAtlas.m_PackedSprites.Count} packed sprites, Attempting to fetch them...");
                            foreach (var m_PackedSprite in m_SpriteAtlas.m_PackedSprites)
                            {
                                if (m_PackedSprite.TryGet(out var m_Sprite))
                                {
                                    if (m_Sprite.m_SpriteAtlas.IsNull)
                                    {
                                        Logger.Verbose($"Fetched Sprite with {m_Sprite.m_PathID} in file {m_Sprite.assetsFile.fileName}, assigning to parent SpriteAtlas...");
                                        m_Sprite.m_SpriteAtlas.Set(m_SpriteAtlas);
                                    }
                                    else
                                    {
                                        // the old one can be in a file that isn't loaded
                                        if (!m_Sprite.m_SpriteAtlas.TryGet(out var m_SpriteAtlaOld) || m_SpriteAtlaOld.m_IsVariant)
                                        {
                                            Logger.Verbose($"Fetched Sprite with {m_Sprite.m_PathID} in file {m_Sprite.assetsFile.fileName} has a variant of the origianl SpriteAtlas, disposing of the variant and assinging to the parent SpriteAtlas...");
                                            m_Sprite.m_SpriteAtlas.Set(m_SpriteAtlas);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            processor?.End();
        }
    }
}
