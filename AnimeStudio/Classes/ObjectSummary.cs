using System;

namespace AnimeStudio
{
    public sealed class ObjectSummary
    {
        public string Name;
        // Unnamed MonoBehaviours take the name of their script, which can be in a file loaded later. See ResolveName.
        public PPtr<MonoScript> NameScript;
        public long FullSize;
        public Type ParsedType;

        public static ObjectSummary From(Object obj)
        {
            var summary = new ObjectSummary
            {
                FullSize = FullSizeOf(obj),
                ParsedType = obj.GetType(),
            };
            if (obj is MonoBehaviour m_MonoBehaviour && string.IsNullOrEmpty(m_MonoBehaviour.m_Name) && m_MonoBehaviour.m_Script.m_FileID != 0)
                summary.NameScript = m_MonoBehaviour.m_Script;
            else
                summary.Name = obj.Name;
            return summary;
        }

        public string ResolveName() => NameScript != null ? NameScript.Name : Name;

        public static long FullSizeOf(Object obj)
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
