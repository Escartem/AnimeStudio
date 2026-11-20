namespace AnimeStudio
{
    public abstract class Component : EditorExtension
    {
        public PPtr<GameObject> m_GameObject;

        protected Component(ObjectReader reader) : base(reader)
        {
            m_GameObject = reader.Fields.PPtr<GameObject>("m_GameObject");
        }
    }
}
