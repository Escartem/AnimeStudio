namespace AnimeStudio
{
    public sealed class MeshFilter : Component
    {
        public PPtr<Mesh> m_Mesh;

        public MeshFilter(ObjectReader reader) : base(reader)
        {
            m_Mesh = reader.Fields.PPtr<Mesh>("m_Mesh");
        }
    }
}
