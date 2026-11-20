namespace AnimeStudio
{
    // gone since 2019.3
    public sealed class MovieTexture : Texture
    {
        public byte[] m_MovieData;
        public PPtr<AudioClip> m_AudioClip;

        public MovieTexture(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            if (!f.Has("m_MovieData"))
                return;
            m_AudioClip = f.PPtr<AudioClip>("m_AudioClip");
            m_MovieData = f.Bytes("m_MovieData");
        }
    }
}
