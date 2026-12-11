using System;
using System.IO;
using System.Collections.Generic;

namespace AnimeStudio
{
    public sealed class PPtr<T> : IYAMLExportable where T : Object
    {
        public int m_FileID;
        public long m_PathID;

        private SerializedFile assetsFile;
        private int index = -2; //-2 - Prepare, -1 - Missing
        
        public string Name => TryGet(out var obj) ? obj.Name : string.Empty;

        public PPtr(int m_FileID,  long m_PathID, SerializedFile assetsFile)
        {
            this.m_FileID = m_FileID;
            this.m_PathID = m_PathID;
            this.assetsFile = assetsFile;
        }

        public PPtr(ObjectReader reader)
        {
            m_FileID = reader.ReadInt32();
            m_PathID = reader.m_Version < SerializedFileFormatVersion.Unknown_14 ? reader.ReadInt32() : reader.ReadInt64();
            assetsFile = reader.assetsFile;
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.Style = MappingStyle.Flow;
            // like Unity, it's the ID of the object there
            node.Add("fileID", m_PathID);
            return node;
        }

        private bool TryGetAssetsFile(out SerializedFile result)
        {
            result = null;
            if (m_FileID == 0)
            {
                result = assetsFile;
                return true;
            }

            if (m_FileID > 0 && m_FileID - 1 < assetsFile.m_Externals.Count)
            {
                var assetsManager = assetsFile.assetsManager;
                var assetsFileList = assetsManager.assetsFileList;
                var assetsFileIndexCache = assetsManager.assetsFileIndexCache;

                if (index == -2)
                {
                    var name = assetsFile.m_Externals[m_FileID - 1].fileName;
                    if (!assetsFileIndexCache.TryGetValue(name, out index))
                    {
                        index = -1;
                    }
                }

                if (index >= 0)
                {
                    result = assetsFileList[index];
                    return true;
                }
            }

            return false;
        }

        public bool TryGet(out T result) => TryGet<T>(out result);

        public bool TryGet<T2>(out T2 result) where T2 : Object
        {
            if (TryGetAssetsFile(out var sourceFile) && sourceFile.TryGetObject(m_PathID, out var obj) && obj is T2 variable)
            {
                result = variable;
                return true;
            }

            result = null;
            return false;
        }

        public bool Exists()
        {
            if (!TryGetInfo(out var file, out var info))
                return false;
            if (file.SummaryOf(info) is { } summary)
                return typeof(T).IsAssignableFrom(summary.ParsedType);
            return TryGet(out _);
        }

        public bool TryGetInfo(out SerializedFile file, out ObjectInfo info)
        {
            if (TryGetAssetsFile(out file) && file.TryGetInfo(m_PathID, out info))
                return true;
            file = null;
            info = default;
            return false;
        }

        public void Set(T m_Object)
        {
            var name = m_Object.assetsFile.fileName;
            if (string.Equals(assetsFile.fileName, name, StringComparison.OrdinalIgnoreCase))
            {
                m_FileID = 0;
            }
            else
            {
                m_FileID = assetsFile.m_Externals.FindIndex(x => string.Equals(x.fileName, name, StringComparison.OrdinalIgnoreCase));
                if (m_FileID == -1)
                {
                    assetsFile.m_Externals.Add(new FileIdentifier(m_Object.assetsFile.fileName, Guid.Empty, 0));
                    m_FileID = assetsFile.m_Externals.Count;
                }
                else
                {
                    m_FileID += 1;
                }
            }

            if (!assetsFile.assetsManager.assetsFileIndexCache.TryGetValue(name, out index))
            {
                index = -1;
            }

            m_PathID = m_Object.m_PathID;
        }

        public PPtr<T2> Cast<T2>() where T2 : Object
        {
            return new PPtr<T2>(m_FileID, m_PathID, assetsFile);
        }

        public bool IsNull => m_PathID == 0 || m_FileID < 0;
    }
}
