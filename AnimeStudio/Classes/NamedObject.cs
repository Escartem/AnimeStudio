namespace AnimeStudio
{
    public class NamedObject : EditorExtension
    {
        public string m_Name;

        public override string Name => m_Name;

        protected NamedObject(ObjectReader reader) : base(reader)
        {
            // the name comes first, it can be read without a layout
            m_Name = reader.Fields.IsActive ? reader.Fields.String("m_Name") : reader.ReadAlignedString();
        }
    }
}
