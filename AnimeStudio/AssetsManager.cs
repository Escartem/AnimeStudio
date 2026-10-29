using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime;
using System.Text;
using System.Threading;
using static AnimeStudio.ImportHelper;

namespace AnimeStudio
{
    public class AssetsManager
    {
        public Game Game;
        public bool Silent = false;
        public bool SkipProcess = false;
        public bool ResolveDependencies = false;
        public string SpecifyUnityVersion;
        // Called after each bundle of a file, map builds release it before the next one.
        public Action AfterBundleLoaded;

        public int ResourceFileCount => resourceFileReaders.Count + resourceSources.Count;
        public CancellationTokenSource tokenSource = new CancellationTokenSource();
        public List<SerializedFile> assetsFileList = new List<SerializedFile>();

        internal Dictionary<string, int> assetsFileIndexCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // See SerializedFile.TypeTreeBlobRead.
        internal ConcurrentDictionary<TypeTreeKey, TypeTree> TypeTrees = new ConcurrentDictionary<TypeTreeKey, TypeTree>();
        // One instance of each type and string that files repeat.
        internal ConcurrentDictionary<SerializedType, SerializedType> SerializedTypes = new ConcurrentDictionary<SerializedType, SerializedType>(SerializedTypeComparer.Instance);
        private ConcurrentDictionary<string, string> strings = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        internal string Intern(string value) => value == null ? null : strings.GetOrAdd(value, value);
        internal Dictionary<string, BinaryReader> resourceFileReaders = new Dictionary<string, BinaryReader>(StringComparer.OrdinalIgnoreCase);
        // Not opened yet, see TryGetResourceReader.
        private readonly Dictionary<string, ArchiveRange> resourceSources = new Dictionary<string, ArchiveRange>(StringComparer.OrdinalIgnoreCase);
        // The others are parked.
        internal readonly OpenFileList OpenFiles = new OpenFileList();

        // The path LoadFile was given.
        [ThreadStatic]
        private static string loadingSource;
        // Source of each resource file, for saved states.
        private readonly Dictionary<string, string> resourceOrigins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Sprite atlas links of a restored state.
        private Dictionary<(SerializedFile File, long PathID), (SerializedFile File, long PathID)> spriteAtlases;
        // Files found so far in each source of a restored state.
        private readonly Dictionary<string, Dictionary<string, Located>> locatedSources = new Dictionary<string, Dictionary<string, Located>>(StringComparer.OrdinalIgnoreCase);
        // Set by LocateSource, files are recorded instead of loaded.
        [ThreadStatic]
        private static Dictionary<string, Located> locating;

        internal readonly record struct Located(ArchiveRange? Range, FileReader Reader);
        // MemoryStrategy.Disk only.
        internal DiskCache DiskCache;
        internal readonly SpilledFileList SpilledFiles = new SpilledFileList();
        public long DiskCacheBytes => DiskCache?.Length ?? 0;
        // MemoryStrategy.Disk, once the asset list is built: parked files drop their object table.
        internal bool ReleaseObjectTables;

        // 1 reads files one by one, see CanLoadInParallel.
        public static int LoadThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

        // Files made by one parallel worker, merged in file order at the end.
        private sealed class LoadBatch
        {
            public readonly List<SerializedFile> Files = new List<SerializedFile>();
            public readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        [ThreadStatic]
        private static LoadBatch currentBatch;
        // Containers still being read, their blocks are decoded on demand.
        private readonly List<ArchiveFile> archives = new List<ArchiveFile>();

        internal List<string> importFiles = new List<string>();
        internal HashSet<string> importFilesHash = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> noexistFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> assetsFileListHash = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public class AssetFilterDataItem
        {
            public String Source { get; set; }
            public ClassIDType Type { get; set; }
            public String Name { get; set; }
            public long PathID { get; set; }
            public long Offset { get; set; } = -1;
        }

        public class AssetFilterData
        {
            public List<AssetFilterDataItem> Items { get; set; }
        }

        public class AssetFilterDataItemEqualityComparer : IEqualityComparer<AssetFilterDataItem>
        {
            public bool Equals(AssetFilterDataItem? d1, AssetFilterDataItem? d2)
            {
                if (ReferenceEquals(d1, d2))
                    return true;

                if (d2 is null || d1 is null)
                    return false;

                return d1.Type == d2.Type && d1.PathID == d2.PathID && d1.Name.Equals(d2.Name, StringComparison.OrdinalIgnoreCase);
            }

            public int GetHashCode(AssetFilterDataItem d) => HashCode.Combine(d.Name, d.PathID, d.Type);
        }

        public AssetFilterData FilterData = new AssetFilterData { Items = new List<AssetFilterDataItem>() };

        public Dictionary<string, List<long>> OffsetData = new();

        // FilterData.Items by source path and by file name.
        private Dictionary<string, List<AssetFilterDataItem>> filterBySource;
        private List<AssetFilterDataItem> filterBySourceList;
        private int filterBySourceCount;

        public void LoadFiles(params string[] files)
        {
            LoadFiles(files, mergeSplitAssets: true);
        }

        // mergeSplitAssets scans the whole folder, map builds do it once for all the files.
        public void LoadFiles(string[] files, bool mergeSplitAssets)
        {
            if (Silent)
            {
                Logger.Silent = true;
                Progress.Silent = true;
            }
          
            if (Game?.Type == GameType.AFKJourney)
            {
                files = OrderFilesForLoading(files);
            }

            string[] toReadFile;
            if (mergeSplitAssets)
            {
                var path = Path.GetDirectoryName(Path.GetFullPath(files[0]));
                MergeSplitAssets(path);
                toReadFile = ProcessingSplitFiles(files.ToList());
            }
            else
            {
                toReadFile = files;
            }

            if (ResolveDependencies)
                toReadFile = AssetsHelper.ProcessDependencies(toReadFile);
            Load(toReadFile);

            if (Silent)
            {
                Logger.Silent = false;
                Progress.Silent = false;
            }
        }

        public void LoadFolder(string path)
        {
            if (Silent)
            {
                Logger.Silent = true;
                Progress.Silent = true;
            }

            MergeSplitAssets(path, true);
            var files = Directory.GetFiles(path, "*.*", SearchOption.AllDirectories).ToList();
            if (Game?.Type == GameType.AFKJourney)
            {
                files = OrderFilesForLoading(files).ToList();
            }
            var toReadFile = ProcessingSplitFiles(files);
            Load(toReadFile);

            if (Silent)
            {
                Logger.Silent = false;
                Progress.Silent = false;
            }
        }

        private void Load(string[] files)
        {
            // Lots of short-lived allocations, blocking collections keep the peak down.
            var latencyMode = GCSettings.LatencyMode;
            GCSettings.LatencyMode = GCLatencyMode.Batch;
            try
            {
                LoadCore(files);
            }
            finally
            {
                GCSettings.LatencyMode = latencyMode;
            }
        }

        private void LoadCore(string[] files)
        {
            // Decided once per load, never under loaded files.
            if (assetsFileList.Count == 0)
            {
                ObjectFactory.KeepScene = MemoryPolicy.KeepScene(Game);
                var useDisk = MemoryPolicy.Strategy == MemoryStrategy.Disk && !SkipProcess;
                ObjectFactory.KeepCatalogObjects = !useDisk;
                DiskCache?.Dispose();
                DiskCache = useDisk ? new DiskCache(MemoryPolicy.CacheDirectory) : null;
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
                // Files go on the overall bar, each file reports on the step bar.
                //use a for loop because list size can change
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
            AssetsHelper.ClearOffsets();

            if (!SkipProcess && !tokenSource.IsCancellationRequested)
            {
                foreach (var assetsFile in assetsFileList)
                {
                    assetsFile.ReadPendingObjects();
                }
                ProcessAssets();
            }
        }

        // Not when the order matters (filters, map builds) or the game's crypto keeps global state.
        private bool CanLoadInParallel() =>
            LoadThreads > 1 && importFiles.Count > 1 && !SkipProcess && FilterData.Items.Count == 0
            && Game != null
            && (Game.Type == GameType.Normal || Game.Type.IsGI() || Game.Type.IsSR() || Game.Type.IsZZZ());

        private void LoadInParallel()
        {
            var files = importFiles.ToArray();
            var batches = new LoadBatch[files.Length];
            var done = 0;
            Progress.ReportOverall(0, files.Length);
            try
            {
                var options = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = LoadThreads, CancellationToken = tokenSource.Token };
                System.Threading.Tasks.Parallel.For(0, files.Length, options, i =>
                {
                    var batch = currentBatch = new LoadBatch();
                    // The step bar can't follow several files at once.
                    Progress.Muted = true;
                    try
                    {
                        LoadFile(files[i]);
                    }
                    catch (Exception e)
                    {
                        Logger.Error($"Error while reading {files[i]}", e);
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

            // In file order, so a repeated CAB name keeps the same winner as a sequential load.
            MergeBatches(batches);

            // Dependencies found by the parallel pass, sorted to load in a stable order.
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

        // Workers add to their own batch.
        private bool IsAssetsFileLoaded(string name) => currentBatch?.Names.Contains(name) ?? assetsFileListHash.Contains(name);

        private void AddAssetsFile(SerializedFile assetsFile)
        {
            if (currentBatch != null)
            {
                currentBatch.Files.Add(assetsFile);
                currentBatch.Names.Add(assetsFile.fileName);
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

        private static string[] OrderFilesForLoading(IEnumerable<string> files)
        {
            return files
                .OrderBy(file => GetLoadPriority(Path.GetFileName(file)))
                .ThenBy(file => new FileInfo(file).Length)
                .ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static int GetLoadPriority(string fileName)
        {
            return fileName.ToLowerInvariant() switch
            {
                "globalgamemanagers" => 0,
                "data.unity3d" => 1,
                _ => 2,
            };
        }

        private void LoadFile(string fullName)
        {
            var previousSource = loadingSource;
            loadingSource = fullName;
            try
            {
                if (Game?.Type == GameType.AFKJourney && AFKJourneyUtils.IsLpakPath(fullName))
                {
                    if (LoadAfkJourneyLpakFile(fullName))
                    {
                        return;
                    }
                }

                var reader = new FileReader(fullName);
                reader = reader.PreProcessing(Game);
                LoadFile(reader);
            }
            finally
            {
                loadingSource = previousSource;
            }
        }

        private bool LoadAfkJourneyLpakFile(string fullName)
        {
            var chunks = AFKJourneyUtils.ScanLpakUnityFsChunks(fullName);
            if (chunks.Count == 0)
            {
                Logger.Warning($"AFK Journey lpak {fullName} did not contain valid UnityFS chunks. Falling back to normal loading.");
                return false;
            }

            Logger.Info($"Loading AFK Journey lpak {fullName} ({chunks.Count} UnityFS chunks)");
            try
            {
                using var stream = File.Open(fullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Progress.Reset();
                for (var i = 0; i < chunks.Count; i++)
                {
                    var chunk = chunks[i];
                    var chunkPath = AFKJourneyUtils.GetLpakChunkVirtualPath(fullName, chunk);
                    Logger.Verbose($"Loading AFK Journey lpak chunk {i + 1}/{chunks.Count} at 0x{chunk.Offset:X8}, size 0x{chunk.Size:X8}");
                    var chunkStream = new BoundedStream(stream, chunk.Offset, chunk.Size, leaveOpen: true);
                    var reader = new FileReader(chunkPath, chunkStream);
                    LoadGameBlockFile(reader, fullName, chunk.Offset, false);
                    Progress.Report(i + 1, chunks.Count);
                }
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading AFK Journey lpak {fullName}", e);
            }

            return true;
        }

        private List<AssetFilterDataItem> FilterItemsFor(string fileName)
        {
            var items = FilterData.Items;
            if (filterBySource == null || !ReferenceEquals(filterBySourceList, items) || filterBySourceCount != items.Count)
            {
                filterBySource = new Dictionary<string, List<AssetFilterDataItem>>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in items)
                {
                    if (string.IsNullOrEmpty(item.Source))
                        continue;
                    Add(item.Source, item);
                    var name = Path.GetFileName(item.Source);
                    if (!name.Equals(item.Source, StringComparison.OrdinalIgnoreCase))
                        Add(name, item);
                }
                filterBySourceList = items;
                filterBySourceCount = items.Count;
            }
            return filterBySource.TryGetValue(fileName, out var found) ? found : new List<AssetFilterDataItem>();

            void Add(string key, AssetFilterDataItem item)
            {
                if (!filterBySource.TryGetValue(key, out var list))
                    filterBySource[key] = list = new List<AssetFilterDataItem>();
                list.Add(item);
            }
        }

        private void LoadFile(FileReader reader)
        {
            OffsetData.Clear();
            if (FilterData.Items.Count > 0)
            {
                var key = reader.FileName;
                var set = new HashSet<long>();
                foreach (var item in FilterItemsFor(key))
                {
                    if (item.Offset >= 0)
                        set.Add(item.Offset);
                    else
                        if (AssetsHelper.TryGet(item.Source, out var offsets) && offsets.Length > 0)
                        foreach (var off in offsets)
                            set.Add(off);
                }

                OffsetData[key] = set.ToList();
            }

            switch (reader.FileType)
            {
                case FileType.AssetsFile:
                    LoadAssetsFile(reader);
                    break;
                case FileType.BundleFile:
                    LoadGameBlockFile(reader);
                    break;
                case FileType.WebFile:
                    LoadWebFile(reader);
                    break;
                case FileType.GZipFile:
                    LoadFile(DecompressGZip(reader));
                    break;
                case FileType.BrotliFile:
                    LoadFile(DecompressBrotli(reader));
                    break;
                case FileType.ZipFile:
                    LoadZipFile(reader);
                    break;
                case FileType.BlockFile:
                case FileType.BlkFile:
                    LoadBlockFile(reader);
                    break;
                case FileType.MhyFile:
                    LoadGameBlockFile(reader);
                    break;
            }
        }

        private void LoadAssetsFile(FileReader reader)
        {
            if (locating != null)
            {
                Record(reader);
                return;
            }
            if (!IsAssetsFileLoaded(reader.FileName))
            {
                Logger.Info($"Loading {reader.FullPath}");
                try
                {
                    var assetsFile = new SerializedFile(reader, this);
                    assetsFile.SourcePath = loadingSource;
                    CheckStrippedVersion(assetsFile);
                    AddAssetsFile(assetsFile);
                    ReadObjects(assetsFile);

                    // Looking for externals scans the folder recursively.
                    if (ResolveDependencies)
                    {
                        // Shared with the parallel workers.
                        lock (importFiles)
                        foreach (var sharedFile in assetsFile.m_Externals)
                        {
                            Logger.Verbose($"{assetsFile.fileName} needs external file {sharedFile.fileName}, attempting to look it up...");
                            var sharedFileName = sharedFile.fileName;

                            if (!importFilesHash.Contains(sharedFileName))
                            {
                                var sharedFilePath = Path.Combine(Path.GetDirectoryName(reader.FullPath), sharedFileName);
                                if (!noexistFiles.Contains(sharedFilePath))
                                {
                                    if (!File.Exists(sharedFilePath))
                                    {
                                        var findFiles = Directory.GetFiles(Path.GetDirectoryName(reader.FullPath), sharedFileName, SearchOption.AllDirectories);
                                        if (findFiles.Length > 0)
                                        {
                                            Logger.Verbose($"Found {findFiles.Length} matching files, picking first file {findFiles[0]} !!");
                                            sharedFilePath = findFiles[0];
                                        }
                                    }
                                    if (File.Exists(sharedFilePath))
                                    {
                                        importFiles.Add(sharedFilePath);
                                        importFilesHash.Add(sharedFileName);
                                    }
                                    else
                                    {
                                        Logger.Verbose("Nothing was found, caching into non existant files to avoid repeated searching !!");
                                        noexistFiles.Add(sharedFilePath);
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Logger.Error($"Error while reading assets file {reader.FullPath}", e);
                    reader.Dispose();
                }
            }
            else
            {
                Logger.Info($"Skipping {reader.FullPath}");
                reader.Dispose();
            }
        }

        private void LoadAssetsFromMemory(FileReader reader, string originalPath, string unityVersion = null, long originalOffset = 0)
        {
            if (locating != null)
            {
                Record(reader);
                return;
            }
            unityVersion = ResolveUnityVersionHint(originalPath, unityVersion);
            Logger.Verbose($"Loading asset file {reader.FileName} with version {unityVersion} from {originalPath} at offset 0x{originalOffset:X8}");
            if (!IsAssetsFileLoaded(reader.FileName))
            {
                try
                {
                    var assetsFile = new SerializedFile(reader, this);
                    assetsFile.SourcePath = loadingSource;
                    assetsFile.originalPath = originalPath;
                    assetsFile.offset = originalOffset;
                    if (!string.IsNullOrEmpty(unityVersion) && (assetsFile.header.m_Version < SerializedFileFormatVersion.Unknown_7 || assetsFile.IsVersionStripped || assetsFile.unityVersion == "0.0.0"))
                    {
                        assetsFile.SetVersion(unityVersion);
                    }
                    CheckStrippedVersion(assetsFile);
                    AddAssetsFile(assetsFile);
                    // Closed until something reads it.
                    if (reader.BaseStream is ArchiveStream archiveStream)
                    {
                        assetsFile.reopen = archiveStream.Range;
                    }
                    ReadObjects(assetsFile);
                    if (!SkipProcess)
                    {
                        assetsFile.Park();
                    }
                }
                catch (Exception e)
                {
                    Logger.Error($"Error while reading assets file {reader.FullPath} from {Path.GetFileName(originalPath)}", e);
                    if (!AddResourceReader(reader.FileName, reader))
                    {
                        reader.Dispose();
                    }
                }
            }
            else
            {
                Logger.Info($"Skipping {originalPath} ({reader.FileName})");
                // CAB with a name that is already loaded.
                reader.Dispose();
            }
        }

        private string ResolveUnityVersionHint(string originalPath, string unityVersion)
        {
            if (!string.IsNullOrEmpty(unityVersion) && unityVersion != "0.0.0")
            {
                return unityVersion;
            }

            if (!string.IsNullOrEmpty(SpecifyUnityVersion))
            {
                return SpecifyUnityVersion;
            }

            if (Game?.Type != GameType.AFKJourney || string.IsNullOrEmpty(originalPath))
            {
                return unityVersion;
            }

            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(originalPath));
                while (!string.IsNullOrEmpty(directory))
                {
                    var globalGameManagersPath = Path.Combine(directory, "globalgamemanagers");
                    if (File.Exists(globalGameManagersPath))
                    {
                        using var versionReader = new FileReader(globalGameManagersPath);
                        var versionFile = new SerializedFile(versionReader, this);
                        if (!string.IsNullOrEmpty(versionFile.unityVersion) && versionFile.unityVersion != "0.0.0")
                        {
                            Logger.Verbose($"Resolved AFK Journey Unity version {versionFile.unityVersion} from {globalGameManagersPath}");
                            return versionFile.unityVersion;
                        }
                    }

                    directory = Path.GetDirectoryName(directory);
                }
            }
            catch (Exception ex)
            {
                Logger.Verbose($"Failed to resolve AFK Journey Unity version from install root: {ex.Message}");
            }

            return unityVersion;
        }

        private void LoadWebFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FullPath);
            try
            {
                var webFile = new WebFile(reader);
                foreach (var file in webFile.fileList)
                {
                    var dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), file.fileName);
                    var subReader = new FileReader(dummyPath, file.stream);
                    switch (subReader.FileType)
                    {
                        case FileType.AssetsFile:
                            LoadAssetsFromMemory(subReader, reader.FullPath);
                            break;
                        case FileType.BundleFile:
                            LoadGameBlockFile(subReader, reader.FullPath);
                            break;
                        case FileType.WebFile:
                            LoadWebFile(subReader);
                            break;
                        case FileType.ResourceFile:
                            Logger.Verbose("Caching resource stream");
                            if (!AddResourceReader(file.fileName, subReader))
                            {
                                subReader.Dispose();
                            }
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading web file {reader.FullPath}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }

        private void LoadZipFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FileName);
            try
            {
                using (ZipArchive archive = new ZipArchive(reader.BaseStream, ZipArchiveMode.Read))
                {
                    List<string> splitFiles = new List<string>();
                    Logger.Verbose("Register all files before parsing the assets so that the external references can be found and find split files");
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (entry.Name.Contains(".split"))
                        {
                            string baseName = Path.GetFileNameWithoutExtension(entry.Name);
                            string basePath = Path.Combine(Path.GetDirectoryName(entry.FullName), baseName);
                            if (!splitFiles.Contains(basePath))
                            {
                                splitFiles.Add(basePath);
                                importFilesHash.Add(baseName);
                            }
                        }
                        else
                        {
                            importFilesHash.Add(entry.Name);
                        }
                    }

                    Logger.Verbose("Merge split files and load the result");
                    foreach (string basePath in splitFiles)
                    {
                        try
                        {
                            Stream splitStream = new MemoryStream();
                            int i = 0;
                            while (true)
                            {
                                string path = $"{basePath}.split{i++}";
                                ZipArchiveEntry entry = archive.GetEntry(path);
                                if (entry == null)
                                    break;
                                using (Stream entryStream = entry.Open())
                                {
                                    entryStream.CopyTo(splitStream);
                                }
                            }
                            splitStream.Seek(0, SeekOrigin.Begin);
                            FileReader entryReader = new FileReader(basePath, splitStream);
                            entryReader = entryReader.PreProcessing(Game);
                            LoadFile(entryReader);
                        }
                        catch (Exception e)
                        {
                            Logger.Error($"Error while reading zip split file {basePath}", e);
                        }
                    }

                    Logger.Verbose("Load all entries");
                    Logger.Verbose($"Found {archive.Entries.Count} entries"); 
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        try
                        {
                            string dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), reader.FileName, entry.FullName);
                            Logger.Verbose("Create a new stream to store the deflated stream in and keep the data for later extraction");
                            Stream streamReader = new MemoryStream();
                            using (Stream entryStream = entry.Open())
                            {
                                entryStream.CopyTo(streamReader);
                            }
                            streamReader.Position = 0;

                            FileReader entryReader = new FileReader(dummyPath, streamReader);
                            entryReader = entryReader.PreProcessing(Game);
                            LoadFile(entryReader);
                            if (entryReader.FileType == FileType.ResourceFile)
                            {
                                entryReader.Position = 0;
                                Logger.Verbose("Caching resource file");
                                if (!AddResourceReader(entry.Name, entryReader))
                                {
                                    entryReader.Dispose();
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            Logger.Error($"Error while reading zip entry {entry.FullName}", e);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading zip file {reader.FileName}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }
        private void LoadBlockFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FullPath);
            try
            {
                OffsetStream stream = reader.FileType == FileType.BlkFile
                    ? BlkUtils.Decrypt(reader, (Blk)Game)
                    : new OffsetStream(reader.BaseStream, 0);

                Progress.Reset();
                using (stream)
                {
                    var total = stream.Length;

                    OffsetData.TryGetValue(reader.FileName, out var manualOffsets);
                    bool isManualOffsets = (manualOffsets != null && manualOffsets.Count > 0) && Game.Type.IsArknightsEndfieldGroup();
                    IEnumerable<long> offsetsEnumerable = isManualOffsets
                        ? manualOffsets
                        : stream.GetOffsets(reader.FullPath);

                    int idx = 0;
                    int? manualTotal = (manualOffsets != null && manualOffsets.Count > 0) ? manualOffsets.Count : (int?)null;
                    foreach (var offset in offsetsEnumerable)
                    {
                        var name = offset.ToString("X8");
                        Logger.Verbose($"Loading Block {name}");

                        var dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), name);
                        var subReader = new FileReader(dummyPath, stream, true);
                        if (isManualOffsets)
                            subReader.Position = offset;
                        LoadGameBlockFile(subReader, reader.FullPath, offset, false);

                        if (manualTotal.HasValue)
                            Progress.Report(idx + 1, manualTotal.Value);
                        else
                            Progress.Report((int)offset, (int)total);
                        idx++;
                    }
                }
                
            }
            catch (Exception e)
            {
                Logger.Error($"Error while reading block file {reader.FileName}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }
        private void LoadGameBlockFile(FileReader reader, string originalPath = null, long originalOffset = 0, bool log = true)
        {
            if (log)
            {
                Logger.Info("Loading " + reader.FullPath);
            }
            try
            {
                var file = ArchiveFile.Open(reader, Game);
                lock (archives)
                    archives.Add(file);

                Logger.Verbose($"file total size: {file.m_Header.size:X8}");
                // Resource files first, objects are read as soon as their CAB is loaded and some need the .resS next to it.
                var assetsReaders = new List<FileReader>();
                foreach (var innerFile in file.fileList)
                {
                    // Raw data, registered without being read.
                    if (innerFile.stream is ArchiveStream resourceStream && IsResourceName(innerFile.fileName))
                    {
                        AddResourceSource(innerFile.fileName, resourceStream.Range);
                        continue;
                    }
                    var dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), innerFile.fileName);
                    var cabReader = new FileReader(dummyPath, innerFile.stream);
                    if (cabReader.FileType == FileType.AssetsFile)
                    {
                        assetsReaders.Add(cabReader);
                    }
                    else
                    {
                        Logger.Verbose("Caching resource stream");
                        // False when the name is taken, the first one stays.
                        if (!AddResourceReader(innerFile.fileName, cabReader))
                        {
                            cabReader.Dispose();
                        }
                    }
                }
                foreach (var cabReader in assetsReaders)
                {
                    LoadAssetsFromMemory(cabReader, originalPath ?? reader.FullPath, file.m_Header.unityRevision, originalOffset);
                }
                file.ReleaseDirectory();
            }
            catch (InvalidCastException)
            {
                Logger.Error($"Game type mismatch, Expected {ArchiveFile.ExpectedGameClass(reader.FileType)} but got {Game.Name} ({Game.GetType().Name}) !!");
            }
            catch (Exception e)
            {
                var str = $"Error while reading file {reader.FullPath}";
                if (originalPath != null)
                {
                    str += $" from {Path.GetFileName(originalPath)}";
                }
                Logger.Error(str, e);
            }
            finally
            {
                reader.Dispose();
                AfterBundleLoaded?.Invoke();
            }
        }

        private static bool IsResourceName(string name) =>
            name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase);

        // Opens the resource file on first use.
        internal bool TryGetResourceReader(string name, out BinaryReader reader)
        {
            if (TryGetRegisteredResource(name, out reader))
                return true;
            // Restored states register their resources once the source is located.
            string source;
            lock (resourceFileReaders)
            {
                if (spriteAtlases == null || !resourceOrigins.TryGetValue(name, out source))
                    return false;
            }
            LocateSource(source);
            return TryGetRegisteredResource(name, out reader);
        }

        #region Saved state
        public void WriteState(BinaryWriter writer)
        {
            writer.Write(assetsFileList.Count);
            foreach (var assetsFile in assetsFileList)
                assetsFile.WriteState(writer);

            lock (resourceFileReaders)
            {
                writer.Write(resourceOrigins.Count);
                foreach (var (name, source) in resourceOrigins)
                {
                    writer.Write(name);
                    writer.Write(source);
                }
            }

            var links = new Dictionary<(SerializedFile File, long PathID), (SerializedFile File, long PathID)>();
            if (spriteAtlases != null)
            {
                foreach (var (sprite, atlas) in spriteAtlases)
                    links[sprite] = atlas;
            }
            foreach (var assetsFile in assetsFileList)
            {
                foreach (var obj in assetsFile.KeptObjects)
                {
                    if (obj is Sprite m_Sprite && m_Sprite.m_SpriteAtlas is { IsNull: false } atlas && atlas.TryGetInfo(out var atlasFile, out var atlasInfo))
                        links[(assetsFile, m_Sprite.m_PathID)] = (atlasFile, atlasInfo.m_PathID);
                }
            }
            writer.Write(links.Count);
            foreach (var (sprite, atlas) in links)
            {
                writer.Write(assetsFileIndexCache[sprite.File.fileName]);
                writer.Write(sprite.PathID);
                writer.Write(assetsFileIndexCache[atlas.File.fileName]);
                writer.Write(atlas.PathID);
            }
        }

        // Needs an empty manager with Game set.
        public void ReadState(BinaryReader reader)
        {
            var count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                var assetsFile = SerializedFile.ReadState(reader, this);
                assetsFileList.Add(assetsFile);
                assetsFileIndexCache[assetsFile.fileName] = i;
            }

            count = reader.ReadInt32();
            lock (resourceFileReaders)
            {
                for (int i = 0; i < count; i++)
                    resourceOrigins[reader.ReadString()] = reader.ReadString();
            }

            count = reader.ReadInt32();
            spriteAtlases = new Dictionary<(SerializedFile, long), (SerializedFile, long)>(count);
            for (int i = 0; i < count; i++)
            {
                var sprite = (assetsFileList[reader.ReadInt32()], reader.ReadInt64());
                spriteAtlases[sprite] = (assetsFileList[reader.ReadInt32()], reader.ReadInt64());
            }
        }

        public IReadOnlyCollection<string> SourcePaths()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var assetsFile in assetsFileList)
                paths.Add(assetsFile.SourcePath ?? assetsFile.fullName);
            lock (resourceFileReaders)
                paths.UnionWith(resourceOrigins.Values);
            return paths;
        }

        internal void RestoreSpriteAtlas(Sprite m_Sprite)
        {
            if (spriteAtlases == null || !spriteAtlases.TryGetValue((m_Sprite.assetsFile, m_Sprite.m_PathID), out var atlas))
                return;
            if (atlas.File.TryGetObject(atlas.PathID, out var obj) && obj is SpriteAtlas m_SpriteAtlas)
            {
                m_Sprite.m_SpriteAtlas ??= new PPtr<SpriteAtlas>(0, 0, m_Sprite.assetsFile);
                m_Sprite.m_SpriteAtlas.Set(m_SpriteAtlas);
            }
        }

        // Reads the container headers only, no objects.
        internal Located Locate(SerializedFile assetsFile)
        {
            var files = LocateSource(assetsFile.SourcePath);
            lock (locatedSources)
            {
                if (!files.Remove(assetsFile.fileName, out var found))
                    throw new FileNotFoundException($"{assetsFile.fileName} is no longer in {assetsFile.SourcePath}, the saved state is out of date");
                return found;
            }
        }

        private Dictionary<string, Located> LocateSource(string source)
        {
            lock (locatedSources)
            {
                if (locatedSources.TryGetValue(source, out var files))
                    return files;
                if (!File.Exists(source))
                    throw new FileNotFoundException($"{source} was moved or deleted since the state was saved", source);
                Logger.Verbose($"Opening {source} again for the saved state");
                files = new Dictionary<string, Located>(StringComparer.OrdinalIgnoreCase);
                var muted = Progress.Muted;
                Progress.Muted = true;
                locating = files;
                try
                {
                    LoadFile(source);
                }
                finally
                {
                    locating = null;
                    Progress.Muted = muted;
                }
                locatedSources.Add(source, files);
                return files;
            }
        }

        // The first file of a name wins, as in a load.
        private void Record(FileReader reader)
        {
            if (locating.ContainsKey(reader.FileName))
            {
                reader.Dispose();
                return;
            }
            if (reader.BaseStream is ArchiveStream archiveStream)
            {
                locating.Add(reader.FileName, new Located(archiveStream.Range, null));
                reader.Dispose();
            }
            else
            {
                locating.Add(reader.FileName, new Located(null, reader));
            }
        }
        #endregion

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
            if (Game != null && Game.Type.IsAzurPromiliaCBT2() && assetsFile.IsVersionStripped)
            {
                SpecifyUnityVersion = "2022.3.62f3";
            }

            if (Game?.Type == GameType.AFKJourney && !assetsFile.IsVersionStripped && string.IsNullOrEmpty(SpecifyUnityVersion) && !string.IsNullOrEmpty(assetsFile.unityVersion) && assetsFile.unityVersion != "0.0.0")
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

        // Keeps assetsFileListHash, so the next bundles still skip the CABs already read.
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
            Logger.Verbose("Cleaning up...");

            // Clearing at once is faster than per container.
            BlockCache.Clear();
            ReleaseObjectTables = false;
            SpilledFiles.Clear();
            ClearLoadedAssets();
            DiskCache?.Dispose();
            DiskCache = null;
            OffsetData.Clear();
            assetsFileListHash.Clear();
            TypeTrees.Clear();
            SerializedTypes.Clear();
            strings = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

            tokenSource.Dispose();
            tokenSource = new CancellationTokenSource();

            // The large object heap isn't compacted unless asked, the process would keep its peak size.
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        }

        // Called once the asset list is built. Open files drop their table when they are parked.
        public void ReleaseParkedObjectTables()
        {
            if (MemoryPolicy.Strategy != MemoryStrategy.Disk)
                return;
            ReleaseObjectTables = true;
            foreach (var assetsFile in assetsFileList)
                assetsFile.ReleaseObjectTable();
        }

        // Slow on a large heap, only for a full reset.
        public static void ReleaseMemory()
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }

        // Runs right after a file is loaded, while its blocks are still cached. Only ProcessAssets needs other files.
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

            var separateMeshes = new Dictionary<string, PPtr<Mesh>>();
            var avatars = new List<GameObject>();
            var fileID = 0;

            if (Game.Type.IsZZZGroup())
            {   
                // TODO: Refactor this to decrease the number of meshes. Possibly do this after we build the hierarchy to discover unused meshes (which are likely to be SeparateMeshes...)
                // TODO: Somehow RE the behavior used to swap meshes to determine exact mappings instead of guessing by name...
                foreach (var assetsFile in assetsFileList)
                {
                    foreach (var obj in assetsFile.EnumerateObjects(ClassIDType.Mesh))
                    {
                        if (tokenSource.IsCancellationRequested)
                        {
                            Logger.Info("Processing assets has been cancelled !!");
                            return;
                        }
                        var pptr = new PPtr<Mesh>(0, obj.m_PathID, assetsFile);
                        if (pptr.TryGet(out var mesh))
                        {
                            if (separateMeshes.ContainsKey(obj.Name))
                            {
                                // Logger.Warning($"Found possible duplicate SeparateMesh: {obj.Name}, {mesh.Name}");
                            }
                            else
                            {
                                Logger.Verbose($"Found SeparateMesh {mesh.Name}");
                                separateMeshes.Add(obj.Name, pptr);
                            }
                        }
                        else
                        {
                            throw new Exception($"Invalid PPtr for {obj.Name}");
                        }
                    }
                    fileID++;
                }
                Logger.Info($"Found {separateMeshes.Count} SeparateMeshes");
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
                        if (Game.Type.IsZZZGroup() && (m_GameObject.m_Animator != null || m_GameObject.Name.StartsWith("Avatar_") || m_GameObject.Name.EndsWith("_Model")))
                        {
                            avatars.Add(m_GameObject);
                        }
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
                                        m_Sprite.m_SpriteAtlas.TryGet(out var m_SpriteAtlaOld);
                                        if (m_SpriteAtlaOld.m_IsVariant)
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

            if (Game.Type.IsZZZGroup())
            {
                Logger.Info($"Found {avatars.Count} Avatars");
                foreach (var avatar in avatars)
                {
                    var rootName = avatar.Name;
                    Logger.Verbose($"Attempting to process SeparateMesh for {rootName}");


                    if (avatar.m_Transform != null)
                    {
                        foreach (var childPtr in avatar.m_Transform.m_Children)
                        {
                            if (childPtr.TryGet(out var child) && child.m_GameObject.TryGet(out var childGO))
                            {
                                var childName = childGO.Name;
                                foreach (var i in childGO.m_Components)
                                {
                                    if (i.TryGet<MonoBehaviour>(out var comp))
                                    {
                                        if(comp.Name == "NapLodController")
                                        {
                                            // Safely decode raw bytes to string
                                            var raw = comp.GetRawData();
                                            string Path = raw != null ? System.Text.Encoding.UTF8.GetString(raw) : string.Empty;
                                            if (string.IsNullOrEmpty(Path))
                                                continue;

                                            int assetIndex = Path.IndexOf("Assets", StringComparison.Ordinal);

                                            string trimmed;
                                            if (assetIndex != -1)
                                            {
                                                // Return the substring starting from the found index
                                                trimmed = Path.Substring(assetIndex);
                                            }
                                            else if (Path.Length > 40)
                                            {
                                                // only take substring if long enough
                                                trimmed = Path.Substring(40);
                                            }
                                            else
                                            {
                                                // too short to be useful
                                                Logger.Verbose($"NapLodController path too short ({Path.Length}), skipping");
                                                continue;
                                            }

                                            trimmed = trimmed?.Trim();
                                            if (string.IsNullOrEmpty(trimmed))
                                                continue;

                                            // ensure ".mesh" exists before taking substring
                                            int meshIndex = trimmed.IndexOf(".mesh", StringComparison.OrdinalIgnoreCase);
                                            if (meshIndex <= 0)
                                            {
                                                Logger.Verbose($".mesh not found in '{trimmed}', skipping");
                                                continue;
                                            }

                                            trimmed = trimmed.Substring(0, meshIndex);

                                            // safely get last token after '/', if present
                                            int lastSlash = trimmed.LastIndexOf('/');
                                            if (lastSlash >= 0 && lastSlash < trimmed.Length - 1)
                                                trimmed = trimmed.Substring(lastSlash + 1);

                                            trimmed = trimmed.Trim();
                                            if (string.IsNullOrEmpty(trimmed))
                                                continue;


                                            if (separateMeshes.TryGetValue(trimmed, out var meshPPtr))
                                            {
                                                Logger.Verbose($"Trying to attach {trimmed} to {childName}");
                                                if (childGO.m_SkinnedMeshRenderer != null && childGO.m_SkinnedMeshRenderer.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {trimmed} to {childName}");
                                                    childGO.m_SkinnedMeshRenderer.m_Mesh = meshPPtr;
                                                }
                                                else if (childGO.m_MeshFilter != null && childGO.m_MeshFilter.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {trimmed} to {childName}");
                                                    childGO.m_MeshFilter.m_Mesh = meshPPtr;
                                                }
                                            }
                                            else if (separateMeshes.TryGetValue(childName, out meshPPtr))
                                            {
                                                Logger.Verbose($"Trying to attach {childName} to {childName}");
                                                if (childGO.m_SkinnedMeshRenderer != null && childGO.m_SkinnedMeshRenderer.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {childName} to {childName}");
                                                    childGO.m_SkinnedMeshRenderer.m_Mesh = meshPPtr;
                                                }
                                                else if (childGO.m_MeshFilter != null && childGO.m_MeshFilter.m_Mesh.IsNull)
                                                {
                                                    Logger.Info($"Attached {childName} to {childName}");
                                                    childGO.m_MeshFilter.m_Mesh = meshPPtr;
                                                }
                                            }

                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
