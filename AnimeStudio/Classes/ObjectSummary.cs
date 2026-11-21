using System;

namespace AnimeStudio
{
    public readonly struct ObjectSummary
    {
        public string Name { get; init; }
        // unnamed MonoBehaviours take the name of their script, which can be in a file loaded later
        public FileRef Script { get; init; }
        public long FullSize { get; init; }
        public Type ParsedType { get; init; }

        public static ObjectSummary From(Object obj)
        {
            var byScript = obj is MonoBehaviour script && string.IsNullOrEmpty(script.m_Name) && script.m_Script.m_FileID != 0;
            return new ObjectSummary
            {
                Name = byScript ? null : obj.assetsFile.assetsManager.Intern(obj.Name),
                Script = byScript ? FileRef.Of(((MonoBehaviour)obj).m_Script) : default,
                FullSize = FullSizeOf(obj),
                ParsedType = obj.GetType(),
            };
        }

        private static long FullSizeOf(Object obj)
        {
            long size = obj.byteSize;
            switch (obj)
            {
                case Texture2D m_Texture2D when !string.IsNullOrEmpty(m_Texture2D.m_StreamData?.path):
                    size += m_Texture2D.m_StreamData.size;
                    break;
                case AudioClip m_AudioClip when !string.IsNullOrEmpty(m_AudioClip.m_Source):
                    size += m_AudioClip.m_Size;
                    break;
                case VideoClip m_VideoClip when !string.IsNullOrEmpty(m_VideoClip.m_OriginalPath):
                    size += m_VideoClip.m_ExternalResources.m_Size;
                    break;
            }
            return size;
        }
    }
}
