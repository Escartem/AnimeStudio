namespace AnimeStudio
{
    public sealed class MonoScript : NamedObject
    {
        public string m_ClassName;
        public string m_Namespace;
        public string m_AssemblyName;

        public override string Name => string.IsNullOrEmpty(m_Name) ? m_ClassName : m_Name;

        public MonoScript(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_ClassName = f.String("m_ClassName");
            if (f.Has("m_Namespace"))
                m_Namespace = f.String("m_Namespace");
            if (f.Has("m_AssemblyName"))
                m_AssemblyName = f.String("m_AssemblyName");
        }
    }
}
