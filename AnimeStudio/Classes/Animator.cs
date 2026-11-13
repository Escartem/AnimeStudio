using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public sealed class Animator : Behaviour
    {
        public PPtr<Avatar> m_Avatar;
        public PPtr<RuntimeAnimatorController> m_Controller;
        public bool m_HasTransformHierarchy = true;

        public override string Name => m_GameObject.Name;

        public Animator(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_Avatar = f.PPtr<Avatar>("m_Avatar");
            m_Controller = f.PPtr<RuntimeAnimatorController>("m_Controller");
            if (f.Has("m_HasTransformHierarchy"))
                m_HasTransformHierarchy = f.Bool("m_HasTransformHierarchy");
        }
    }
}
