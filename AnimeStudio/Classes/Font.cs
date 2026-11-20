namespace AnimeStudio
{
    public sealed class Font : NamedObject
    {
        public byte[] m_FontData;

        public Font(ObjectReader reader) : base(reader)
        {
            var data = reader.Fields.Bytes("m_FontData");
            if (data.Length > 0)
                m_FontData = data;
        }
    }
}
