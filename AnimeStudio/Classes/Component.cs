using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public abstract class Component : EditorExtension
    {
        public PPtr<GameObject> m_GameObject;

        protected Component(ObjectReader reader) : base(reader)
        {
            m_GameObject = reader.Fields.IsActive
                ? reader.Fields.PPtr<GameObject>("m_GameObject")
                : new PPtr<GameObject>(reader);
        }
    }
}
