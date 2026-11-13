using System;
using System.Collections.Generic;

namespace AnimeStudio
{
    // avatar meshes are stored apart and attached by name, from NapLodController or the child's own name
    internal sealed class ZenlessAssetProcessor : AssetProcessor
    {
        private readonly AssetsManager manager;
        private readonly Dictionary<string, PPtr<Mesh>> separateMeshes = new Dictionary<string, PPtr<Mesh>>();
        private readonly List<GameObject> avatars = new List<GameObject>();
        private int fileID = 0;

        public ZenlessAssetProcessor(AssetsManager manager) => this.manager = manager;

        public override bool Begin()
        {
            // TODO: Refactor this to decrease the number of meshes. Possibly do this after we build the hierarchy to discover unused meshes (which are likely to be SeparateMeshes...)
            // TODO: Somehow RE the behavior used to swap meshes to determine exact mappings instead of guessing by name...
            foreach (var assetsFile in manager.assetsFileList)
            {
                foreach (var obj in assetsFile.EnumerateObjects(ClassIDType.Mesh))
                {
                    if (manager.tokenSource.IsCancellationRequested)
                    {
                        Logger.Info("Processing assets has been cancelled !!");
                        return false;
                    }
                    var pptr = new PPtr<Mesh>(0, obj.m_PathID, assetsFile);
                    if (pptr.TryGet(out var mesh))
                    {
                        if (separateMeshes.ContainsKey(obj.Name))
                        {
                            // Logger.Warning($"Found possible duplicate SeparateMesh: {obj.Name}, {mesh.Name}");
                        }
                        else
                        {
                            Logger.Verbose($"Found SeparateMesh {mesh.Name}");
                            separateMeshes.Add(obj.Name, pptr);
                        }
                    }
                    else
                    {
                        throw new Exception($"Invalid PPtr for {obj.Name}");
                    }
                }
                fileID++;
            }
            Logger.Info($"Found {separateMeshes.Count} SeparateMeshes");
            return true;
        }

        public override void OnGameObject(GameObject m_GameObject)
        {
            if (m_GameObject.m_Animator != null || m_GameObject.Name.StartsWith("Avatar_") || m_GameObject.Name.EndsWith("_Model"))
            {
                avatars.Add(m_GameObject);
            }
        }

        public override void End()
        {
            Logger.Info($"Found {avatars.Count} Avatars");
            foreach (var avatar in avatars)
            {
                var rootName = avatar.Name;
                Logger.Verbose($"Attempting to process SeparateMesh for {rootName}");


                if (avatar.m_Transform != null)
                {
                    foreach (var childPtr in avatar.m_Transform.m_Children)
                    {
                        if (childPtr.TryGet(out var child) && child.m_GameObject.TryGet(out var childGO))
                        {
                            var childName = childGO.Name;
                            foreach (var i in childGO.m_Components)
                            {
                                if (i.TryGet<MonoBehaviour>(out var comp))
                                {
                                    if(comp.Name == "NapLodController")
                                    {
                                        var raw = comp.GetRawData();
                                        string Path = raw != null ? System.Text.Encoding.UTF8.GetString(raw) : string.Empty;
                                        if (string.IsNullOrEmpty(Path))
                                            continue;

                                        int assetIndex = Path.IndexOf("Assets", StringComparison.Ordinal);

                                        string trimmed;
                                        if (assetIndex != -1)
                                        {
                                            trimmed = Path.Substring(assetIndex);
                                        }
                                        else if (Path.Length > 40)
                                        {
                                            trimmed = Path.Substring(40);
                                        }
                                        else
                                        {
                                            Logger.Verbose($"NapLodController path too short ({Path.Length}), skipping");
                                            continue;
                                        }

                                        trimmed = trimmed?.Trim();
                                        if (string.IsNullOrEmpty(trimmed))
                                            continue;

                                        int meshIndex = trimmed.IndexOf(".mesh", StringComparison.OrdinalIgnoreCase);
                                        if (meshIndex <= 0)
                                        {
                                            Logger.Verbose($".mesh not found in '{trimmed}', skipping");
                                            continue;
                                        }

                                        trimmed = trimmed.Substring(0, meshIndex);

                                        int lastSlash = trimmed.LastIndexOf('/');
                                        if (lastSlash >= 0 && lastSlash < trimmed.Length - 1)
                                            trimmed = trimmed.Substring(lastSlash + 1);

                                        trimmed = trimmed.Trim();
                                        if (string.IsNullOrEmpty(trimmed))
                                            continue;


                                        if (separateMeshes.TryGetValue(trimmed, out var meshPPtr))
                                        {
                                            Logger.Verbose($"Trying to attach {trimmed} to {childName}");
                                            if (childGO.m_SkinnedMeshRenderer != null && childGO.m_SkinnedMeshRenderer.m_Mesh.IsNull)
                                            {
                                                Logger.Info($"Attached {trimmed} to {childName}");
                                                childGO.m_SkinnedMeshRenderer.m_Mesh = meshPPtr;
                                            }
                                            else if (childGO.m_MeshFilter != null && childGO.m_MeshFilter.m_Mesh.IsNull)
                                            {
                                                Logger.Info($"Attached {trimmed} to {childName}");
                                                childGO.m_MeshFilter.m_Mesh = meshPPtr;
                                            }
                                        }
                                        else if (separateMeshes.TryGetValue(childName, out meshPPtr))
                                        {
                                            Logger.Verbose($"Trying to attach {childName} to {childName}");
                                            if (childGO.m_SkinnedMeshRenderer != null && childGO.m_SkinnedMeshRenderer.m_Mesh.IsNull)
                                            {
                                                Logger.Info($"Attached {childName} to {childName}");
                                                childGO.m_SkinnedMeshRenderer.m_Mesh = meshPPtr;
                                            }
                                            else if (childGO.m_MeshFilter != null && childGO.m_MeshFilter.m_Mesh.IsNull)
                                            {
                                                Logger.Info($"Attached {childName} to {childName}");
                                                childGO.m_MeshFilter.m_Mesh = meshPPtr;
                                            }
                                        }

                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
