namespace AnimeStudio
{
    public abstract class Behaviour : Component
    {
        public byte m_Enabled;

        protected Behaviour(ObjectReader reader) : base(reader)
        {
            m_Enabled = (byte)reader.Fields.Integer("m_Enabled");
        }
    }
}
