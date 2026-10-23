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
            int m_Component_size = reader.ReadInt32();
            m_Components = new List<PPtr<Component>>();
            for (int i = 0; i < m_Component_size; i++)
            {
                if ((version[0] == 5 && version[1] < 5) || version[0] < 5) //5.5 down
                {
                    int first = reader.ReadInt32();
                }
                m_Components.Add(new PPtr<Component>(reader));
            }

            var m_Layer = reader.ReadInt32();
            // Names repeat a lot (bones, LODs), pooled.
            m_Name = reader.assetsFile.assetsManager.Intern(reader.ReadAlignedString());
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

        public bool HasModel() => HasMesh(m_Transform, new List<bool>());
        private static bool HasMesh(Transform m_Transform, List<bool> meshes)
        {
            try
            {
                m_Transform.m_GameObject.TryGet(out var m_GameObject);

                if (m_GameObject.m_MeshRenderer != null)
                {
                    meshes.Add(RendererHasMesh(m_GameObject.m_MeshRenderer));
                }

                if (m_GameObject.m_SkinnedMeshRenderer != null)
                {
                    meshes.Add(RendererHasMesh(m_GameObject.m_SkinnedMeshRenderer));
                }

                foreach (var pptr in m_Transform.m_Children)
                {
                    if (pptr.TryGet(out var child))
                        meshes.Add(HasMesh(child, meshes));
                }

                return meshes.Any(x => x == true);
            }
            catch(Exception e)
            {
                Logger.Warning($"Unable to verify if {m_Transform?.Name} has meshes, skipping...");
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
