using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public class StaticBatchInfo
    {
        public ushort firstSubMesh;
        public ushort subMeshCount;

        public StaticBatchInfo(ref FieldReader f)
        {
            firstSubMesh = f.UInt16("firstSubMesh");
            subMeshCount = f.UInt16("subMeshCount");
        }
    }

    public abstract class Renderer : Component
    {
        public List<PPtr<Material>> m_Materials;
        public StaticBatchInfo m_StaticBatchInfo;
        public uint[] m_SubsetIndices;
        public PPtr<Transform> m_StaticBatchRoot;

        protected Renderer(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_Materials = f.PPtrList<Material>("m_Materials");
            if (f.Has("m_StaticBatchInfo"))
                m_StaticBatchInfo = f.Struct("m_StaticBatchInfo", static (ref FieldReader s) => new StaticBatchInfo(ref s));
            else if (f.Has("m_SubsetIndices"))
                m_SubsetIndices = f.Array<uint>("m_SubsetIndices");
            if (f.Has("m_StaticBatchRoot"))
                m_StaticBatchRoot = f.PPtr<Transform>("m_StaticBatchRoot");
        }
    }
}
