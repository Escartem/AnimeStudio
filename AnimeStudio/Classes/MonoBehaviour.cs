namespace AnimeStudio
{
    public sealed class MonoBehaviour : Behaviour
    {
        public PPtr<MonoScript> m_Script;
        public string m_Name;

        public override string Name => string.IsNullOrEmpty(m_Name) ? m_Script.Name : m_Name;

        public MonoBehaviour(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_Script = f.PPtr<MonoScript>("m_Script");
            m_Name = f.String("m_Name");
        }
    }
}
