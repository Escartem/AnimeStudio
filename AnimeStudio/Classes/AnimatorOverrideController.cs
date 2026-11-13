using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public class AnimationClipOverride
    {
        public PPtr<AnimationClip> m_OriginalClip;
        public PPtr<AnimationClip> m_OverrideClip;

        public AnimationClipOverride(ref FieldReader f)
        {
            m_OriginalClip = f.PPtr<AnimationClip>("m_OriginalClip");
            m_OverrideClip = f.PPtr<AnimationClip>("m_OverrideClip");
        }
    }

    public sealed class AnimatorOverrideController : RuntimeAnimatorController
    {
        public PPtr<RuntimeAnimatorController> m_Controller;
        public List<AnimationClipOverride> m_Clips;

        public AnimatorOverrideController(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_Controller = f.PPtr<RuntimeAnimatorController>("m_Controller");
            m_Clips = f.List("m_Clips", static (ref FieldReader c) => new AnimationClipOverride(ref c));
        }
    }
}
