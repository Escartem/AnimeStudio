using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public class Transform : Component
    {
        public Quaternion m_LocalRotation;
        public Vector3 m_LocalPosition;
        public Vector3 m_LocalScale;
        public List<PPtr<Transform>> m_Children;
        public PPtr<Transform> m_Father;

        public Transform(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_LocalRotation = f.Quaternion("m_LocalRotation");
            m_LocalPosition = f.Vector3("m_LocalPosition");
            m_LocalScale = f.Vector3("m_LocalScale");
            m_Children = f.PPtrList<Transform>("m_Children");
            m_Father = f.PPtr<Transform>("m_Father");
        }
    }
}
