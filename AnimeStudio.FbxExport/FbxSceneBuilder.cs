using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio.FbxExport
{
    // same order of calls as the native exporter (AsFbx*), side effects included, so both write the same objects and connections
    internal sealed class FbxSceneBuilder
    {
        private readonly FbxScene scene;
        private readonly IImported imported;
        private readonly FbxExportOptions options;
        private readonly string exportDirectory;

        private readonly Dictionary<ImportedFrame, FbxNode> frameToNode = new();
        private readonly List<(string Name, FbxMaterial Material)> createdMaterials = new();
        private readonly Dictionary<string, FbxTexture> createdTextures = new();
        private readonly Dictionary<FbxNode, DMat> restPoses = new();
        private readonly HashSet<string> textureFiles = new(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> framePaths;

        public FbxSceneBuilder(FbxScene scene, IImported imported, FbxExportOptions options, string exportDirectory)
        {
            this.scene = scene;
            this.imported = imported;
            this.options = options;
            this.exportDirectory = exportDirectory;
        }

        public void Build()
        {
            scene.BindPose = scene.Create(new FbxPose { Name = "BindPose" });

            if (!options.ExportAllNodes)
            {
                var paths = SearchHierarchy();
                if (paths != null && paths.Count > 0)
                    framePaths = paths;
            }

            var meshFrames = new List<ImportedFrame>();
            ExportFrames(meshFrames);

            if (imported.MeshList != null)
            {
                SetJointsFromImportedMeshes();
                foreach (var meshFrame in meshFrames)
                    ExportMesh(frameToNode[meshFrame], ImportedHelpers.FindMesh(meshFrame.Path, imported.MeshList));
                if (restPoses.Keys.Any(x => x.IsFlat))
                    UseBindPose();
            }
            else
            {
                SetJointsNode(null, true);
            }

            if (options.ExportBlendShape)
                ExportMorphs();
            if (options.ExportAnimations)
                ExportAnimations();

            foreach (var texture in createdTextures.Values)
            {
                texture.Video = scene.Create(new FbxVideo { Name = texture.Name, FileName = texture.FileName });
                FbxScene.Connect(texture.Video, texture);
            }
        }


        private void ExportFrames(List<ImportedFrame> meshFrames)
        {
            var nodeStack = new Stack<FbxNode>();
            var frameStack = new Stack<ImportedFrame>();
            nodeStack.Push(scene.Root);
            frameStack.Push(imported.RootFrame);

            while (nodeStack.Count > 0)
            {
                var parent = nodeStack.Pop();
                var frame = frameStack.Pop();
                var node = ExportSingleFrame(parent, frame);

                if (imported.MeshList != null && ImportedHelpers.FindMesh(frame.Path, imported.MeshList) != null)
                    meshFrames.Add(frame);
                frameToNode.Add(frame, node);

                for (var i = frame.Count - 1; i >= 0; i--)
                {
                    nodeStack.Push(node);
                    frameStack.Push(frame[i]);
                }
            }
        }

        private FbxNode ExportSingleFrame(FbxNode parent, ImportedFrame frame)
        {
            if (framePaths != null && !framePaths.Contains(frame.Path))
                return null;

            var euler = FbxMath.QuaternionToEuler(frame.LocalRotation);
            var node = scene.Create(new FbxNode
            {
                Name = frame.Name,
                Scaling = new DVec3(frame.LocalScale.X, frame.LocalScale.Y, frame.LocalScale.Z),
                Rotation = new DVec3(euler.X, euler.Y, euler.Z),
                Translation = new DVec3(frame.LocalPosition.X, frame.LocalPosition.Y, frame.LocalPosition.Z),
            });
            // setting -0 over 0 changes nothing
            if (node.Scaling == DVec3.One)
                node.Scaling = DVec3.One;
            if (node.Rotation == DVec3.Zero)
                node.Rotation = DVec3.Zero;
            if (node.Translation == DVec3.Zero)
                node.Translation = DVec3.Zero;
            node.PreferedAngle = node.Rotation;
            node.Parent = parent == scene.Root ? null : parent;
            parent.Children.Add(node);
            FbxScene.Connect(node, parent);
            scene.BindPose.Nodes.Add((node, node.EvaluateGlobalTransform()));
            return node;
        }

        private static void SetNodeAttribute(FbxNode node, FbxObject attribute)
        {
            if (node.Attribute != null)
            {
                FbxScene.Disconnect(node.Attribute, node);
                if (node.Attribute is FbxNodeAttribute old)
                    old.Owner = null;
            }
            node.Attribute = attribute;
            if (attribute is FbxNodeAttribute a)
                a.Owner = node;
            FbxScene.Connect(attribute, node);
        }

        // without it programs start from the current pose, and nothing comes out of a skeleton without size
        private void UseBindPose()
        {
            scene.BindPose.IsBind = true;
            for (var i = 0; i < scene.BindPose.Nodes.Count; i++)
            {
                var node = scene.BindPose.Nodes[i].Item1;
                scene.BindPose.Nodes[i] = (node, restPoses.TryGetValue(node, out var rest) ? rest : node.EvaluateBindTransform());
            }
        }

        private static FbxNode FindSkeleton(FbxNode bone)
        {
            var skeleton = bone.Parent;
            for (var node = bone.Parent; node != null; node = node.Parent)
            {
                if (node.Attribute is FbxSkeletonAttribute)
                    skeleton = node.Parent;
            }
            return skeleton;
        }

        private void SetJointsFromImportedMeshes()
        {
            if (!options.ExportSkins)
                return;
            SetJointsNode(ImportedHelpers.FindBonePaths(imported.MeshList), options.CastToBone);
        }

        private void SetJointsNode(HashSet<string> bonePaths, bool castToBone)
        {
            var frameStack = new Stack<ImportedFrame>();
            frameStack.Push(imported.RootFrame);
            while (frameStack.Count > 0)
            {
                var frame = frameStack.Pop();
                if (frameToNode.TryGetValue(frame, out var node) && node != null)
                {
                    if (castToBone)
                    {
                        SetNodeAttribute(node, scene.Create(new FbxSkeletonAttribute { Size = options.BoneSize }));
                    }
                    else if (bonePaths.Contains(frame.Path))
                    {
                        SetNodeAttribute(node, scene.Create(new FbxSkeletonAttribute { Size = options.BoneSize }));
                        SetNodeAttribute(node.Parent ?? scene.Root, scene.Create(new FbxSkeletonAttribute { Size = options.BoneSize }));
                    }
                    else
                    {
                        SetNodeAttribute(node, scene.Create(new FbxNullAttribute { LookNone = node.Children.Count > 0 }));
                    }
                }
                for (var i = frame.Count - 1; i >= 0; i--)
                    frameStack.Push(frame[i]);
            }
            if (castToBone)
                return;
            ImportedHelpers.FindSkeletons(imported.RootFrame, bonePaths, out var bones, out var scaledHolders);
            foreach (var frame in bones)
            {
                if (frameToNode[frame] is { } node && !bonePaths.Contains(frame.Path))
                    SetNodeAttribute(node, scene.Create(new FbxSkeletonAttribute { Size = options.BoneSize }));
            }
            foreach (var frame in scaledHolders)
            {
                if (frameToNode[frame] is { } node)
                    SetNodeAttribute(node, scene.Create(new FbxNullAttribute { LookNone = true }));
            }
        }


        private void ExportMesh(FbxNode frameNode, ImportedMesh importedMesh)
        {
            var boneList = importedMesh.BoneList;
            var hasBones = options.ExportSkins && boneList?.Count > 0;
            var totalBoneCount = hasBones ? boneList.Count : 0;

            FbxCluster[] clusters = null;
            if (hasBones)
            {
                clusters = new FbxCluster[totalBoneCount];
                for (var i = 0; i < totalBoneCount; i++)
                {
                    var bone = boneList[i];
                    if (bone.Path == null)
                        continue;
                    var frame = imported.RootFrame.FindFrameByPath(bone.Path);
                    var boneNode = frame != null ? frameToNode[frame] : null;
                    if (boneNode == null)
                        continue;
                    var cluster = scene.Create(new FbxCluster { Name = boneNode.Name + "Cluster", Link = boneNode });
                    FbxScene.Connect(boneNode, cluster);
                    clusters[i] = cluster;
                }
            }

            var mesh = scene.Create(new FbxMesh { Name = frameNode.Name });
            SetNodeAttribute(frameNode, mesh);
            var vertexCount = importedMesh.VertexList.Count;
            mesh.ControlPoints = new double[vertexCount * 3];

            if (importedMesh.hasNormal)
                mesh.Normals = new List<double>(vertexCount * 4);
            for (var i = 0; i < importedMesh.hasUV.Length; i++)
            {
                if (!importedMesh.hasUV[i])
                    continue;
                var type = importedMesh.uvType[i];
                if (type < 0 || type > 7)
                    type = 0;
                var layer = mesh.UVs.Count(u => u.TextureType == type);
                mesh.UVs.Add(new FbxUVElement { Name = "UV" + i, TextureType = type, Layer = layer });
            }
            if (importedMesh.hasTangent)
                mesh.Tangents = new List<double>(vertexCount * 4);
            if (importedMesh.hasColor)
                mesh.Colors = new List<double>(vertexCount * 4);
            mesh.HasMaterialElement = true;

            foreach (var submesh in importedMesh.SubmeshList)
            {
                var materialIndex = 0;
                var mat = ImportedHelpers.FindMaterial(submesh.Material, imported.MaterialList);
                if (mat != null)
                {
                    var found = createdMaterials.FindIndex(m => m.Name == mat.Name);
                    FbxMaterial material;
                    if (found >= 0)
                    {
                        material = createdMaterials[found].Material;
                    }
                    else
                    {
                        material = scene.Create(new FbxMaterial
                        {
                            Name = mat.Name,
                            Diffuse = new DVec3(mat.Diffuse.R, mat.Diffuse.G, mat.Diffuse.B),
                            Ambient = new DVec3(mat.Ambient.R, mat.Ambient.G, mat.Ambient.B),
                            Emissive = new DVec3(mat.Emissive.R, mat.Emissive.G, mat.Emissive.B),
                            Specular = new DVec3(mat.Specular.R, mat.Specular.G, mat.Specular.B),
                            Reflection = new DVec3(mat.Reflection.R, mat.Reflection.G, mat.Reflection.B),
                            Shininess = mat.Shininess,
                            TransparencyFactor = mat.Transparency,
                        });
                        createdMaterials.Add((mat.Name, material));
                    }

                    materialIndex = frameNode.Materials.IndexOf(material);
                    if (materialIndex < 0)
                    {
                        frameNode.Materials.Add(material);
                        FbxScene.Connect(material, frameNode);
                        materialIndex = frameNode.Materials.Count - 1;
                    }

                    foreach (var texture in mat.Textures)
                    {
                        var tex = ExportTexture(ImportedHelpers.FindTexture(texture.Name, imported.TextureList));
                        if (tex == null || texture.Dest < 0 || texture.Dest > 3)
                            continue;
                        tex.TranslationU = texture.Offset.X;
                        tex.TranslationV = texture.Offset.Y;
                        tex.ScaleU = texture.Scale.X;
                        tex.ScaleV = texture.Scale.Y;
                        var property = texture.Dest switch
                        {
                            0 => "DiffuseColor",
                            1 => "NormalMap",
                            2 => "SpecularColor",
                            _ => "Bump",
                        };
                        if (!material.Incoming.Any(c => c.Source == tex && c.Property == property))
                            FbxScene.Connect(tex, material, property, FbxMaterial.PropertyOrder(property));
                        frameNode.TextureShading = true;
                    }
                }

                foreach (var face in submesh.FaceList)
                {
                    mesh.PolygonVertexIndex.Add(face.VertexIndices[0] + submesh.BaseVertex);
                    mesh.PolygonVertexIndex.Add(face.VertexIndices[1] + submesh.BaseVertex);
                    mesh.PolygonVertexIndex.Add(~(face.VertexIndices[2] + submesh.BaseVertex));
                    mesh.PolygonMaterials.Add(materialIndex);
                }
            }

            for (var j = 0; j < vertexCount; j++)
            {
                var v = importedMesh.VertexList[j];
                mesh.ControlPoints[j * 3] = v.Vertex.X;
                mesh.ControlPoints[j * 3 + 1] = v.Vertex.Y;
                mesh.ControlPoints[j * 3 + 2] = v.Vertex.Z;
                if (importedMesh.hasNormal)
                    mesh.Normals.AddRange(new double[] { v.Normal.X, v.Normal.Y, v.Normal.Z, 0 });
                var uvIndex = 0;
                for (var i = 0; i < importedMesh.hasUV.Length; i++)
                {
                    if (!importedMesh.hasUV[i])
                        continue;
                    mesh.UVs[uvIndex].Values.Add(v.UV[i][0]);
                    mesh.UVs[uvIndex].Values.Add(v.UV[i][1]);
                    uvIndex++;
                }
                if (importedMesh.hasTangent)
                    mesh.Tangents.AddRange(new double[] { v.Tangent.X, v.Tangent.Y, v.Tangent.Z, v.Tangent.W });
                if (importedMesh.hasColor)
                    mesh.Colors.AddRange(new double[] { v.Color.R, v.Color.G, v.Color.B, v.Color.A });
                if (hasBones && v.BoneIndices != null)
                {
                    for (var k = 0; k < 4; k++)
                    {
                        var bone = v.BoneIndices[k];
                        if (bone < totalBoneCount && v.Weights[k] > 0 && clusters[bone] != null)
                        {
                            clusters[bone].Indexes.Add(j);
                            clusters[bone].Weights.Add(v.Weights[k]);
                        }
                    }
                }
            }

            if (hasBones)
            {
                var skin = scene.Create(new FbxSkin());
                var bones = new DMat[totalBoneCount];
                for (var j = 0; j < totalBoneCount; j++)
                {
                    var m = boneList[j].Matrix;
                    bones[j] = new DMat();
                    for (var r = 0; r < 4; r++)
                        for (var c = 0; c < 4; c++)
                            bones[j].M[r, c] = m[r, c];
                }
                // programs have a single rest pose per bone, it comes from where the skeleton is
                var bound = Enumerable.Range(0, totalBoneCount).Where(j => clusters[j] != null).ToList();
                var first = bound.FindIndex(j => restPoses.ContainsKey(clusters[j].Link));
                if (first < 0 && bound.Count > 0)
                    first = bound.IndexOf(bound.MinBy(j => clusters[j].Link.Depth));
                var meshMatrix = first < 0 ? frameNode.EvaluateBindTransform()
                    : bones[bound[first]] * (restPoses.TryGetValue(clusters[bound[first]].Link, out var rest) ? rest : clusters[bound[first]].Link.EvaluateBindTransform());
                for (var j = 0; j < totalBoneCount; j++)
                {
                    var cluster = clusters[j];
                    if (cluster == null)
                        continue;
                    // TransformLink = mesh * bone^-1, Transform = TransformLink^-1 * mesh
                    var link = bones[j].Inverse() * meshMatrix;
                    cluster.TransformLink = link;
                    cluster.Transform = meshMatrix * link.Inverse();
                    cluster.TransformAssociateModel = FindSkeleton(cluster.Link)?.EvaluateBindTransform() ?? DMat.Identity();
                    restPoses.TryAdd(cluster.Link, link);
                    skin.Clusters.Add(cluster);
                    FbxScene.Connect(cluster, skin);
                }
                if (skin.Clusters.Count > 0)
                    FbxScene.Connect(skin, mesh);
            }
        }

        private FbxTexture ExportTexture(ImportedTexture texture)
        {
            if (texture == null)
                return null;
            if (createdTextures.TryGetValue(texture.Name, out var existing))
                return existing;

            var fileName = texture.FileName(textureFiles);
            textureFiles.Add(fileName);
            var tex = scene.Create(new FbxTexture { Name = fileName, FileName = fileName });
            createdTextures.Add(texture.Name, tex);
            File.WriteAllBytes(Path.Combine(exportDirectory, fileName), texture.Data);
            return tex;
        }


        private void ExportMorphs()
        {
            if (imported.MorphList == null)
                return;
            foreach (var morph in imported.MorphList)
            {
                var frame = imported.RootFrame.FindFrameByPath(morph.Path);
                if (frame == null)
                    continue;
                var node = frameToNode[frame];
                var mesh = node?.Mesh;
                if (mesh == null)
                    continue;

                var blendShape = scene.Create(new FbxBlendShape { Name = mesh.Name + "BlendShape" });
                mesh.BlendShapes.Add(blendShape);
                FbxScene.Connect(blendShape, mesh);
                foreach (var channel in morph.Channels)
                {
                    var fbxChannel = scene.Create(new FbxBlendShapeChannel { Name = channel.Name });
                    blendShape.Channels.Add(fbxChannel);
                    FbxScene.Connect(fbxChannel, blendShape);
                    for (var i = 0; i < channel.KeyframeList.Count; i++)
                    {
                        var keyframe = channel.KeyframeList[i];
                        var shape = scene.Create(new FbxShape
                        {
                            Name = i == 0 ? channel.Name : $"{channel.Name}_{i + 1}",
                            BaseMesh = mesh,
                            Points = (double[])mesh.ControlPoints.Clone(),
                        });
                        fbxChannel.Shapes.Add((shape, keyframe.Weight));
                        FbxScene.Connect(shape, fbxChannel);
                        foreach (var vertex in keyframe.VertexList)
                        {
                            var v = vertex.Vertex.Vertex;
                            shape.Points[vertex.Index * 3] = v.X;
                            shape.Points[vertex.Index * 3 + 1] = v.Y;
                            shape.Points[vertex.Index * 3 + 2] = v.Z;
                        }
                        if (keyframe.hasNormals && mesh.Normals != null)
                        {
                            shape.Normals = new double[mesh.ControlPointCount * 3];
                            for (var p = 0; p < mesh.ControlPointCount; p++)
                            {
                                shape.Normals[p * 3] = mesh.Normals[p * 4];
                                shape.Normals[p * 3 + 1] = mesh.Normals[p * 4 + 1];
                                shape.Normals[p * 3 + 2] = mesh.Normals[p * 4 + 2];
                            }
                            foreach (var vertex in keyframe.VertexList)
                            {
                                var n = vertex.Vertex.Normal;
                                shape.Normals[vertex.Index * 3] = n.X;
                                shape.Normals[vertex.Index * 3 + 1] = n.Y;
                                shape.Normals[vertex.Index * 3 + 2] = n.Z;
                            }
                        }
                    }
                }
            }
        }


        private void ExportAnimations()
        {
            var animations = imported.AnimationList;
            if (animations == null || animations.Count == 0)
                return;
            for (var i = 0; i < animations.Count; i++)
            {
                var animation = animations[i];
                var stack = scene.Create(new FbxAnimStack { Name = animation.Name ?? $"Take{i}" });
                var layer = scene.Create(new FbxAnimLayer { Name = "Base Layer" });
                stack.Layer = layer;
                FbxScene.Connect(layer, stack);
                scene.AnimStacks.Add(stack);
                ExportKeyframedAnimation(animation, layer);
            }
        }

        private FbxAnimCurveNode CurveNode(FbxAnimLayer layer, FbxObject owner, string name, string property, int propertyOrder, (string, double)[] channels)
        {
            var node = scene.Create(new FbxAnimCurveNode { Name = name });
            node.Channels.AddRange(channels);
            layer.CurveNodes.Add(node);
            FbxScene.Connect(node, owner, property, propertyOrder);
            FbxScene.Connect(node, layer);
            foreach (var (channel, value) in channels)
            {
                var curve = scene.Create(new FbxAnimCurve { Default = value });
                node.Curves.Add(curve);
                FbxScene.Connect(curve, node, channel, node.Curves.Count);
            }
            return node;
        }

        private void ExportKeyframedAnimation(ImportedKeyframedAnimation animation, FbxAnimLayer layer)
        {
            var curveNodes = new Dictionary<FbxNode, (FbxAnimCurveNode S, FbxAnimCurveNode R, FbxAnimCurveNode T)>();
            var shapeCurveNodes = new Dictionary<FbxBlendShapeChannel, FbxAnimCurveNode>();
            foreach (var track in animation.TrackList)
            {
                if (track.Path == null)
                    continue;
                var frame = imported.RootFrame.FindFrameByPath(track.Path);
                if (frame == null)
                    continue;
                var node = frameToNode[frame];
                if (node == null)
                    continue;

                if (!curveNodes.TryGetValue(node, out var nodes))
                {
                    (string, double)[] Channels(DVec3 v) => new[] { ("d|X", v.X), ("d|Y", v.Y), ("d|Z", v.Z) };
                    nodes = (CurveNode(layer, node, "S", "Lcl Scaling", 2, Channels(node.Scaling)),
                        CurveNode(layer, node, "R", "Lcl Rotation", 1, Channels(node.Rotation)),
                        CurveNode(layer, node, "T", "Lcl Translation", 0, Channels(node.Translation)));
                    curveNodes.Add(node, nodes);
                    node.AnimatedS = node.AnimatedR = node.AnimatedT = true;
                }
                var (s, r, t) = nodes;

                foreach (var key in track.Scalings)
                    SetKeys(s, key.time, key.value.X, key.value.Y, key.value.Z);
                foreach (var key in track.Rotations)
                {
                    var euler = FbxMath.QuaternionToEuler(key.value);
                    SetKeys(r, key.time, euler.X, euler.Y, euler.Z);
                }
                foreach (var key in track.EulerRotations)
                    SetKeys(r, key.time, key.value.X, key.value.Y, key.value.Z);
                foreach (var key in track.Translations)
                    SetKeys(t, key.time, key.value.X, key.value.Y, key.value.Z);

                if (track.EulerRotations.Count == 0 && options.EulerFilter)
                    FbxEulerFilter.Apply(r.Curves[0], r.Curves[1], r.Curves[2], options.FilterPrecision);

                var blendShapeTrack = track.BlendShape;
                if (blendShapeTrack == null)
                    continue;
                var blendShape = node.Mesh?.Incoming.Select(c => c.Source).OfType<FbxBlendShape>().FirstOrDefault();
                if (blendShape == null)
                    continue;
                foreach (var channel in blendShape.Channels)
                {
                    if (channel.Name != blendShapeTrack.ChannelName)
                        continue;
                    if (!shapeCurveNodes.TryGetValue(channel, out var curveNode))
                    {
                        curveNode = scene.Version is >= 7000 and < 7200
                            ? CurveNode(layer, node.Mesh, channel.Name, channel.Name, 0, new[] { ("d|" + channel.Name, 0.0) })
                            : CurveNode(layer, channel, "DeformPercent", "DeformPercent", 0, new[] { ("d|DeformPercent", 0.0) });
                        shapeCurveNodes.Add(channel, curveNode);
                    }
                    channel.Animated = true;
                    foreach (var key in blendShapeTrack.Keyframes)
                        curveNode.Curves[0].SetKey(FbxMath.SecondsToTicks(key.time), key.value);
                }
            }
        }

        private static void SetKeys(FbxAnimCurveNode node, float time, float x, float y, float z)
        {
            var ticks = FbxMath.SecondsToTicks(time);
            node.Curves[0].SetKey(ticks, x);
            node.Curves[1].SetKey(ticks, y);
            node.Curves[2].SetKey(ticks, z);
        }

        // without "export all nodes": meshes with their parents, and the bones they use with theirs
        private HashSet<string> SearchHierarchy()
        {
            if (imported.MeshList == null || imported.MeshList.Count == 0)
                return null;
            var exportFrames = new HashSet<string>();
            var frameStack = new Stack<ImportedFrame>();
            frameStack.Push(imported.RootFrame);
            while (frameStack.Count > 0)
            {
                var frame = frameStack.Pop();
                var mesh = ImportedHelpers.FindMesh(frame.Path, imported.MeshList);
                if (mesh != null)
                {
                    for (var parent = frame; parent != null; parent = parent.Parent)
                        exportFrames.Add(parent.Path);
                    if (mesh.BoneList != null)
                    {
                        foreach (var bone in mesh.BoneList)
                        {
                            if (exportFrames.Contains(bone.Path))
                                continue;
                            for (var parent = imported.RootFrame.FindFrameByPath(bone.Path); parent != null; parent = parent.Parent)
                                exportFrames.Add(parent.Path);
                        }
                    }
                }
                for (var i = frame.Count - 1; i >= 0; i--)
                    frameStack.Push(frame[i]);
            }
            return exportFrames;
        }
    }
}
