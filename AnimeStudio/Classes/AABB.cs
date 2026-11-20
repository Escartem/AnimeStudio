namespace AnimeStudio
{
    public class AABB : IYAMLExportable
    {
        public Vector3 m_Center;
        public Vector3 m_Extent;

        public AABB(ref FieldReader f)
        {
            m_Center = f.Vector3("m_Center");
            m_Extent = f.Vector3("m_Extent");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.Add(nameof(m_Center), m_Center.ExportYAML(version));
            node.Add(nameof(m_Extent), m_Extent.ExportYAML(version));
            return node;
        }
    }
}
