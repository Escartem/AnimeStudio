using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace AnimeStudio
{
    public partial class AssetsManager
    {
        private Dictionary<(SerializedFile File, long PathID), (SerializedFile File, long PathID)> spriteAtlases;
        private readonly Dictionary<string, Dictionary<string, Located>> locatedSources = new Dictionary<string, Dictionary<string, Located>>(StringComparer.OrdinalIgnoreCase);
        // set by LocateSource, files are recorded instead of loaded
        [ThreadStatic]
        private static Dictionary<string, Located> locating;

        internal readonly record struct Located(ArchiveRange? Range, FileReader Reader);

        public void WriteState(BinaryWriter writer, CancellationToken token = default)
        {
            writer.Write(assetsFileList.Count);
            foreach (var assetsFile in assetsFileList)
            {
                token.ThrowIfCancellationRequested();
                assetsFile.WriteState(writer);
            }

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

        public void ReadState(BinaryReader reader, CancellationToken token = default)
        {
            var count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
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
                if (!SplitFile.Exists(source))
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
    }
}
