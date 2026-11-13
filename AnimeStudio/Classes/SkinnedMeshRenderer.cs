using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public sealed class SkinnedMeshRenderer : Renderer
    {
        public PPtr<Mesh> m_Mesh;
        public List<PPtr<Transform>> m_Bones;
        public float[] m_BlendShapeWeights;
        public PPtr<Transform> m_RootBone;
        public AABB m_AABB;
        public bool m_DirtyAABB;

        public SkinnedMeshRenderer(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_Mesh = f.PPtr<Mesh>("m_Mesh");
            m_Bones = f.PPtrList<Transform>("m_Bones");
            if (f.Has("m_BlendShapeWeights"))
                m_BlendShapeWeights = f.Array<float>("m_BlendShapeWeights");
            if (f.Has("m_RootBone"))
                m_RootBone = f.PPtr<Transform>("m_RootBone");
            if (f.Has("m_AABB"))
                m_AABB = f.Struct("m_AABB", static (ref FieldReader a) => new AABB(ref a));
            if (f.Has("m_DirtyAABB"))
                m_DirtyAABB = f.Bool("m_DirtyAABB");
        }
    }
}
