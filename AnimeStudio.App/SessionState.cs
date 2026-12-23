using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace AnimeStudio.App
{
    public static class SessionState
    {
        public const string Extension = ".asstate";
        private const string Magic = "AnimeStudio state";
        private const int FormatVersion = 2;

        public sealed record Source(string Path, long Length, DateTime LastWriteUtc)
        {
            public bool IsUnchanged() => SplitFile.GetInfo(Path) == (Length, LastWriteUtc);
        }

        public sealed record Header(string Game, string GameVersion, string Title, DateTime Saved, string AppVersion, int FileCount, int RowCount, IReadOnlyList<Source> Sources)
        {
            public List<string> ChangedSources() => Sources.Where(x => !x.IsUnchanged()).Select(x => x.Path).ToList();
        }

        public static bool CanSave(Game game, out string reason)
        {
            // ZZZ swaps meshes at load, a restore can't redo it
            if (game.Hooks.ChangesAssetsOnLoad)
            {
                reason = $"{game.Name} can't be saved: its meshes are matched to the renderers while loading";
                return false;
            }
            reason = null;
            return true;
        }

        public static bool IsMadeFrom(string path, Game game, IEnumerable<string> sources)
        {
            var header = ReadHeader(path);
            var loaded = sources.ToHashSet(StringComparer.OrdinalIgnoreCase);
            // the ones that aren't on the disk aren't in the header
            return header.Game == game.Name && header.Sources.All(x => loaded.Remove(x.Path)) && loaded.All(x => SplitFile.GetInfo(x) == null);
        }

        public static void Save(string path, StudioContext context, AssetCatalog catalog, string title, CancellationToken token = default)
        {
            var manager = context.AssetsManager;
            if (!CanSave(context.Game, out var reason))
                throw new NotSupportedException(reason);
            if (File.Exists(path) && new FileInfo(path).IsReadOnly)
                throw new UnauthorizedAccessException($"{path} is read-only");

            var files = manager.assetsFileList;
            // a file takes about as long as this many rows or nodes
            const int FileSteps = 8;
            var steps = files.Count * FileSteps + catalog.Rows.Count + catalog.Scene.Count;
            var step = 0;
            var nextReport = 0;
            void Step(int count = 1)
            {
                step += count;
                if (step < nextReport)
                    return;
                nextReport = step + 0x4000;
                token.ThrowIfCancellationRequested();
                Progress.Report(step, steps);
            }

            Progress.Reset();
            var fileIndex = new Dictionary<SerializedFile, int>(files.Count, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < files.Count; i++)
                fileIndex[files[i]] = i;
            var sources = new List<Source>();
            foreach (var source in manager.SourcePaths())
            {
                if (SplitFile.GetInfo(source) is { } info)
                    sources.Add(new Source(source, info.Length, info.LastWriteUtc));
            }

            // a failed save keeps the previous state
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var temp = path + ".tmp";
            try
            {
                using (var stream = File.Create(temp))
                using (var brotli = new BrotliStream(stream, CompressionLevel.Fastest))
                using (var writer = new BinaryWriter(new BufferedStream(brotli, 1 << 16), Encoding.UTF8))
                {
                    writer.Write(Magic);
                    writer.Write(FormatVersion);
                    writer.Write(GameNumbers.Of(context.Game.Name));
                    writer.Write(context.Game.Name);
                    writer.Write(manager.SpecifyGameVersion ?? string.Empty);
                    writer.Write(title ?? string.Empty);
                    writer.Write(DateTime.UtcNow.Ticks);
                    writer.Write(AppInfo.Version ?? string.Empty);
                    writer.Write(files.Count);
                    writer.Write(catalog.Rows.Count);
                    writer.Write(sources.Count);
                    foreach (var source in sources)
                    {
                        writer.Write(source.Path);
                        writer.Write(source.Length);
                        writer.Write(source.LastWriteUtc.Ticks);
                    }

                    manager.WriteState(writer, () => Step(FileSteps));

                    writer.Write(catalog.ProductName ?? string.Empty);
                    writer.Write(catalog.Rows.Count);
                    var named = 0;
                    for (var i = 0; i < catalog.Rows.Count; i++)
                    {
                        Step();
                        var row = catalog.Rows[i];
                        // as it is in the game files, the paths are looked up again after a restore
                        var original = named < catalog.Named.Count && catalog.Named[named].Row == row ? catalog.Named[named++] : new NamedRow(row, row.Container, null);
                        WriteRow(writer, row, original.Name ?? row.Name, original.Container, fileIndex);
                    }

                    catalog.Scene.Write(writer, x => fileIndex.TryGetValue(x, out var index) ? index : -1, () => Step());
                    WriteClasses(writer, catalog.Classes);
                }
                token.ThrowIfCancellationRequested();
                File.Move(temp, path, true);
            }
            catch
            {
                File.Delete(temp);
                throw;
            }
        }

        public static Header ReadHeader(string path)
        {
            using var reader = OpenReader(path);
            return ReadHeader(reader);
        }

        public static AssetCatalog Restore(string path, StudioContext context, CancellationToken token = default)
        {
            using var reader = OpenReader(path);
            ReadHeader(reader);
            var manager = context.AssetsManager;
            manager.ReadState(reader, token);
            var files = manager.assetsFileList;

            var productName = reader.ReadString();
            var count = reader.ReadInt32();
            var rows = new List<AssetRow>(count);
            for (var i = 0; i < count; i++)
            {
                ReportRow(i, count, token);
                if (ReadRow(reader, manager) is { } row)
                    rows.Add(row);
            }

            var scene = SceneGraph.Read(reader, files, manager.Intern);
            var classes = ReadClasses(reader);
            return new AssetCatalog(rows, scene, classes, productName.Length > 0 ? productName : null);
        }

        private static void ReportRow(int index, int count, CancellationToken token)
        {
            if ((index & 0xFFFF) != 0)
                return;
            token.ThrowIfCancellationRequested();
            Progress.Report(index, count);
        }

        private static BinaryReader OpenReader(string path)
        {
            var stream = File.OpenRead(path);
            var reader = new BinaryReader(new BufferedStream(new BrotliStream(stream, CompressionMode.Decompress), 1 << 16), Encoding.UTF8);
            try
            {
                if (reader.ReadString() != Magic)
                    throw new InvalidDataException($"{Path.GetFileName(path)} is not an AnimeStudio state");
            }
            catch (Exception e) when (e is not InvalidDataException)
            {
                reader.Dispose();
                throw new InvalidDataException($"{Path.GetFileName(path)} is not an AnimeStudio state", e);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
            return reader;
        }

        private static Header ReadHeader(BinaryReader reader)
        {
            var version = reader.ReadInt32();
            if (version is < 1 or > FormatVersion)
                throw new InvalidDataException($"The state was saved by another version of AnimeStudio (format {version}), load the files again");
            // older versions look the game up with it
            reader.ReadInt32();
            var game = reader.ReadString();
            var gameVersion = version >= 2 ? reader.ReadString() : string.Empty;
            var title = reader.ReadString();
            var saved = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            var appVersion = reader.ReadString();
            var fileCount = reader.ReadInt32();
            var rowCount = reader.ReadInt32();
            var count = reader.ReadInt32();
            var sources = new List<Source>(count);
            for (var i = 0; i < count; i++)
                sources.Add(new Source(reader.ReadString(), reader.ReadInt64(), new DateTime(reader.ReadInt64(), DateTimeKind.Utc)));
            return new Header(game, gameVersion.Length > 0 ? gameVersion : null, title, saved, appVersion, fileCount, rowCount, sources);
        }

        private static void WriteRow(BinaryWriter writer, AssetRow row, string name, string container, Dictionary<SerializedFile, int> fileIndex)
        {
            writer.Write(row.IsVirtual);
            if (row.IsVirtual)
            {
                writer.Write(name ?? string.Empty);
                writer.Write((int)row.Type);
                writer.Write(row.ExternalPath ?? string.Empty);
                writer.Write(row.FullSize);
                writer.Write(container ?? string.Empty);
                return;
            }
            writer.Write(row.SourceFile != null && fileIndex.TryGetValue(row.SourceFile, out var index) ? index : -1);
            writer.Write((int)row.Type);
            writer.Write(row.PathID);
            writer.Write(name ?? string.Empty);
            writer.Write(container ?? string.Empty);
            writer.Write(row.FullSize);
            writer.Write(row.Index);
            writer.Write(row.SceneNode);
            WriteNullable(writer, row.InfoText);
            WriteNullable(writer, row.CachedHash);
        }

        private static AssetRow ReadRow(BinaryReader reader, AssetsManager manager)
        {
            if (reader.ReadBoolean())
            {
                var name = reader.ReadString();
                var type = (ClassIDType)reader.ReadInt32();
                var externalPath = reader.ReadString();
                var fullSize = reader.ReadInt64();
                return new AssetRow(name, type, externalPath, fullSize, reader.ReadString());
            }
            var file = reader.ReadInt32();
            var rowType = (ClassIDType)reader.ReadInt32();
            var pathID = reader.ReadInt64();
            var rowName = manager.Intern(reader.ReadString());
            var container = manager.Intern(reader.ReadString());
            var size = reader.ReadInt64();
            var index = reader.ReadInt32();
            var sceneNode = reader.ReadInt32();
            var infoText = ReadNullable(reader);
            var hash = ReadNullable(reader);
            if (file < 0)
                return null;
            return new AssetRow(manager.assetsFileList[file], rowType, pathID, rowName, size, hash)
            {
                Container = container,
                Index = index,
                SceneNode = sceneNode,
                InfoText = infoText,
            };
        }

        private static void WriteClasses(BinaryWriter writer, IReadOnlyList<ClassStructureGroup> groups)
        {
            var trees = new List<TypeTree>();
            var treeIndex = new Dictionary<TypeTree, int>(ReferenceEqualityComparer.Instance);
            foreach (var group in groups)
            {
                foreach (var structure in group.Classes)
                {
                    if (structure.Type != null && !treeIndex.ContainsKey(structure.Type))
                    {
                        treeIndex.Add(structure.Type, trees.Count);
                        trees.Add(structure.Type);
                    }
                }
            }
            writer.Write(trees.Count);
            foreach (var tree in trees)
            {
                writer.Write(tree.m_Nodes.Count);
                foreach (var node in tree.m_Nodes)
                {
                    writer.Write(node.m_Type ?? string.Empty);
                    writer.Write(node.m_Name ?? string.Empty);
                    writer.Write(node.m_ByteSize);
                    writer.Write(node.m_Index);
                    writer.Write(node.m_TypeFlags);
                    writer.Write(node.m_Version);
                    writer.Write(node.m_MetaFlag);
                    writer.Write(node.m_Level);
                    writer.Write(node.m_TypeStrOffset);
                    writer.Write(node.m_NameStrOffset);
                    writer.Write(node.m_RefTypeHash);
                }
                writer.Write(tree.m_StringBuffer?.Length ?? -1);
                if (tree.m_StringBuffer != null)
                    writer.Write(tree.m_StringBuffer);
            }
            writer.Write(groups.Count);
            foreach (var group in groups)
            {
                writer.Write(group.Version ?? string.Empty);
                var classes = group.Classes.Where(x => x.Type != null).ToList();
                writer.Write(classes.Count);
                foreach (var structure in classes)
                {
                    writer.Write(structure.Id);
                    writer.Write(treeIndex[structure.Type]);
                }
            }
        }

        private static List<ClassStructureGroup> ReadClasses(BinaryReader reader)
        {
            var trees = new TypeTree[reader.ReadInt32()];
            for (var i = 0; i < trees.Length; i++)
            {
                var count = reader.ReadInt32();
                var nodes = new List<TypeTreeNode>(count);
                for (var n = 0; n < count; n++)
                {
                    nodes.Add(new TypeTreeNode
                    {
                        m_Type = reader.ReadString(),
                        m_Name = reader.ReadString(),
                        m_ByteSize = reader.ReadInt32(),
                        m_Index = reader.ReadInt32(),
                        m_TypeFlags = reader.ReadInt32(),
                        m_Version = reader.ReadInt32(),
                        m_MetaFlag = reader.ReadInt32(),
                        m_Level = reader.ReadInt32(),
                        m_TypeStrOffset = reader.ReadUInt32(),
                        m_NameStrOffset = reader.ReadUInt32(),
                        m_RefTypeHash = reader.ReadUInt64(),
                    });
                }
                var length = reader.ReadInt32();
                trees[i] = new TypeTree { m_Nodes = nodes, m_StringBuffer = length >= 0 ? reader.ReadBytes(length) : null };
            }
            var groups = new List<ClassStructureGroup>(reader.ReadInt32());
            for (var g = groups.Capacity; g > 0; g--)
            {
                var version = reader.ReadString();
                var count = reader.ReadInt32();
                var classes = new List<ClassStructure>(count);
                for (var i = 0; i < count; i++)
                    classes.Add(new ClassStructure(reader.ReadInt32(), trees[reader.ReadInt32()]));
                groups.Add(new ClassStructureGroup(version, classes));
            }
            return groups;
        }

        private static void WriteNullable(BinaryWriter writer, string value)
        {
            writer.Write(value != null);
            if (value != null)
                writer.Write(value);
        }

        private static string ReadNullable(BinaryReader reader) => reader.ReadBoolean() ? reader.ReadString() : null;
    }
}
