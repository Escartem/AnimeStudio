using System.Collections.Generic;

namespace AnimeStudio
{
    public sealed class Animation : Behaviour
    {
        public List<PPtr<AnimationClip>> m_Animations;

        public Animation(ObjectReader reader) : base(reader)
        {
            m_Animations = reader.Fields.PPtrList<AnimationClip>("m_Animations");
        }
    }
}
