using AnimeStudio;
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public sealed class GameObject : EditorExtension
    {
        public List<PPtr<Component>> m_Components;
        public string m_Name;

        public Transform m_Transform;
        public MeshRenderer m_MeshRenderer;
        public MeshFilter m_MeshFilter;
        public SkinnedMeshRenderer m_SkinnedMeshRenderer;
        public Animator m_Animator;
        public Animation m_Animation;

        public override string Name => m_Name;
        public GameObject(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            // class id and pointer pairs before 5.5
            m_Components = f.ElementTypeOf("m_Component") == "pair"
                ? f.List("m_Component", static (ref FieldReader c) => c.PPtr<Component>("second"))
                : f.List("m_Component", static (ref FieldReader c) => c.PPtr<Component>("component"));
            m_Name = reader.assetsFile.assetsManager.Intern(f.String("m_Name"));
        }

        // last component of each kind wins
        public void LinkComponents()
        {
            foreach (var pptr in m_Components)
            {
                if (!pptr.TryGetInfo(out _, out var info) || !ObjectFactory.IsLinkedComponent(SerializedFile.TypeOf(info)) || !pptr.TryGet(out var m_Component))
                    continue;
                switch (m_Component)
                {
                    case Transform transform:
                        m_Transform = transform;
                        break;
                    case MeshRenderer meshRenderer:
                        m_MeshRenderer = meshRenderer;
                        break;
                    case MeshFilter meshFilter:
                        m_MeshFilter = meshFilter;
                        break;
                    case SkinnedMeshRenderer skinnedMeshRenderer:
                        m_SkinnedMeshRenderer = skinnedMeshRenderer;
                        break;
                    case Animator animator:
                        m_Animator = animator;
                        break;
                    case Animation animation:
                        m_Animation = animation;
                        break;
                }
            }
        }

        public bool HasModel() => m_Transform != null && HasMesh(m_Transform, null);

        private static bool HasMesh(Transform m_Transform, HashSet<Transform> seen)
        {
            try
            {
                m_Transform.m_GameObject.TryGet(out var m_GameObject);

                if (m_GameObject.m_MeshRenderer != null && RendererHasMesh(m_GameObject.m_MeshRenderer))
                    return true;
                if (m_GameObject.m_SkinnedMeshRenderer != null && RendererHasMesh(m_GameObject.m_SkinnedMeshRenderer))
                    return true;

                foreach (var pptr in m_Transform.m_Children)
                {
                    // children that are their own parents in damaged files
                    if (pptr.TryGet(out var child) && (seen ??= new() { m_Transform }).Add(child) && HasMesh(child, seen))
                        return true;
                }
                return false;
            }
            catch (Exception e)
            {
                Logger.Warning($"Unable to verify if {m_Transform?.Name} has meshes, skipping: {e.Message}");
                return false;
            }
        }

        private static bool RendererHasMesh(Renderer meshR)
        {
            if (meshR is SkinnedMeshRenderer sMesh)
            {
                return sMesh.m_Mesh.Exists();
            }
            meshR.m_GameObject.TryGet(out var m_GameObject);
            return m_GameObject.m_MeshFilter != null && m_GameObject.m_MeshFilter.m_Mesh.Exists();
        }
    }
}
