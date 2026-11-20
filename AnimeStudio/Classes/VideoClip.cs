namespace AnimeStudio
{
    public class StreamedResource
    {
        public string m_Source;
        public long m_Offset; //ulong
        public long m_Size; //ulong

        public StreamedResource(ref FieldReader f)
        {
            m_Source = f.String("m_Source");
            m_Offset = f.Integer("m_Offset");
            m_Size = f.Integer("m_Size");
        }
    }

    public sealed class VideoClip : NamedObject
    {
        public ResourceReader m_VideoData;
        public string m_OriginalPath;
        public StreamedResource m_ExternalResources;

        public VideoClip(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_OriginalPath = f.String("m_OriginalPath");
            m_ExternalResources = f.Struct("m_ExternalResources", static (ref FieldReader s) => new StreamedResource(ref s));
            f.Finish();
            m_VideoData = !string.IsNullOrEmpty(m_ExternalResources.m_Source)
                ? new ResourceReader(m_ExternalResources.m_Source, assetsFile, m_ExternalResources.m_Offset, m_ExternalResources.m_Size)
                : new ResourceReader(reader, reader.BaseStream.Position, m_ExternalResources.m_Size);
        }
    }
}
