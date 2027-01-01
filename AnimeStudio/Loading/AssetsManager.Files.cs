using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace AnimeStudio
{
    public partial class AssetsManager
    {
        private void LoadError(string message, Exception e = null)
        {
            if (e == null)
                Logger.Error(message);
            else
                Logger.Error(message, e);
            Report?.LoadError(message, e);
        }

        private void LoadFile(string fullName)
        {
            var previousSource = loadingSource;
            loadingSource = fullName;
            try
            {
                if (Game != null && Game.Hooks.LoadFile(this, fullName))
                {
                    return;
                }

                FileReader reader;
                try
                {
                    reader = new FileReader(fullName).PreProcessing(Game);
                }
                catch (Exception e) when (locating == null)
                {
                    LoadError($"Error while opening {fullName}", e);
                    return;
                }
                LoadFile(reader);
            }
            finally
            {
                loadingSource = previousSource;
            }
        }

        private const int MaxNesting = 8;
        [ThreadStatic]
        private static int nesting;

        private void LoadFile(FileReader reader)
        {
            // an archive can hold itself
            if (nesting >= MaxNesting)
            {
                Logger.Warning($"{reader.FullPath} is inside of too many archives, skipping it");
                reader.Dispose();
                return;
            }
            nesting++;
            try
            {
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
                        LoadCompressedFile(reader, CompressedFile.OpenGZip);
                        break;
                    case FileType.BrotliFile:
                        LoadCompressedFile(reader, CompressedFile.OpenBrotli);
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
                    case > FileType.VFSFile when GameManager.GetFormat(reader.FileType) != null:
                        LoadGameBlockFile(reader);
                        break;
                    default:
                        reader.Dispose();
                        break;
                }
            }
            finally
            {
                nesting--;
            }
        }

        private void LoadCompressedFile(FileReader reader, Func<FileReader, FileReader> open)
        {
            FileReader unpacked;
            try
            {
                unpacked = open(reader);
            }
            catch (Exception e) when (locating == null)
            {
                LoadError($"Error while unpacking {reader.FullPath}", e);
                return;
            }
            LoadFile(unpacked);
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

                    // looking for externals scans the folder recursively
                    if (ResolveDependencies)
                    {
                        AddExternals(assetsFile, Path.GetDirectoryName(reader.FullPath));
                    }
                }
                catch (Exception e)
                {
                    LoadError($"Error while reading assets file {reader.FullPath}", e);
                    reader.Dispose();
                }
            }
            else
            {
                Logger.Info($"Skipping {reader.FullPath}");
                reader.Dispose();
            }
        }

        private void AddExternals(SerializedFile assetsFile, string folder)
        {
            lock (importFiles)
            {
                foreach (var external in assetsFile.m_Externals)
                {
                    var name = external.fileName;
                    var path = Path.Combine(folder, name);
                    if (importFilesHash.Contains(name) || noexistFiles.Contains(path))
                        continue;
                    if (SplitFile.Find(folder, name) is { } found)
                    {
                        importFiles.Add(found);
                        importFilesHash.Add(name);
                    }
                    else
                    {
                        Logger.Verbose($"{name}, needed by {assetsFile.fileName}, was not found");
                        noexistFiles.Add(path);
                    }
                }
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
                    LoadError($"Error while reading assets file {reader.FullPath} from {Path.GetFileName(originalPath)}", e);
                    if (!AddResourceReader(reader.FileName, reader))
                    {
                        reader.Dispose();
                    }
                }
            }
            else
            {
                Logger.Info($"Skipping {originalPath} ({reader.FileName})");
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

            if (Game == null || string.IsNullOrEmpty(originalPath))
            {
                return unityVersion;
            }

            return Game.Hooks.ResolveUnityVersion(this, originalPath) ?? unityVersion;
        }

        private void LoadWebFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FullPath);
            try
            {
                var webFile = new WebFile(reader);
                foreach (var file in webFile.fileList)
                {
                    if (tokenSource.IsCancellationRequested)
                        break;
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
                            LoadFile(subReader);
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
                LoadError($"Error while reading web file {reader.FullPath}", e);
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
                using var archive = new ZipArchive(reader.BaseStream, ZipArchiveMode.Read);
                Logger.Verbose($"Found {archive.Entries.Count} entries");

                // registered first, so files that need them don't look for them on disk
                var splitFiles = new HashSet<string>();
                lock (importFiles)
                {
                    foreach (var entry in archive.Entries)
                    {
                        if (entry.Name.Contains(".split"))
                        {
                            var baseName = Path.GetFileNameWithoutExtension(entry.Name);
                            splitFiles.Add(Path.Combine(Path.GetDirectoryName(entry.FullName), baseName));
                            importFilesHash.Add(baseName);
                        }
                        else
                        {
                            importFilesHash.Add(entry.Name);
                        }
                    }
                }

                foreach (var basePath in splitFiles)
                {
                    if (tokenSource.IsCancellationRequested)
                        break;
                    try
                    {
                        LoadEntry(Path.GetFileName(basePath), Path.Combine(reader.FullPath, basePath), Unpacker.Unpack(OpenParts(archive, basePath)));
                    }
                    catch (Exception e)
                    {
                        LoadError($"Error while reading zip split file {basePath}", e);
                    }
                }

                foreach (var entry in archive.Entries)
                {
                    if (tokenSource.IsCancellationRequested)
                        break;
                    if (entry.Name.Length == 0 || entry.Name.Contains(".split"))
                        continue;
                    try
                    {
                        var stream = Unpacker.Unpack(new[] { entry.Open() }, entry.Length);
                        LoadEntry(entry.Name, Path.Combine(reader.FullPath, entry.FullName), stream);
                    }
                    catch (Exception e)
                    {
                        LoadError($"Error while reading zip entry {entry.FullName}", e);
                    }
                }
            }
            catch (Exception e)
            {
                LoadError($"Error while reading zip file {reader.FileName}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }

        private void LoadEntry(string name, string path, Stream stream)
        {
            var reader = new FileReader(path, stream).PreProcessing(Game);
            if (reader.FileType != FileType.ResourceFile)
            {
                LoadFile(reader);
                return;
            }
            reader.Position = 0;
            if (!IsResourceName(name) || !AddResourceReader(name, reader))
                reader.Dispose();
        }

        private static IEnumerable<Stream> OpenParts(ZipArchive archive, string path)
        {
            for (var part = 0; archive.GetEntry($"{path}.split{part}".Replace('\\', '/')) is { } entry; part++)
                yield return entry.Open();
        }

        private void LoadBlockFile(FileReader reader)
        {
            Logger.Info("Loading " + reader.FullPath);
            try
            {
                using var source = reader.BaseStream is FileStream file ? FileSource.Open(file.Name) : null;
                OffsetStream stream = GameManager.GetFormat(reader.FileType)?.OpenBlocks(reader, Game)
                    ?? new OffsetStream(reader.BaseStream, 0);

                Progress.Reset();
                using (stream)
                {
                    var total = stream.Length;
                    var picked = Game.Hooks.UsesManualOffsets ? FilterOffsetsFor(reader.FileName) : new List<long>();
                    var done = 0;
                    foreach (var offset in picked.Count > 0 ? picked : stream.GetOffsets(reader.FullPath))
                    {
                        if (tokenSource.IsCancellationRequested)
                            break;
                        var name = offset.ToString("X8");
                        Logger.Verbose($"Loading Block {name}");

                        var dummyPath = Path.Combine(Path.GetDirectoryName(reader.FullPath), name);
                        var subReader = new FileReader(dummyPath, stream, true);
                        if (picked.Count > 0)
                            subReader.Position = offset;
                        LoadGameBlockFile(subReader, reader.FullPath, offset, false);

                        if (picked.Count > 0)
                            Progress.Report(++done, picked.Count);
                        else
                            Progress.Report((int)(offset * 1000.0 / total), 1000);
                    }
                }
            }
            catch (Exception e)
            {
                LoadError($"Error while reading block file {reader.FileName}", e);
            }
            finally
            {
                reader.Dispose();
            }
        }

        internal void LoadGameBlockFile(FileReader reader, string originalPath = null, long originalOffset = 0, bool log = true)
        {
            if (log)
            {
                Logger.Info("Loading " + reader.FullPath);
            }
            try
            {
                var file = ArchiveFile.Open(reader, Game);
                if (Report is { } report)
                    file.BlockDamaged = (message, e) => report.LoadError($"{message} in {reader.FullPath}", e);
                lock (archives)
                    archives.Add(file);

                Logger.Verbose($"file total size: {file.m_Header.size:X8}");
                // resource files first, objects are read with their CAB and some need the .resS next to it
                var assetsReaders = new List<FileReader>();
                foreach (var innerFile in file.fileList)
                {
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
                        if (!AddResourceReader(innerFile.fileName, cabReader))
                        {
                            cabReader.Dispose();
                        }
                    }
                }
                foreach (var cabReader in assetsReaders)
                {
                    if (tokenSource.IsCancellationRequested)
                    {
                        cabReader.Dispose();
                        continue;
                    }
                    LoadAssetsFromMemory(cabReader, originalPath ?? reader.FullPath, file.m_Header.unityRevision, originalOffset);
                }
                file.ReleaseDirectory();
            }
            catch (InvalidCastException)
            {
                LoadError($"Game type mismatch, Expected {ArchiveFile.ExpectedGameClass(reader.FileType)} but got {Game.Name} ({Game.GetType().Name}) !!");
            }
            catch (Exception e)
            {
                var str = $"Error while reading file {reader.FullPath}";
                if (originalPath != null)
                {
                    str += $" from {Path.GetFileName(originalPath)}";
                }
                LoadError(str, e);
            }
            finally
            {
                reader.Dispose();
                AfterBundleLoaded?.Invoke();
            }
        }

        private List<long> FilterOffsetsFor(string fileName)
        {
            var offsets = new HashSet<long>();
            foreach (var item in FilterItemsFor(fileName))
            {
                if (item.Offset >= 0)
                    offsets.Add(item.Offset);
                else if (CabMap.TryGetOffsets(item.Source, out var found))
                    offsets.UnionWith(found);
            }
            return offsets.ToList();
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
    }
}
