using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public class ModelConverter : IImported
    {
        public ImportedFrame RootFrame { get; protected set; }
        public List<ImportedMesh> MeshList { get; protected set; } = new List<ImportedMesh>();
        public List<ImportedMaterial> MaterialList { get; protected set; } = new List<ImportedMaterial>();
        public List<ImportedTexture> TextureList { get; protected set; } = new List<ImportedTexture>();
        public List<ImportedKeyframedAnimation> AnimationList { get; protected set; } = new List<ImportedKeyframedAnimation>();
        public List<ImportedMorph> MorphList { get; protected set; } = new List<ImportedMorph>();

        private Options options;
        private Avatar avatar;
        private HashSet<AnimationClip> animationClipHashSet = new HashSet<AnimationClip>();
        private Dictionary<AnimationClip, string> boundAnimationPathDic = new Dictionary<AnimationClip, string>();
        private Dictionary<uint, string> bonePathHash = new Dictionary<uint, string>();
        private Dictionary<Texture2D, string> textureNameDictionary = new Dictionary<Texture2D, string>();
        private Dictionary<Material, ImportedMaterial> materialDictionary = new Dictionary<Material, ImportedMaterial>();
        private Dictionary<(ImportedFrame Parent, string Name), int> siblingNames = new Dictionary<(ImportedFrame, string), int>();
        private Dictionary<Transform, ImportedFrame> transformDictionary = new Dictionary<Transform, ImportedFrame>();
        // each one only once, the links of damaged files can form a loop
        private readonly Dictionary<Transform, List<Transform>> convertedChildren = new();
        private Dictionary<uint, string> morphChannelNames = new Dictionary<uint, string>();
        private Dictionary<string, List<MorphTarget>> morphTargets = new Dictionary<string, List<MorphTarget>>();
        // animations are relative to this object, unless their own component is known
        private string animatedPath;

        public ModelConverter(GameObject m_GameObject, Options options, AnimationClip[] animationList = null)
        {
            this.options = options;

            if (m_GameObject.m_Animator != null)
            {
                InitWithAnimator(m_GameObject.m_Animator);
                if (animationList == null && this.options.collectAnimations)
                {
                    CollectAnimationClip(m_GameObject.m_Animator);
                }
            }
            else
            {
                InitWithGameObject(m_GameObject);
            }
            if (animationList != null)
            {
                foreach (var animationClip in animationList)
                {
                    animationClipHashSet.Add(animationClip);
                }
            }
            SeparateMeshesFromBones();
            ConvertAnimations();
        }

        public ModelConverter(string rootName, List<GameObject> m_GameObjects, Options options, AnimationClip[] animationList = null)
        {
            this.options = options;

            RootFrame = CreateFrame(rootName, Vector3.Zero, new Quaternion(0, 0, 0, 1), Vector3.One);
            var transforms = m_GameObjects.Select(x => x.m_Transform).ToHashSet();
            transforms.RemoveWhere(x => HasParentIn(x, transforms));
            foreach (var m_Transform in transforms)
            {
                ConvertTransforms(m_Transform, RootFrame);
                CreateBonePathHash(m_Transform);
            }
            foreach (var m_Transform in transforms)
            {
                ConvertMeshRenderer(m_Transform);
            }
            if (transforms.Count == 1)
            {
                animatedPath = GetTransformPath(transforms.First());
            }
            if (animationList == null && this.options.collectAnimations)
            {
                foreach (var m_GameObject in m_GameObjects)
                {
                    if (m_GameObject.m_Animator != null)
                        CollectAnimationClip(m_GameObject.m_Animator);
                }
            }
            if (animationList != null)
            {
                foreach (var animationClip in animationList)
                {
                    animationClipHashSet.Add(animationClip);
                }
            }
            SeparateMeshesFromBones();
            ConvertAnimations();
        }

        public ModelConverter(Animator m_Animator, Options options, AnimationClip[] animationList = null)
        {
            this.options = options;

            InitWithAnimator(m_Animator);
            if (animationList == null && this.options.collectAnimations)
            {
                CollectAnimationClip(m_Animator);
            }
            else
            {
                if (animationList != null)
                {
                foreach (var animationClip in animationList)
                {
                    animationClipHashSet.Add(animationClip);
                }
            }
            }
            SeparateMeshesFromBones();
            ConvertAnimations();
        }

        private static bool HasParentIn(Transform transform, HashSet<Transform> transforms)
        {
            return transform.GetFathers().Any(x => x != transform && transforms.Contains(x));
        }

        private void InitWithAnimator(Animator m_Animator)
        {
            if (m_Animator.m_Avatar.TryGet(out var m_Avatar))
                avatar = m_Avatar;

            m_Animator.m_GameObject.TryGet(out var m_GameObject);
            InitWithGameObject(m_GameObject, m_Animator.m_HasTransformHierarchy);
        }

        private void InitWithGameObject(GameObject m_GameObject, bool hasTransformHierarchy = true)
        {
            var m_Transform = m_GameObject.m_Transform ?? throw new InvalidDataException($"{m_GameObject.m_Name} has no Transform");
            if (!hasTransformHierarchy)
            {
                ConvertTransforms(m_Transform, null);
                DeoptimizeTransformHierarchy();
            }
            else
            {
                var frameList = new List<ImportedFrame>();
                foreach (var m_Father in m_Transform.GetFathers())
                {
                    if (transformDictionary.ContainsKey(m_Father))
                        break;
                    frameList.Add(ConvertTransform(m_Father));
                }
                if (frameList.Count > 0)
                {
                    RootFrame = frameList[frameList.Count - 1];
                    for (var i = frameList.Count - 2; i >= 0; i--)
                    {
                        AddFrame(frameList[i + 1], frameList[i]);
                    }
                    ConvertTransforms(m_Transform, frameList[0]);
                }
                else
                {
                    ConvertTransforms(m_Transform, null);
                }

                CreateBonePathHash(m_Transform);
            }

            animatedPath = GetTransformPath(m_Transform);
            ConvertMeshRenderer(m_Transform);
        }

        private void ConvertMeshRenderer(Transform m_Transform)
        {
            m_Transform.m_GameObject.TryGet(out var m_GameObject);

            if (m_GameObject.m_MeshRenderer != null)
            {
                ConvertMeshRenderer(m_GameObject.m_MeshRenderer);
            }

            if (m_GameObject.m_SkinnedMeshRenderer != null)
            {
                ConvertMeshRenderer(m_GameObject.m_SkinnedMeshRenderer);
            }

            if (m_GameObject.m_Animation != null)
            {
                foreach (var animation in m_GameObject.m_Animation.m_Animations)
                {
                    if (animation.TryGet(out var animationClip))
                    {
                        if (!boundAnimationPathDic.ContainsKey(animationClip))
                        {
                            boundAnimationPathDic.Add(animationClip, GetTransformPath(m_Transform));
                        }
                        animationClipHashSet.Add(animationClip);
                    }
                }
            }

            foreach (var child in ConvertedChildren(m_Transform))
                ConvertMeshRenderer(child);
        }

        private void CollectAnimationClip(Animator m_Animator)
        {
            void Add(AnimationClip clip)
            {
                animationClipHashSet.Add(clip);
                if (m_Animator.m_GameObject.TryGet(out var m_GameObject) && GetTransformPath(m_GameObject.m_Transform) is { } path)
                    boundAnimationPathDic.TryAdd(clip, path);
            }

            if (m_Animator.m_Controller.TryGet(out var m_Controller))
            {
                switch (m_Controller)
                {
                    case AnimatorOverrideController m_AnimatorOverrideController:
                        {
                            if (m_AnimatorOverrideController.m_Controller.TryGet<AnimatorController>(out var m_AnimatorController))
                            {
                                foreach (var pptr in m_AnimatorController.m_AnimationClips)
                                {
                                    if (pptr.TryGet(out var m_AnimationClip))
                                    {
                                        Add(m_AnimationClip);
                                    }
                                }
                            }
                            break;
                        }

                    case AnimatorController m_AnimatorController:
                        {
                            foreach (var pptr in m_AnimatorController.m_AnimationClips)
                            {
                                if (pptr.TryGet(out var m_AnimationClip))
                                {
                                    Add(m_AnimationClip);
                                }
                            }
                            break;
                        }
                }
            }
        }

        private ImportedFrame ConvertTransform(Transform trans)
        {
            var frame = new ImportedFrame(trans.m_Children.Count);
            transformDictionary.Add(trans, frame);
            trans.m_GameObject.TryGet(out var m_GameObject);
            frame.Name = m_GameObject.m_Name;
            SetFrame(frame, trans.m_LocalPosition, trans.m_LocalRotation, trans.m_LocalScale);
            return frame;
        }

        private static ImportedFrame CreateFrame(string name, Vector3 t, Quaternion q, Vector3 s)
        {
            var frame = new ImportedFrame();
            frame.Name = name;
            SetFrame(frame, t, q, s);
            return frame;
        }

        private static void SetFrame(ImportedFrame frame, Vector3 t, Quaternion q, Vector3 s)
        {
            frame.LocalPosition = new Vector3(-t.X, t.Y, t.Z);
            frame.LocalRotation = new Quaternion(q.X, -q.Y, -q.Z, q.W);
            frame.LocalScale = s;
        }

        private void ConvertTransforms(Transform trans, ImportedFrame parent)
        {
            var frame = ConvertTransform(trans);
            if (parent == null)
            {
                RootFrame = frame;
            }
            else
            {
                AddFrame(parent, frame);
            }
            foreach (var pptr in trans.m_Children)
            {
                if (!pptr.TryGet(out var child) || transformDictionary.ContainsKey(child))
                    continue;
                ConvertTransforms(child, frame);
                if (!convertedChildren.TryGetValue(trans, out var children))
                    convertedChildren.Add(trans, children = new());
                children.Add(child);
            }
        }

        private List<Transform> ConvertedChildren(Transform transform) => convertedChildren.TryGetValue(transform, out var children) ? children : new();

        // objects are found by path but siblings can have the same name, the first one keeps it like in clips
        private void AddFrame(ImportedFrame parent, ImportedFrame frame)
        {
            var name = frame.Name;
            siblingNames.TryGetValue((parent, name), out var number);
            while (!siblingNames.TryAdd((parent, frame.Name), 1))
                frame.Name = $"{name} ({number++})";
            if (number > 0)
                siblingNames[(parent, name)] = number;
            parent.AddChild(frame);
        }

        private ImportedFrame FindOrAddFrame(Transform transform)
        {
            var missing = new Stack<Transform>();
            ImportedFrame frame = null;
            foreach (var current in transform.GetFathers().Prepend(transform))
            {
                if (transformDictionary.TryGetValue(current, out frame))
                    break;
                missing.Push(current);
            }
            if (frame == null)
                return null;
            while (missing.TryPop(out transform))
            {
                var child = ConvertTransform(transform);
                AddFrame(frame, child);
                AddBonePathHash(transform);
                frame = child;
            }
            return frame;
        }

        private void ConvertMeshRenderer(Renderer meshR)
        {
            var mesh = GetMesh(meshR);
            if (mesh == null)
                return;
            var iMesh = new ImportedMesh();
            meshR.m_GameObject.TryGet(out var m_GameObject2);
            iMesh.Path = GetTransformPath(m_GameObject2.m_Transform);
            iMesh.SubmeshList = new List<ImportedSubmesh>();
            var subHashSet = new HashSet<int>();
            var combine = false;
            Transform batchRoot = null;
            int firstSubMesh = 0;
            if (meshR.m_StaticBatchInfo?.subMeshCount > 0)
            {
                firstSubMesh = meshR.m_StaticBatchInfo.firstSubMesh;
                var finalSubMesh = meshR.m_StaticBatchInfo.firstSubMesh + meshR.m_StaticBatchInfo.subMeshCount;
                for (int i = meshR.m_StaticBatchInfo.firstSubMesh; i < finalSubMesh; i++)
                {
                    subHashSet.Add(i);
                }
                combine = true;
                meshR.m_StaticBatchRoot?.TryGet(out batchRoot);
            }
            else if (meshR.m_SubsetIndices?.Length > 0)
            {
                firstSubMesh = (int)meshR.m_SubsetIndices.Min(x => x);
                foreach (var index in meshR.m_SubsetIndices)
                {
                    subHashSet.Add((int)index);
                }
                combine = true;
            }

            iMesh.hasNormal = mesh.m_Normals?.Length > 0;
            iMesh.hasUV = new bool[8];
            iMesh.uvType = new int[8];
            for (int uv = 0; uv < 8; uv++)
            {
                var (enabled, type) = options.uvs.GetValueOrDefault($"UV{uv}");
                iMesh.hasUV[uv] = enabled && mesh.GetUV(uv)?.Length > 0;
                iMesh.uvType[uv] = type;
            }
            iMesh.hasTangent = mesh.m_Tangents != null && mesh.m_Tangents.Length == mesh.m_VertexCount * 4;
            iMesh.hasColor = mesh.m_Colors?.Length > 0;

            int firstFace = 0;
            for (int i = 0; i < mesh.m_SubMeshes.Count; i++)
            {
                int numFaces = (int)mesh.m_SubMeshes[i].indexCount / 3;
                if (subHashSet.Count > 0 && !subHashSet.Contains(i))
                {
                    firstFace += numFaces;
                    continue;
                }
                var submesh = mesh.m_SubMeshes[i];
                var iSubmesh = new ImportedSubmesh();
                Material mat = null;
                if (i - firstSubMesh < meshR.m_Materials.Count)
                {
                    if (meshR.m_Materials[i - firstSubMesh].TryGet(out var m_Material))
                    {
                        mat = m_Material;
                    }
                }
                ImportedMaterial iMat = ConvertMaterial(mat);
                iSubmesh.Material = iMat.Name;
                iSubmesh.BaseVertex = (int)mesh.m_SubMeshes[i].firstVertex;

                //Face
                iSubmesh.FaceList = new List<ImportedFace>(numFaces);
                var end = firstFace + numFaces;
                for (int f = firstFace; f < end; f++)
                {
                    var face = new ImportedFace();
                    face.VertexIndices = new int[3];
                    face.VertexIndices[0] = (int)(mesh.m_Indices[f * 3 + 2] - submesh.firstVertex);
                    face.VertexIndices[1] = (int)(mesh.m_Indices[f * 3 + 1] - submesh.firstVertex);
                    face.VertexIndices[2] = (int)(mesh.m_Indices[f * 3] - submesh.firstVertex);
                    iSubmesh.FaceList.Add(face);
                }
                firstFace = end;

                iMesh.SubmeshList.Add(iSubmesh);
            }

            combine = combine && meshR is not SkinnedMeshRenderer;
            var batchVertices = combine ? iMesh.SubmeshList.SelectMany(x => x.FaceList.SelectMany(y => y.VertexIndices), (x, i) => i + x.BaseVertex).ToHashSet() : null;

            // Shared vertex list
            iMesh.VertexList = new List<ImportedVertex>((int)mesh.m_VertexCount);
            for (var j = 0; j < mesh.m_VertexCount; j++)
            {
                if (batchVertices?.Contains(j) == false)
                {
                    iMesh.VertexList.Add(null);
                    continue;
                }
                var iVertex = new ImportedVertex();
                //Vertices
                int c = 3;
                if (mesh.m_Vertices.Length == mesh.m_VertexCount * 4)
                {
                    c = 4;
                }
                iVertex.Vertex = new Vector3(-mesh.m_Vertices[j * c], mesh.m_Vertices[j * c + 1], mesh.m_Vertices[j * c + 2]);
                //Normals
                if (iMesh.hasNormal)
                {
                    if (mesh.m_Normals.Length == mesh.m_VertexCount * 3)
                    {
                        c = 3;
                    }
                    else if (mesh.m_Normals.Length == mesh.m_VertexCount * 4)
                    {
                        c = 4;
                    }
                    iVertex.Normal = new Vector3(-mesh.m_Normals[j * c], mesh.m_Normals[j * c + 1], mesh.m_Normals[j * c + 2]);
                }
                //UV
                iVertex.UV = new float[8][];
                for (int uv = 0; uv < 8; uv++)
                {
                    if (iMesh.hasUV[uv])
                    {
                        c = 4;
                        var m_UV = mesh.GetUV(uv);
                        if (m_UV.Length == mesh.m_VertexCount * 2)
                        {
                            c = 2;
                        }
                        else if (m_UV.Length == mesh.m_VertexCount * 3)
                        {
                            c = 3;
                        }
                        iVertex.UV[uv] = new[] { m_UV[j * c], m_UV[j * c + 1] };
                    }
                }
                //Tangent
                if (iMesh.hasTangent)
                {
                    iVertex.Tangent = new Vector4(-mesh.m_Tangents[j * 4], mesh.m_Tangents[j * 4 + 1], mesh.m_Tangents[j * 4 + 2], mesh.m_Tangents[j * 4 + 3]);
                }
                //Colors
                if (iMesh.hasColor)
                {
                    if (mesh.m_Colors.Length == mesh.m_VertexCount * 3)
                    {
                        iVertex.Color = new Color(mesh.m_Colors[j * 3], mesh.m_Colors[j * 3 + 1], mesh.m_Colors[j * 3 + 2], 1.0f);
                    }
                    else
                    {
                        iVertex.Color = new Color(mesh.m_Colors[j * 4], mesh.m_Colors[j * 4 + 1], mesh.m_Colors[j * 4 + 2], mesh.m_Colors[j * 4 + 3]);
                    }
                }
                //BoneInfluence
                if (mesh.m_Skin?.Count > 0)
                {
                    var inf = mesh.m_Skin[j];
                    iVertex.BoneIndices = new int[4];
                    iVertex.Weights = new float[4];
                    for (var k = 0; k < 4; k++)
                    {
                        iVertex.BoneIndices[k] = inf.boneIndex[k];
                        iVertex.Weights[k] = inf.weight[k];
                    }
                }
                iMesh.VertexList.Add(iVertex);
            }

            if (meshR is SkinnedMeshRenderer sMesh)
            {
                //Bone
                /*
                 * 0 - None
                 * 1 - m_Bones
                 * 2 - m_BoneNameHashes
                 */
                var boneType = 0;
                if (sMesh.m_Bones.Count > 0)
                {
                    if (sMesh.m_Bones.Count == mesh.m_BindPose.Length)
                    {
                        var verifiedBoneCount = sMesh.m_Bones.Count(x => x.TryGet(out _));
                        if (verifiedBoneCount > 0)
                        {
                            boneType = 1;
                        }
                        if (verifiedBoneCount != sMesh.m_Bones.Count)
                        {
                            //尝试使用m_BoneNameHashes 4.3 and up
                            if (mesh.m_BindPose.Length > 0 && (mesh.m_BindPose.Length == mesh.m_BoneNameHashes?.Length))
                            {
                                //有效bone数量是否大于SkinnedMeshRenderer
                                var verifiedBoneCount2 = mesh.m_BoneNameHashes.Count(x => FixBonePath(GetPathFromHash(x)) != null);
                                if (verifiedBoneCount2 > verifiedBoneCount)
                                {
                                    boneType = 2;
                                }
                            }
                        }
                    }
                }
                if (boneType == 0)
                {
                    //尝试使用m_BoneNameHashes 4.3 and up
                    if (mesh.m_BindPose.Length > 0 && (mesh.m_BindPose.Length == mesh.m_BoneNameHashes?.Length))
                    {
                        var verifiedBoneCount = mesh.m_BoneNameHashes.Count(x => FixBonePath(GetPathFromHash(x)) != null);
                        if (verifiedBoneCount > 0)
                        {
                            boneType = 2;
                        }
                    }
                }

                if (boneType == 1)
                {
                    var boneCount = sMesh.m_Bones.Count;
                    iMesh.BoneList = new List<ImportedBone>(boneCount);
                    for (int i = 0; i < boneCount; i++)
                    {
                        var bone = new ImportedBone();
                        if (sMesh.m_Bones[i].TryGet(out var m_Transform))
                        {
                            bone.Path = FindOrAddFrame(m_Transform)?.Path;
                        }
                        var convert = Matrix4x4.Scale(new Vector3(-1, 1, 1));
                        bone.Matrix = convert * mesh.m_BindPose[i] * convert;
                        iMesh.BoneList.Add(bone);
                    }
                }
                else if (boneType == 2)
                {
                    var boneCount = mesh.m_BindPose.Length;
                    iMesh.BoneList = new List<ImportedBone>(boneCount);
                    for (int i = 0; i < boneCount; i++)
                    {
                        var bone = new ImportedBone();
                        var boneHash = mesh.m_BoneNameHashes[i];
                        var path = GetPathFromHash(boneHash);
                        bone.Path = FixBonePath(path);
                        var convert = Matrix4x4.Scale(new Vector3(-1, 1, 1));
                        bone.Matrix = convert * mesh.m_BindPose[i] * convert;
                        iMesh.BoneList.Add(bone);
                    }
                }

                //Morphs
                if (mesh.m_Shapes?.channels?.Count > 0)
                {
                    var morph = new ImportedMorph();
                    MorphList.Add(morph);
                    morph.Path = iMesh.Path;
                    morph.Channels = new List<ImportedMorphChannel>(mesh.m_Shapes.channels.Count);
                    for (int i = 0; i < mesh.m_Shapes.channels.Count; i++)
                    {
                        var channel = new ImportedMorphChannel();
                        morph.Channels.Add(channel);
                        var shapeChannel = mesh.m_Shapes.channels[i];

                        var blendShapeName = "blendShape." + shapeChannel.name;
                        var crc = new SevenZip.CRC();
                        var bytes = Encoding.UTF8.GetBytes(blendShapeName);
                        crc.Update(bytes, 0, (uint)bytes.Length);
                        morphChannelNames[crc.GetDigest()] = blendShapeName;

                        morphChannelNames[shapeChannel.nameHash] = shapeChannel.name;

                        channel.Name = shapeChannel.name.Split('.').Last();
                        if (morph.Channels.Exists(x => x != channel && x.Name == channel.Name))
                            channel.Name = shapeChannel.name;
                        channel.KeyframeList = new List<ImportedMorphKeyframe>(shapeChannel.frameCount);
                        var frameEnd = shapeChannel.frameIndex + shapeChannel.frameCount;
                        for (int frameIdx = shapeChannel.frameIndex; frameIdx < frameEnd; frameIdx++)
                        {
                            var keyframe = new ImportedMorphKeyframe();
                            channel.KeyframeList.Add(keyframe);
                            keyframe.Weight = mesh.m_Shapes.fullWeights[frameIdx];
                            var shape = mesh.m_Shapes.shapes[frameIdx];
                            keyframe.hasNormals = shape.hasNormals;
                            keyframe.hasTangents = shape.hasTangents;
                            keyframe.VertexList = new List<ImportedMorphVertex>((int)shape.vertexCount);
                            var vertexEnd = shape.firstVertex + shape.vertexCount;
                            for (int j = (int)shape.firstVertex; j < vertexEnd; j++)
                            {
                                var destVertex = new ImportedMorphVertex();
                                keyframe.VertexList.Add(destVertex);
                                var morphVertex = mesh.m_Shapes.vertices[j];
                                destVertex.Index = morphVertex.index;
                                var sourceVertex = iMesh.VertexList[(int)morphVertex.index];
                                destVertex.Vertex = new ImportedVertex();
                                var morphPos = morphVertex.vertex;
                                destVertex.Vertex.Vertex = sourceVertex.Vertex + new Vector3(-morphPos.X, morphPos.Y, morphPos.Z);
                                if (shape.hasNormals)
                                {
                                    var morphNormal = morphVertex.normal;
                                    destVertex.Vertex.Normal = sourceVertex.Normal + new Vector3(-morphNormal.X, morphNormal.Y, morphNormal.Z);
                                }
                                if (shape.hasTangents)
                                {
                                    var morphTangent = morphVertex.tangent;
                                    destVertex.Vertex.Tangent = sourceVertex.Tangent + new Vector4(-morphTangent.X, morphTangent.Y, morphTangent.Z, 0);
                                }
                            }
                        }

                        var target = new MorphTarget { Path = morph.Path, Names = new List<string> { channel.Name } };
                        if (options.splitInBetweenShapes && channel.KeyframeList.Count > 1)
                            SplitInBetweenShapes(morph, channel, target);
                        if (!morphTargets.TryGetValue(shapeChannel.name, out var targets))
                            morphTargets.Add(shapeChannel.name, targets = new List<MorphTarget>());
                        targets.Add(target);
                    }
                }
            }

            if (combine)
                SplitBatch(iMesh, transformDictionary[m_GameObject2.m_Transform], batchRoot);

            MeshList.Add(iMesh);
        }

        // a node is either a bone or a mesh, an object can be both
        private void SeparateMeshesFromBones()
        {
            var bonePaths = ImportedHelpers.FindBonePaths(MeshList);
            if (bonePaths.Count == 0)
                return;
            ImportedHelpers.FindSkeletons(RootFrame, bonePaths, out var bones, out _);
            var bonesByPath = bones.ToDictionary(x => x.Path);
            foreach (var mesh in MeshList)
            {
                if (mesh.Path == null || !bonesByPath.TryGetValue(mesh.Path, out var bone))
                    continue;
                var frame = CreateFrame(bone.Name + "_Mesh", Vector3.Zero, new Quaternion(0, 0, 0, 1), Vector3.One);
                AddFrame(bone, frame);
                foreach (var morph in MorphList.Where(x => x.Path == mesh.Path))
                    morph.Path = frame.Path;
                foreach (var target in morphTargets.Values.SelectMany(x => x).Where(x => x.Path == mesh.Path))
                    target.Path = frame.Path;
                mesh.Path = frame.Path;
            }
        }

        // a static batch is a mesh for many objects, only the vertices of this one are kept, relative to it
        private void SplitBatch(ImportedMesh iMesh, ImportedFrame frame, Transform batchRoot)
        {
            var vertices = new List<ImportedVertex>();
            var newIndices = new Dictionary<int, int>();
            var toLocal = AffineMatrix.World(frame).Inverse();
            if (batchRoot != null && transformDictionary.TryGetValue(batchRoot, out var rootFrame))
                toLocal = toLocal * AffineMatrix.World(rootFrame);
            foreach (var submesh in iMesh.SubmeshList)
            {
                foreach (var face in submesh.FaceList)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var index = face.VertexIndices[i] + submesh.BaseVertex;
                        if (!newIndices.TryGetValue(index, out var newIndex))
                        {
                            newIndex = vertices.Count;
                            newIndices.Add(index, newIndex);
                            var vertex = iMesh.VertexList[index];
                            vertex.Vertex = toLocal.Point(vertex.Vertex);
                            vertex.Normal = toLocal.Normal(vertex.Normal);
                            if (iMesh.hasTangent)
                            {
                                var tangent = toLocal.Direction(vertex.Tangent);
                                vertex.Tangent = new Vector4(tangent.X, tangent.Y, tangent.Z, toLocal.IsMirrored ? -vertex.Tangent.W : vertex.Tangent.W);
                            }
                            vertices.Add(vertex);
                        }
                        face.VertexIndices[i] = newIndex;
                    }
                    // unity turned the faces of mirrored objects
                    if (toLocal.IsMirrored)
                        (face.VertexIndices[0], face.VertexIndices[2]) = (face.VertexIndices[2], face.VertexIndices[0]);
                }
                submesh.BaseVertex = 0;
            }
            iMesh.VertexList = vertices;
        }

        private static Mesh GetMesh(Renderer meshR)
        {
            if (meshR is SkinnedMeshRenderer sMesh)
            {
                if (sMesh.m_Mesh.TryGet(out var m_Mesh))
                {
                    return m_Mesh;
                }
            }
            else
            {
                meshR.m_GameObject.TryGet(out var m_GameObject);
                if (m_GameObject.m_MeshFilter != null)
                {
                    if (m_GameObject.m_MeshFilter.m_Mesh.TryGet(out var m_Mesh))
                    {
                        return m_Mesh;
                    }
                }
            }

            return null;
        }

        private string GetTransformPath(Transform transform)
        {
            if (transformDictionary.TryGetValue(transform, out var frame))
            {
                return frame.Path;
            }
            return null;
        }

        private string FixBonePath(string path)
        {
            var frame = RootFrame.FindFrameByPath(path);
            return frame?.Path;
        }

        private static string GetTransformPathByFather(Transform transform)
        {
            return string.Join("/", transform.GetFathers().Reverse().Append(transform).Select(x => x.m_GameObject.TryGet(out var m_GameObject) ? m_GameObject.m_Name : string.Empty));
        }

        private ImportedMaterial ConvertMaterial(Material mat)
        {
            ImportedMaterial iMat;
            if (mat != null)
            {
                if (options.exportMaterials)
                {
                    options.materials.Add(mat);
                }
                if (materialDictionary.TryGetValue(mat, out iMat))
                {
                    return iMat;
                }
                iMat = new ImportedMaterial();
                materialDictionary.Add(mat, iMat);
                iMat.Name = mat.m_Name;
                for (int i = 1; ImportedHelpers.FindMaterial(iMat.Name, MaterialList) != null; i++)
                {
                    iMat.Name = $"{mat.m_Name} ({i})";
                }
                //default values
                iMat.Diffuse = new Color(0.8f, 0.8f, 0.8f, 1);
                iMat.Ambient = new Color(0.2f, 0.2f, 0.2f, 1);
                iMat.Emissive = new Color(0, 0, 0, 1);
                iMat.Specular = new Color(0.2f, 0.2f, 0.2f, 1);
                iMat.Reflection = new Color(0, 0, 0, 1);
                iMat.Shininess = 20f;
                iMat.Transparency = 0f;
                foreach (var col in mat.m_SavedProperties.m_Colors)
                {
                    switch (col.Key)
                    {
                        case "_Color":
                            iMat.Diffuse = col.Value;
                            break;
                        case "_SColor":
                            iMat.Ambient = col.Value;
                            break;
                        case "_EmissionColor":
                            iMat.Emissive = col.Value;
                            break;
                        case "_SpecularColor":
                            iMat.Specular = col.Value;
                            break;
                        case "_ReflectColor":
                            iMat.Reflection = col.Value;
                            break;
                    }
                }

                foreach (var flt in mat.m_SavedProperties.m_Floats)
                {
                    switch (flt.Key)
                    {
                        case "_Shininess":
                            iMat.Shininess = flt.Value;
                            break;
                        case "_Transparency":
                            iMat.Transparency = flt.Value;
                            break;
                    }
                }

                //textures
                iMat.Textures = new List<ImportedMaterialTexture>();
                foreach (var texEnv in mat.m_SavedProperties.m_TexEnvs)
                {
                    if (!texEnv.Value.m_Texture.TryGet<Texture2D>(out var m_Texture2D)) //TODO other Texture
                    {
                        continue;
                    }

                    var texture = new ImportedMaterialTexture();
                    iMat.Textures.Add(texture);

                    int dest = -1;
                    if (options.texs.TryGetValue(texEnv.Key, out var target))
                        dest = target;
                    else if (texEnv.Key == "_MainTex")
                        dest = 0;
                    else if (texEnv.Key == "_BumpMap")
                        dest = 3;
                    else if (texEnv.Key.Contains("Specular"))
                        dest = 2;
                    else if (texEnv.Key.Contains("Normal"))
                        dest = 1;

                    texture.Dest = dest;

                    var ext = $".{options.imageFormat.ToString().ToLower()}";
                    if (textureNameDictionary.TryGetValue(m_Texture2D, out var textureName))
                    {
                        texture.Name = textureName;
                    }
                    else if (ImportedHelpers.FindTexture(m_Texture2D.m_Name + ext, TextureList) != null) //已有相同名字的图片
                    {
                        for (int i = 1; ; i++)
                        {
                            var name = m_Texture2D.m_Name + $" ({i}){ext}";
                            if (ImportedHelpers.FindTexture(name, TextureList) == null)
                            {
                                texture.Name = name;
                                textureNameDictionary.Add(m_Texture2D, name);
                                break;
                            }
                        }
                    }
                    else
                    {
                        texture.Name = m_Texture2D.m_Name + ext;
                        textureNameDictionary.Add(m_Texture2D, texture.Name);
                    }

                    texture.Offset = texEnv.Value.m_Offset;
                    texture.Scale = texEnv.Value.m_Scale;
                    ConvertTexture2D(m_Texture2D, texture.Name);
                }

                MaterialList.Add(iMat);
            }
            else
            {
                iMat = new ImportedMaterial();
            }
            return iMat;
        }

        private void ConvertTexture2D(Texture2D m_Texture2D, string name)
        {
            var iTex = ImportedHelpers.FindTexture(name, TextureList);
            if (iTex != null)
            {
                return;
            }

            var stream = m_Texture2D.ConvertToStream(options.imageFormat, true);
            if (stream != null)
            {
                using (stream)
                {
                    iTex = new ImportedTexture(stream, name);
                    TextureList.Add(iTex);
                }
            }
        }

        private void ConvertAnimations()
        {
            foreach (var animationClip in animationClipHashSet)
            {
                var iAnim = new ImportedKeyframedAnimation();
                var name = animationClip.m_Name;
                if (AnimationList.Exists(x => x.Name == name))
                {
                    for (int i = 1; ; i++)
                    {
                        var fixName = name + $"_{i}";
                        if (!AnimationList.Exists(x => x.Name == fixName))
                        {
                            name = fixName;
                            break;
                        }
                    }
                }
                iAnim.Name = name;
                iAnim.SampleRate = animationClip.m_SampleRate;
                iAnim.TrackList = new List<ImportedAnimationKeyframedTrack>();
                AnimationList.Add(iAnim);
                if (animationClip.m_Legacy)
                    ConvertLegacyClip(animationClip, iAnim);
                else
                    ConvertMuscleClip(animationClip, iAnim);
                iAnim.TrackList.RemoveAll(x => x.Path == null);
                foreach (var track in iAnim.TrackList)
                {
                    RemoveStillKeys(track.Translations);
                    RemoveStillKeys(track.Rotations);
                    RemoveStillKeys(track.Scalings);
                    if (track.BlendShape != null)
                        RemoveStillKeys(track.BlendShape.Keyframes);
                }
            }
        }

        private static void RemoveStillKeys<T>(List<ImportedKeyframe<T>> keys) where T : IEquatable<T>
        {
            if (keys.Count > 2 && keys.TrueForAll(x => x.value.Equals(keys[0].value)))
                keys.RemoveRange(1, keys.Count - 2);
        }

        private void ConvertLegacyClip(AnimationClip animationClip, ImportedKeyframedAnimation iAnim)
        {
            foreach (var m_CompressedRotationCurve in animationClip.m_CompressedRotationCurves)
            {
                var track = iAnim.FindTrack(FindAnimatedPath(animationClip, m_CompressedRotationCurve.m_Path));

                var numKeys = m_CompressedRotationCurve.m_Times.m_NumItems;
                var data = m_CompressedRotationCurve.m_Times.UnpackInts();
                var times = new float[numKeys];
                int t = 0;
                for (int i = 0; i < numKeys; i++)
                {
                    t += data[i];
                    times[i] = t * 0.01f;
                }
                var quats = m_CompressedRotationCurve.m_Values.UnpackQuats();

                for (int i = 0; i < numKeys; i++)
                    track.Rotations.Add(new ImportedKeyframe<Quaternion>(times[i], Mirror(quats[i])));
            }
            foreach (var m_RotationCurve in animationClip.m_RotationCurves)
            {
                var track = iAnim.FindTrack(FindAnimatedPath(animationClip, m_RotationCurve.path));
                CurveSampler.Sample(m_RotationCurve.curve.m_Curve, animationClip.m_SampleRate, (time, v) =>
                    track.Rotations.Add(new ImportedKeyframe<Quaternion>(time, Mirror(new Quaternion(v[0], v[1], v[2], v[3])))));
            }
            foreach (var m_PositionCurve in animationClip.m_PositionCurves)
            {
                var track = iAnim.FindTrack(FindAnimatedPath(animationClip, m_PositionCurve.path));
                CurveSampler.Sample(m_PositionCurve.curve.m_Curve, animationClip.m_SampleRate, (time, v) =>
                    track.Translations.Add(new ImportedKeyframe<Vector3>(time, new Vector3(-v[0], v[1], v[2]))));
            }
            foreach (var m_ScaleCurve in animationClip.m_ScaleCurves)
            {
                var track = iAnim.FindTrack(FindAnimatedPath(animationClip, m_ScaleCurve.path));
                CurveSampler.Sample(m_ScaleCurve.curve.m_Curve, animationClip.m_SampleRate, (time, v) =>
                    track.Scalings.Add(new ImportedKeyframe<Vector3>(time, new Vector3(v[0], v[1], v[2]))));
            }
            if (animationClip.m_EulerCurves != null)
            {
                foreach (var m_EulerCurve in animationClip.m_EulerCurves)
                {
                    var track = iAnim.FindTrack(FindAnimatedPath(animationClip, m_EulerCurve.path));
                    CurveSampler.Sample(m_EulerCurve.curve.m_Curve, animationClip.m_SampleRate, (time, v) =>
                        track.Rotations.Add(new ImportedKeyframe<Quaternion>(time, Mirror(EulerToQuaternion(v[0], v[1], v[2])))));
                }
            }
            foreach (var m_FloatCurve in animationClip.m_FloatCurves)
            {
                if (m_FloatCurve.classID != ClassIDType.SkinnedMeshRenderer) //BlendShape
                    continue;
                var add = CreateBlendShapeTarget(iAnim, FindAnimatedPath(animationClip, m_FloatCurve.path), m_FloatCurve.attribute);
                if (add != null)
                    CurveSampler.Sample(m_FloatCurve.curve.m_Curve, animationClip.m_SampleRate, add);
            }
        }

        private void ConvertMuscleClip(AnimationClip animationClip, ImportedKeyframedAnimation iAnim)
        {
            var m_Clip = animationClip.m_MuscleClip.m_Clip;
            var bindings = animationClip.m_ClipBindingConstant ?? m_Clip.ConvertValueArrayToGenericBinding();
            var targets = new Dictionary<int, CurveTarget>();
            var m_ACLClip = m_Clip.m_ACLClip;
            var m_DenseClip = m_Clip.m_DenseClip;
            var streamCount = (int)m_Clip.m_StreamedClip.curveCount;
            var denseCount = (int)m_DenseClip.m_CurveCount;
            var aclCount = (int)m_ACLClip.CurveCount;
            var aclLast = options.game.Hooks.AclFormat == AclFormat.StarRail;

            void AddKeys(int firstCurve, int count, float time, float[] values, int offset)
            {
                for (int i = 0; i < count;)
                {
                    if (!targets.TryGetValue(firstCurve + i, out var target))
                    {
                        target = CreateTarget(animationClip, iAnim, bindings.FindBinding(firstCurve + i));
                        targets.Add(firstCurve + i, target);
                    }
                    if (i + target.Size <= count)
                        target.Add?.Invoke(time, values.AsSpan(offset + i, target.Size));
                    i += target.Size;
                }
            }

            if (m_ACLClip.IsSet)
            {
                m_ACLClip.Process(options.game, out var values, out var times);
                for (int i = 0; i < times.Length; i++)
                    AddKeys(aclLast ? streamCount + denseCount : 0, aclCount, times[i], values, i * aclCount);
            }
            var firstStreamed = aclLast ? 0 : aclCount;
            if (streamCount > 0)
            {
                CurveSampler.Sample(m_Clip.m_StreamedClip, animationClip.m_SampleRate, animationClip.m_MuscleClip.m_StopTime,
                    (time, values) => AddKeys(firstStreamed, streamCount, time, values, 0));
            }
            m_DenseClip.Process(animationClip.m_MuscleClip.m_StopTime, out var samples, out var sampleTimes);
            for (int i = 0; i < sampleTimes.Length; i++)
                AddKeys(firstStreamed + streamCount, denseCount, sampleTimes[i], samples, i * denseCount);
            if (m_Clip.m_ConstantClip != null)
            {
                var data = m_Clip.m_ConstantClip.data;
                AddKeys(aclCount + streamCount + denseCount, data.Length, 0, data, 0);
                AddKeys(aclCount + streamCount + denseCount, data.Length, animationClip.m_MuscleClip.m_StopTime, data, 0);
            }
        }

        private sealed record CurveTarget(int Size, CurveSampler.AddKey Add);

        private CurveTarget CreateTarget(AnimationClip animationClip, ImportedKeyframedAnimation iAnim, GenericBinding binding)
        {
            if (binding?.typeID == ClassIDType.SkinnedMeshRenderer) //BlendShape
            {
                return new CurveTarget(1, morphChannelNames.TryGetValue(binding.attribute, out var name)
                    ? CreateBlendShapeTarget(iAnim, FindAnimatedPath(animationClip, GetPathFromHash(binding.path)), name) : null);
            }
            if (binding?.typeID != ClassIDType.Transform || binding.attribute is < 1 or > 4)
                return new CurveTarget(1, null);

            var size = binding.attribute == 2 ? 4 : 3;
            var path = FindAnimatedPath(animationClip, GetPathFromHash(binding.path));
            if (path == null)
                return new CurveTarget(size, null);
            var track = iAnim.FindTrack(path);
            return new CurveTarget(size, binding.attribute switch
            {
                1 => (time, v) => track.Translations.Add(new ImportedKeyframe<Vector3>(time, new Vector3(-v[0], v[1], v[2]))),
                2 => (time, v) => track.Rotations.Add(new ImportedKeyframe<Quaternion>(time, Mirror(new Quaternion(v[0], v[1], v[2], v[3])))),
                3 => (time, v) => track.Scalings.Add(new ImportedKeyframe<Vector3>(time, new Vector3(v[0], v[1], v[2]))),
                _ => (time, v) => track.Rotations.Add(new ImportedKeyframe<Quaternion>(time, Mirror(EulerToQuaternion(v[0], v[1], v[2])))),
            });
        }

        private static Quaternion Mirror(Quaternion q)
        {
            var length = (float)Math.Sqrt((double)q.X * q.X + (double)q.Y * q.Y + (double)q.Z * q.Z + (double)q.W * q.W);
            return length > 0 ? new Quaternion(q.X / length, -q.Y / length, -q.Z / length, q.W / length) : new Quaternion(0, 0, 0, 1);
        }

        // degrees, around Z, then X, then Y
        private static Quaternion EulerToQuaternion(float x, float y, float z)
        {
            const double toHalfRadians = Math.PI / 360;
            var (sx, cx) = Math.SinCos(x * toHalfRadians);
            var (sy, cy) = Math.SinCos(y * toHalfRadians);
            var (sz, cz) = Math.SinCos(z * toHalfRadians);
            return new Quaternion(
                (float)(cy * sx * cz + sy * cx * sz),
                (float)(sy * cx * cz - cy * sx * sz),
                (float)(cy * cx * sz - sy * sx * cz),
                (float)(cy * cx * cz + sy * sx * sz));
        }

        // paths start at the object that has the animation, or at any other when nothing is there
        private string FindAnimatedPath(AnimationClip animationClip, string path)
        {
            if (!boundAnimationPathDic.TryGetValue(animationClip, out var basePath))
                basePath = animatedPath;
            if (path.Length == 0)
                return basePath;
            return (basePath != null ? FixBonePath(basePath + "/" + path) : null) ?? FixBonePath(path);
        }

        private CurveSampler.AddKey CreateBlendShapeTarget(ImportedKeyframedAnimation iAnim, string path, string attribute)
        {
            const string prefix = "blendShape.";
            if (attribute.StartsWith(prefix, StringComparison.Ordinal))
                attribute = attribute.Substring(prefix.Length);
            if (!morphTargets.TryGetValue(attribute, out var targets))
                return null;
            var target = targets.Find(x => x.Path == path) ?? targets[0];
            var keys = target.Names.ConvertAll(name =>
            {
                var track = iAnim.FindTrack(target.Path, name);
                track.BlendShape ??= new ImportedBlendShape { ChannelName = name };
                return track.BlendShape.Keyframes;
            });
            return (time, v) =>
            {
                for (int i = 0; i < keys.Count; i++)
                    keys[i].Add(new ImportedKeyframe<float>(time, target.Weights == null ? v[0] : GetInBetweenWeight(target.Weights, i, v[0])));
            };
        }

        private sealed class MorphTarget
        {
            public string Path;
            public List<string> Names;
            public float[] Weights;
        }

        // a shape can go through others on its way, each one gets a channel and the last one keeps the name
        private static void SplitInBetweenShapes(ImportedMorph morph, ImportedMorphChannel channel, MorphTarget target)
        {
            target.Names.Clear();
            target.Weights = channel.KeyframeList.Select(x => x.Weight).ToArray();
            var last = channel.KeyframeList.Count - 1;
            for (int i = 0; i < last; i++)
            {
                var name = FormattableString.Invariant($"{channel.Name}_{channel.KeyframeList[i].Weight:0.#}");
                target.Names.Add(name);
                channel.KeyframeList[i].Weight = 100;
                morph.Channels.Insert(morph.Channels.Count - 1, new ImportedMorphChannel { Name = name, KeyframeList = new List<ImportedMorphKeyframe> { channel.KeyframeList[i] } });
            }
            target.Names.Add(channel.Name);
            channel.KeyframeList[last].Weight = 100;
            channel.KeyframeList.RemoveRange(0, last);
        }

        // at most two shapes at once, the one before the weight goes away while the next one comes
        private static float GetInBetweenWeight(float[] weights, int index, float weight)
        {
            var from = index > 0 ? weights[index - 1] : 0;
            var full = weights[index];
            if (weight <= full || index == weights.Length - 1)
                return weight <= from && index > 0 ? 0 : full > from ? 100 * (weight - from) / (full - from) : weight;
            var next = weights[index + 1];
            return weight >= next ? 0 : 100 * (next - weight) / (next - full);
        }

        private string GetPathFromHash(uint hash)
        {
            if (hash == 0)
            {
                return string.Empty;
            }
            bonePathHash.TryGetValue(hash, out var boneName);
            if (string.IsNullOrEmpty(boneName))
            {
                boneName = avatar?.FindBonePath(hash);
            }
            if (string.IsNullOrEmpty(boneName))
            {
                boneName = "unknown " + hash;
            }
            return boneName;
        }

        private void CreateBonePathHash(Transform m_Transform)
        {
            AddBonePathHash(m_Transform);
            foreach (var child in ConvertedChildren(m_Transform))
                CreateBonePathHash(child);
        }

        private void AddBonePathHash(Transform m_Transform)
        {
            var name = GetTransformPathByFather(m_Transform);
            var crc = new SevenZip.CRC();
            var bytes = Encoding.UTF8.GetBytes(name);
            crc.Update(bytes, 0, (uint)bytes.Length);
            bonePathHash[crc.GetDigest()] = name;
            int index;
            while ((index = name.IndexOf("/", StringComparison.Ordinal)) >= 0)
            {
                name = name.Substring(index + 1);
                crc = new SevenZip.CRC();
                bytes = Encoding.UTF8.GetBytes(name);
                crc.Update(bytes, 0, (uint)bytes.Length);
                bonePathHash[crc.GetDigest()] = name;
            }
        }

        private void DeoptimizeTransformHierarchy()
        {
            if (avatar == null)
                throw new Exception("Transform hierarchy has been optimized, but can't find Avatar to deoptimize.");
            // 1. Figure out the skeletonPaths from the unstripped avatar
            var skeletonPaths = new List<string>();
            foreach (var id in avatar.m_Avatar.m_AvatarSkeleton.m_ID)
            {
                var path = avatar.FindBonePath(id);
                skeletonPaths.Add(path);
            }
            // 2. Restore the original transform hierarchy
            // Prerequisite: skeletonPaths follow pre-order traversal
            for (var i = 1; i < skeletonPaths.Count; i++) // start from 1, skip the root transform because it will always be there.
            {
                var path = skeletonPaths[i];
                var strs = path.Split('/');
                string transformName;
                ImportedFrame parentFrame;
                if (strs.Length == 1)
                {
                    transformName = path;
                    parentFrame = RootFrame;
                }
                else
                {
                    transformName = strs.Last();
                    var parentFramePath = path.Substring(0, path.LastIndexOf('/'));
                    parentFrame = RootFrame.FindRelativeFrameWithPath(parentFramePath);
                }
                var skeletonPose = avatar.m_Avatar.m_DefaultPose;
                var xform = skeletonPose.m_X[i];
                var frame = RootFrame.FindChild(transformName);
                if (frame != null)
                {
                    SetFrame(frame, xform.t, xform.q, xform.s);
                }
                else
                {
                    frame = CreateFrame(transformName, xform.t, xform.q, xform.s);
                }
                parentFrame.AddChild(frame);
            }
        }

        public record Options
        {
            public ImageFormat imageFormat;
            public Game game;
            public bool collectAnimations;
            public bool splitInBetweenShapes;
            public bool exportMaterials;
            public HashSet<Material> materials;
            public Dictionary<string, (bool, int)> uvs;
            public Dictionary<string, int> texs; 
        }
    }
}
