using System.Collections.Generic;

namespace AnimeStudio
{
    public sealed class AnimatorController : RuntimeAnimatorController
    {
        public Dictionary<uint, string> m_TOS;
        public List<PPtr<AnimationClip>> m_AnimationClips;
        public ControllerConstant m_Controller;

        public AnimatorController(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            if (f.Has("m_Controller"))
                m_Controller = f.Struct("m_Controller", static (ref FieldReader s) => new ControllerConstant(ref s));
            m_TOS = new Dictionary<uint, string>();
            if (f.Has("m_TOS"))
            {
                foreach (var (key, value) in f.List("m_TOS", static (ref FieldReader e) => (e.UInt32("first"), e.String("second"))))
                    m_TOS.Add(key, value);
            }
            else if (f.Has("m_TOSData"))
            {
                // Endfield only stores the paths, keys are their CRC32
                foreach (var path in f.Strings("m_TOSData"))
                    m_TOS[SevenZip.CRC.CalculateDigestUTF8(path)] = path;
            }
            m_AnimationClips = f.PPtrList<AnimationClip>("m_AnimationClips");
        }
    }
}
