using System.Collections.Generic;

namespace AnimeStudio
{
    public class ResourceManager : Object
    {
        public List<KeyValuePair<string, PPtr<Object>>> m_Container;

        public ResourceManager(ObjectReader reader) : base(reader)
        {
            m_Container = reader.Fields.List("m_Container", static (ref FieldReader e) => new KeyValuePair<string, PPtr<Object>>(e.String("first"), e.PPtr<Object>("second")));
        }
    }
}
