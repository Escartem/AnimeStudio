using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.FbxExport
{
    // FBX 6.1 like the FBX SDK 2020 writes it: objects referenced by names, geometry and attributes inside the models
    internal sealed class Fbx6Document
    {
        private readonly FbxScene scene;
        private readonly Dictionary<FbxObject, string> names = new();
        private readonly List<FbxNode> nodes;

        public Fbx6Document(FbxScene scene)
        {
            this.scene = scene;
            nodes = scene.Objects.OfType<FbxNode>().ToList();
            AssignNames();
        }


        private void AssignNames()
        {
            // nodes and attributes share their names, clusters have their own
            var used = new Dictionary<string, int>(StringComparer.Ordinal);
            string Unique(Dictionary<string, int> set, string name)
            {
                if (set.TryAdd(name, 1))
                    return name;
                while (true)
                {
                    var candidate = $"{name}_ncl1_{set[name]++}";
                    if (set.TryAdd(candidate, 1))
                        return candidate;
                }
            }
            foreach (var node in nodes)
                names[node] = Unique(used, node.Name);
            foreach (var node in nodes.Where(n => n.Attribute != null))
                names[node.Attribute] = Unique(used, node.Name);

            var clusters = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var cluster in scene.Objects.OfType<FbxCluster>())
                names[cluster] = Unique(clusters, cluster.Name);

            var attributes = scene.Objects.OfType<FbxNodeAttribute>().ToList();
            for (var i = 0; i < attributes.Count; i++)
                if (attributes[i].Owner == null)
                    names[attributes[i]] = $"NodeAttribute {i}";

            var skins = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var mesh in scene.Objects.OfType<FbxMesh>())
                foreach (var skin in mesh.Incoming.Select(c => c.Source).OfType<FbxSkin>())
                    names[skin] = Unique(skins, "Skin " + mesh.Name);
        }

        private string NameOf(FbxObject o) => names.TryGetValue(o, out var n) ? n : o.Name;

        private FbxName Ref(FbxObject o) => o switch
        {
            FbxNode node when node == scene.Root => new FbxName("Scene", "Model"),
            FbxNode => new FbxName(NameOf(o), "Model"),
            FbxMesh mesh => new FbxName(NameOf(mesh), "Geometry"),
            FbxCluster => new FbxName(NameOf(o), "SubDeformer"),
            _ => new FbxName(NameOf(o), o.NameClass),
        };

        private static void Properties(FbxRecord parent, IEnumerable<P60> list, Func<P60, P60> change = null)
        {
            var props = parent.Child("Properties60");
            foreach (var p in list)
            {
                var q = change?.Invoke(p) ?? p;
                var r = props.Child("Property", q.Name, q.Type, q.Flags);
                foreach (var v in q.Values)
                    r.Add(v);
            }
        }

        private static void Values<T>(FbxRecord r, IEnumerable<T> values)
        {
            foreach (var v in values)
                r.Add(v);
        }


        public List<FbxRecord> Build()
        {
            var records = new List<FbxRecord>
            {
                HeaderExtension(),
                new FbxRecord("FileId", FbxBinaryWriter.FileId),
                new FbxRecord("CreationTime", FbxBinaryWriter.CreationTime),
                new FbxRecord("Creator", "FBX SDK/FBX Plugins version 2020.3.7 build=0"),
            };
            var document = new FbxRecord("Document");
            document.Child("Name", "");
            records.Add(document);
            records.Add(new FbxRecord("References"));
            records.Add(Definitions());
            records.Add(Objects());
            records.Add(Connections());
            records.Add(Takes());
            records.Add(Version5());
            return records;
        }

        public List<FbxRecord> Summary()
        {
            var summary = new FbxRecord("Summary");
            summary.Child("Version", 101);
            summary.Child("Template", 0);
            summary.Child("PasswordProtection", 0);
            var count = summary.Child("ContentCount");
            count.Child("Version", "100");
            count.Child("Model", nodes.Count);
            foreach (var key in new[] { "Device", "Character", "Actor", "Constraint", "Media" })
                count.Child(key, 0);
            summary.Children.Add(SceneInfo());
            var takes = summary.Child("Takes");
            takes.Child("Version", 101);
            takes.Child("Current", "");
            foreach (var stack in scene.AnimStacks)
            {
                var take = takes.Child("Take", stack.Name);
                var (start, stop) = stack.TimeSpan();
                take.Child("LocalTime", start, stop);
                take.Child("ReferenceTime", start, stop);
            }
            return new List<FbxRecord>
            {
                new FbxRecord("FileId", FbxBinaryWriter.FileId),
                new FbxRecord("CreationTime", FbxBinaryWriter.CreationTime),
                new FbxRecord("Creator", "FBX SDK/FBX Plugins version 2020.3.7 build=0"),
                summary,
            };
        }

        private FbxRecord HeaderExtension()
        {
            var h = new FbxRecord("FBXHeaderExtension");
            h.Child("FBXHeaderVersion", 1003);
            h.Child("FBXVersion", 6100);
            h.Child("EncryptionType", 0);
            var ts = h.Child("CreationTimeStamp");
            ts.Child("Version", 1000);
            ts.Child("Year", scene.CreationTime.Year);
            ts.Child("Month", scene.CreationTime.Month);
            ts.Child("Day", scene.CreationTime.Day);
            ts.Child("Hour", scene.CreationTime.Hour);
            ts.Child("Minute", scene.CreationTime.Minute);
            ts.Child("Second", scene.CreationTime.Second);
            ts.Child("Millisecond", scene.CreationTime.Millisecond);
            h.Child("Creator", "FBX SDK/FBX Plugins version 2020.3.7");
            return h;
        }

        private List<FbxNodeAttribute> LooseAttributes => scene.Objects.OfType<FbxNodeAttribute>().Where(a => a.Owner == null).ToList();
        private List<FbxObject> Deformers => scene.Objects.Where(o => o is FbxSkin).Concat(scene.Objects.Where(o => o is FbxCluster)).ToList();

        private FbxRecord Definitions()
        {
            var types = new List<(string, int)>
            {
                ("Model", nodes.Count),
                ("Material", scene.Objects.OfType<FbxMaterial>().Count()),
                ("Texture", scene.Objects.OfType<FbxTexture>().Count()),
                ("Video", scene.Objects.OfType<FbxVideo>().Count()),
                ("SceneInfo", 1),
                ("GlobalSettings", 1),
                ("Pose", 1),
                ("NodeAttribute", LooseAttributes.Count),
                ("Deformer", Deformers.Count),
            };
            types.RemoveAll(t => t.Item2 == 0);
            var d = new FbxRecord("Definitions");
            d.Child("Version", 100);
            d.Child("Count", types.Sum(t => t.Item2));
            foreach (var (type, count) in types)
                d.Child("ObjectType", type).Child("Count", count);
            return d;
        }


        private FbxRecord Objects()
        {
            var o = new FbxRecord("Objects");
            foreach (var node in nodes)
                o.Children.Add(Model(node));
            foreach (var attribute in LooseAttributes)
                o.Children.Add(LooseAttribute(attribute));
            o.Children.Add(SceneInfo());
            o.Children.Add(Pose());
            // the first material goes last
            var materials = scene.Objects.OfType<FbxMaterial>().ToList();
            foreach (var material in materials.Skip(1).Concat(materials.Take(1)))
                o.Children.Add(Material(material));
            foreach (var deformer in Deformers)
                o.Children.Add(deformer is FbxSkin skin ? Skin(skin) : Cluster((FbxCluster)deformer));
            foreach (var video in scene.Objects.OfType<FbxVideo>())
                o.Children.Add(Video(video));
            foreach (var texture in scene.Objects.OfType<FbxTexture>())
                o.Children.Add(Texture(texture));
            o.Children.Add(GlobalSettings());
            return o;
        }

        private static P60 With(P60 p, params object[] values) => new(p.Name, p.Type, p.Flags, values);

        private FbxRecord Model(FbxNode node)
        {
            var r = new FbxRecord("Model", Ref(node), node.SubType);
            r.Child("Version", 232);
            var mesh = node.Mesh;
            var channels = mesh?.BlendShapes.SelectMany(b => b.Channels).ToList() ?? new List<FbxBlendShapeChannel>();

            var list = new List<P60>(Fbx6Properties.Node);
            switch (node.Attribute)
            {
                case FbxNullAttribute:
                    list.AddRange(Fbx6Properties.NullAttribute);
                    break;
                case FbxSkeletonAttribute:
                    list.AddRange(Fbx6Properties.SkeletonAttribute);
                    break;
                case FbxMesh:
                    list.AddRange(Fbx6Properties.MeshAttribute);
                    list.AddRange(channels.Select(c => new P60(c.Name, "Number", c.Animated ? "A+N" : "AN", 0.0)));
                    break;
            }
            Properties(r, list, p => p.Name switch
            {
                // set as separate doubles: -0 over 0 leaves 0
                "PreferedAngleX" => With(p, node.PreferedAngle.X + 0.0),
                "PreferedAngleY" => With(p, node.PreferedAngle.Y + 0.0),
                "PreferedAngleZ" => With(p, node.PreferedAngle.Z + 0.0),
                "DefaultAttributeIndex" => With(p, node.Attribute != null ? 0 : -1),
                "Lcl Translation" => new P60(p.Name, p.Type, node.AnimatedT ? "A+" : "A", node.Translation.X, node.Translation.Y, node.Translation.Z),
                "Lcl Rotation" => new P60(p.Name, p.Type, node.AnimatedR ? "A+" : "A", node.Rotation.X, node.Rotation.Y, node.Rotation.Z),
                "Lcl Scaling" => new P60(p.Name, p.Type, node.AnimatedS ? "A+" : "A", node.Scaling.X, node.Scaling.Y, node.Scaling.Z),
                "Look" when node.Attribute is FbxNullAttribute n => With(p, n.LookNone ? 0 : 1),
                "Size" when node.Attribute is FbxSkeletonAttribute s => With(p, s.Size),
                _ => p,
            });
            r.Child("MultiLayer", 0);
            r.Child("MultiTake", 0);
            r.Child("Shading", new FbxChar(node.TextureShading ? 'T' : 'Y'));
            r.Child("Culling", "CullingOff");

            switch (node.Attribute)
            {
                case FbxNullAttribute:
                    r.Child("TypeFlags", "Null");
                    r.Child("NodeAttributeName", new FbxName(NameOf(node.Attribute), "NodeAttribute"));
                    break;
                case FbxSkeletonAttribute:
                    r.Child("TypeFlags", "Skeleton");
                    r.Child("NodeAttributeName", new FbxName(NameOf(node.Attribute), "NodeAttribute"));
                    break;
                case FbxMesh:
                    Geometry(r, node, mesh, channels);
                    r.Child("NodeAttributeName", new FbxName(NameOf(mesh), "Geometry"));
                    break;
                default:
                    r.Child("TypeFlags", "Null");
                    break;
            }
            return r;
        }

        private static readonly (string Property, string Element)[] TextureElements =
        {
            ("DiffuseColor", "LayerElementTexture"),
            ("SpecularColor", "LayerElementSpecularTextures"),
            ("NormalMap", "LayerElementNormalMapTextures"),
            ("Bump", "LayerElementBumpTextures"),
        };

        private static FbxTexture TextureOf(FbxMaterial material, string property) =>
            material.Incoming.FirstOrDefault(c => c.Property == property)?.Source as FbxTexture;

        // 6.1 connects them to the model, the elements of the geometry say what they are for
        private static List<FbxTexture> NodeTextures(FbxNode node) => TextureElements
            .SelectMany(t => node.Materials.Select(m => TextureOf(m, t.Property)))
            .Where(t => t != null).Distinct().ToList();

        private void Geometry(FbxRecord r, FbxNode node, FbxMesh mesh, List<FbxBlendShapeChannel> channels)
        {
            Values(r.Child("Vertices"), mesh.ControlPoints.Select(v => v + 0.0));
            Values(r.Child("PolygonVertexIndex"), mesh.PolygonVertexIndex);
            r.Child("GeometryVersion", 124);

            void Element(string record, string name, string data, IEnumerable<double> values)
            {
                var e = r.Child(record, 0);
                e.Child("Version", 101);
                e.Child("Name", name);
                e.Child("MappingInformationType", "ByVertice");
                e.Child("ReferenceInformationType", "Direct");
                Values(e.Child(data), values);
            }
            IEnumerable<double> Xyz(List<double> xyzw) => xyzw.Where((_, i) => i % 4 != 3);

            if (mesh.Normals != null)
                Element("LayerElementNormal", "", "Normals", Xyz(mesh.Normals));
            if (mesh.Tangents != null)
                Element("LayerElementTangent", "", "Tangents", Xyz(mesh.Tangents));
            if (mesh.Colors != null)
                Element("LayerElementColor", "", "Colors", mesh.Colors);
            foreach (var group in mesh.UVs.GroupBy(u => u.Order).OrderBy(g => g.Key))
            {
                var index = 0;
                foreach (var uv in group.OrderBy(u => u.Layer))
                {
                    var e = r.Child(uv.RecordName, index++);
                    e.Child("Version", 101);
                    e.Child("Name", uv.Name);
                    e.Child("MappingInformationType", "ByVertice");
                    e.Child("ReferenceInformationType", "Direct");
                    Values(e.Child("UV"), uv.Values);
                }
            }

            var materialCount = node.Materials.Count;
            if (mesh.HasMaterialElement)
            {
                var e = r.Child("LayerElementMaterial", 0);
                e.Child("Version", 101);
                e.Child("Name", "");
                e.Child("MappingInformationType", "ByPolygon");
                e.Child("ReferenceInformationType", "IndexToDirect");
                Values(e.Child("Materials"), mesh.PolygonMaterials.Select(m => m < materialCount ? m : -1));
            }
            var textures = NodeTextures(node);
            var textureElements = new List<string>();
            foreach (var (property, element) in TextureElements)
            {
                var perMaterial = node.Materials.Select(m => TextureOf(m, property) is { } t ? textures.IndexOf(t) : -1).ToList();
                if (perMaterial.TrueForAll(t => t < 0))
                    continue;
                textureElements.Add(element);
                var e = r.Child(element, 0);
                e.Child("Version", 101);
                e.Child("Name", "");
                e.Child("MappingInformationType", "ByPolygon");
                e.Child("ReferenceInformationType", "IndexToDirect");
                e.Child("BlendMode", "Normal");
                e.Child("TextureAlpha", 1.0);
                Values(e.Child("TextureId"), mesh.PolygonMaterials.Select(m => m >= 0 && m < materialCount ? perMaterial[m] : -1));
            }

            var l = r.Child("Layer", 0);
            l.Child("Version", 100);
            void Ref(string type, int typedIndex)
            {
                var le = l.Child("LayerElement");
                le.Child("Type", type);
                le.Child("TypedIndex", typedIndex);
            }
            if (mesh.Normals != null)
                Ref("LayerElementNormal", 0);
            if (mesh.Tangents != null)
                Ref("LayerElementTangent", 0);
            if (mesh.HasMaterialElement)
                Ref("LayerElementMaterial", 0);
            if (mesh.Colors != null)
                Ref("LayerElementColor", 0);
            foreach (var element in textureElements)
                Ref(element, 0);
            foreach (var layer in mesh.UVs.GroupBy(u => u.Layer).OrderBy(g => g.Key))
            {
                if (layer.Key > 0)
                {
                    l = r.Child("Layer", layer.Key);
                    l.Child("Version", 100);
                }
                foreach (var uv in layer.OrderBy(u => u.Order))
                    Ref(uv.RecordName, layer.Key);
            }

            foreach (var channel in channels.Where(c => c.Shapes.Count > 0))
            {
                var (indexes, vertices, normals) = channel.Shapes[0].Shape.Deltas();
                var shape = r.Child("Shape", channel.Name);
                Values(shape.Child("Indexes"), indexes);
                Values(shape.Child("Vertices"), vertices);
                if (normals != null)
                    Values(shape.Child("Normals"), normals);
            }
        }

        private FbxRecord LooseAttribute(FbxNodeAttribute attribute)
        {
            var r = new FbxRecord("NodeAttribute", new FbxName(NameOf(attribute), "NodeAttribute"), attribute.SubType);
            if (attribute is FbxNullAttribute n)
            {
                Properties(r, Fbx6Properties.NullNodeAttribute, p => p.Name == "Look" ? With(p, n.LookNone ? 0 : 1) : p);
                r.Child("TypeFlags", "Null");
            }
            else
            {
                Properties(r, Fbx6Properties.SkeletonNodeAttribute, p => p.Name == "Size" ? With(p, ((FbxSkeletonAttribute)attribute).Size) : p);
            }
            r.Child("NodeAttributeName", new FbxName(NameOf(attribute), "NodeAttribute"));
            return r;
        }

        private FbxRecord SceneInfo()
        {
            var r = new FbxRecord("SceneInfo", new FbxName("GlobalInfo", "SceneInfo"), "UserData");
            r.Child("Type", "UserData");
            r.Child("Version", 100);
            var meta = r.Child("MetaData");
            meta.Child("Version", 100);
            foreach (var key in new[] { "Title", "Subject", "Author", "Keywords", "Revision", "Comment" })
                meta.Child(key, "");
            Properties(r, Fbx6Properties.SceneInfo, p => p.Name is "DocumentUrl" or "SrcDocumentUrl" ? With(p, scene.FileName) : p);
            return r;
        }

        private FbxRecord Pose()
        {
            var pose = scene.BindPose;
            var r = new FbxRecord("Pose", new FbxName("BindPose", "Pose"), pose.SubType);
            r.Child("Type", pose.SubType);
            r.Child("Version", 100);
            r.Child("Properties60");
            r.Child("NbPoseNodes", pose.Nodes.Count);
            foreach (var (node, matrix) in pose.Nodes)
            {
                var n = r.Child("PoseNode");
                n.Child("Node", Ref(node));
                Values(n.Child("Matrix"), matrix.ToArray());
                n.Child("Local", 0);
            }
            return r;
        }

        private static FbxRecord Material(FbxMaterial m)
        {
            var r = new FbxRecord("Material", new FbxName(m.Name, "Material"), "");
            r.Child("Version", 102);
            r.Child("ShadingModel", "phong");
            r.Child("MultiLayer", 0);
            object[] V(DVec3 v) => new object[] { v.X, v.Y, v.Z };
            Properties(r, Fbx6Properties.Material, p => p.Name switch
            {
                "EmissiveColor" or "Emissive" => With(p, V(m.Emissive)),
                "AmbientColor" or "Ambient" => With(p, V(m.Ambient)),
                "DiffuseColor" or "Diffuse" => With(p, V(m.Diffuse)),
                "SpecularColor" or "Specular" => With(p, V(m.Specular)),
                "ReflectionColor" => With(p, V(m.Reflection)),
                "TransparencyFactor" => With(p, m.TransparencyFactor),
                "ShininessExponent" or "Shininess" => With(p, m.Shininess),
                "Reflectivity" => With(p, m.Reflectivity),
                _ => p,
            });
            return r;
        }

        private FbxRecord Skin(FbxSkin skin)
        {
            var r = new FbxRecord("Deformer", new FbxName(NameOf(skin), "Deformer"), "Skin");
            r.Child("Version", 100);
            r.Child("Properties60");
            r.Child("Link_DeformAcuracy", 50.0);
            return r;
        }

        private FbxRecord Cluster(FbxCluster cluster)
        {
            var r = new FbxRecord("Deformer", Ref(cluster), "Cluster");
            r.Child("Version", 100);
            Properties(r, Fbx6Properties.Cluster);
            r.Child("Mode", "Total1");
            r.Child("UserData", "", "");
            var indexes = r.Child("Indexes");
            var weights = r.Child("Weights");
            Values(indexes, cluster.Indexes);
            Values(weights, cluster.Weights);
            indexes.NeverBlock = weights.NeverBlock = true;
            Values(r.Child("Transform"), cluster.Transform.ToArray());
            Values(r.Child("TransformLink"), cluster.TransformLink.ToArray());
            Values(r.Child("TransformAssociateModel"), cluster.TransformAssociateModel.ToArray());
            return r;
        }

        private static FbxRecord Video(FbxVideo video)
        {
            var r = new FbxRecord("Video", new FbxName(video.Name, "Video"), "Clip");
            r.Child("Type", "Clip");
            Properties(r, Fbx6Properties.Video, p => p.Name is "Path" or "RelPath" ? With(p, video.FileName) : p);
            r.Child("UseMipMap", 0);
            r.Child("Filename", video.FileName);
            r.Child("RelativeFilename", video.FileName);
            return r;
        }

        private static FbxRecord Texture(FbxTexture texture)
        {
            var r = new FbxRecord("Texture", new FbxName(texture.Name, "Texture"), "");
            r.Child("Type", "TextureVideoClip");
            r.Child("Version", 202);
            r.Child("TextureName", new FbxName(texture.Name, "Texture"));
            Properties(r, Fbx6Properties.Texture, p => p.Name switch
            {
                "Translation" => With(p, texture.TranslationU, texture.TranslationV, 0.0),
                "Scaling" => With(p, texture.ScaleU, texture.ScaleV, 1.0),
                _ => p,
            });
            r.Child("Media", new FbxName(texture.Video.Name, "Video"));
            r.Child("FileName", texture.FileName);
            r.Child("RelativeFilename", texture.FileName);
            r.Child("ModelUVTranslation", 0.0, 0.0);
            r.Child("ModelUVScaling", 1.0, 1.0);
            r.Child("Texture_Alpha_Source", "None");
            r.Child("Cropping", 0, 0, 0, 0);
            return r;
        }

        private FbxRecord GlobalSettings()
        {
            var r = new FbxRecord("GlobalSettings");
            r.Child("Version", 1000);
            Properties(r, Fbx6Properties.GlobalSettings, p => p.Name switch
            {
                "UnitScaleFactor" => With(p, scene.UnitScaleFactor),
                "TimeMode" => With(p, scene.Frames60 ? 3 : 0),
                _ => p,
            });
            return r;
        }

        private FbxRecord Connections()
        {
            var c = new FbxRecord("Connections");
            void Connect(FbxObject source, FbxObject destination) => c.Child("Connect", "OO", Ref(source), Ref(destination));

            foreach (var destination in new FbxObject[] { scene.Root }.Concat(scene.Objects))
            {
                switch (destination)
                {
                    case FbxNode node:
                        foreach (var child in node.Incoming.Where(x => x.Property == null).Select(x => x.Source).OfType<FbxNode>())
                            Connect(child, node);
                        foreach (var material in node.Materials)
                            Connect(material, node);
                        foreach (var texture in NodeTextures(node))
                            Connect(texture, node);
                        break;
                    case FbxMesh mesh:
                        var owner = nodes.First(n => n.Attribute == mesh);
                        foreach (var skin in mesh.Incoming.Select(x => x.Source).OfType<FbxSkin>())
                            Connect(skin, owner);
                        break;
                    case FbxCluster or FbxSkin or FbxTexture:
                        foreach (var source in destination.Incoming.Where(x => x.Property == null).Select(x => x.Source))
                            Connect(source, destination);
                        break;
                }
            }
            return c;
        }


        private FbxRecord Takes()
        {
            var t = new FbxRecord("Takes");
            t.Child("Current", "");
            foreach (var stack in scene.AnimStacks)
            {
                var take = t.Child("Take", stack.Name);
                take.Child("FileName", stack.Name.Replace(' ', '_') + ".tak");
                var (start, stop) = stack.TimeSpan();
                take.Child("LocalTime", start, stop);
                take.Child("ReferenceTime", start, stop);
                Banner(take, "Models animation");

                var curveNodes = stack.Layer.CurveNodes.ToHashSet();
                List<FbxAnimCurveNode> CurveNodesOf(FbxObject o) => o.Incoming.Select(c => c.Source).OfType<FbxAnimCurveNode>().Where(curveNodes.Contains).ToList();
                foreach (var node in nodes)
                {
                    var mine = CurveNodesOf(node);
                    if (mine.Count == 0)
                        continue;
                    var model = take.Child("Model", Ref(node));
                    model.Child("Version", 1.1);
                    var transform = model.Child("Channel", "Transform");
                    foreach (var (channel, layerType) in new[] { ("T", 1), ("R", 2), ("S", 3) })
                    {
                        var curveNode = mine.FirstOrDefault(n => n.Name == channel);
                        if (curveNode == null)
                            continue;
                        var ch = transform.Child("Channel", channel);
                        for (var i = 0; i < curveNode.Curves.Count; i++)
                            Curve(ch.Child("Channel", "XYZ"[i].ToString()), curveNode.Curves[i], curveNode.Channels[i].Value);
                        ch.Child("LayerType", layerType);
                    }
                    foreach (var shape in node.Mesh?.BlendShapes.SelectMany(b => b.Channels) ?? Enumerable.Empty<FbxBlendShapeChannel>())
                        foreach (var curveNode in CurveNodesOf(shape))
                            Curve(model.Child("Channel", shape.Name), curveNode.Curves[0], curveNode.Channels[0].Value);
                }
                Banner(take, "Generic nodes animation");
                Banner(take, "Textures animation");
                Banner(take, "Materials animation");
                take.Children.Add(FbxRecord.Text(""));
                Banner(take, "Constraints animation");
            }
            return t;
        }

        private static void Banner(FbxRecord take, string title)
        {
            take.Children.Add(FbxRecord.Text(""));
            take.Children.Add(FbxRecord.Text(";" + title));
            take.Children.Add(FbxRecord.Text(";----------------------------------------------------"));
        }

        // the value the channel was created with, the Euler filter's only goes to 7.x
        private static void Curve(FbxRecord channel, FbxAnimCurve curve, double @default)
        {
            channel.Child("Default", @default);
            if (curve.Times.Count > 0)
            {
                channel.Child("KeyVer", 4005);
                channel.Child("KeyCount", curve.Times.Count);
                var key = channel.Child("Key");
                for (var i = 0; i < curve.Times.Count; i++)
                {
                    key.Add(curve.Times[i]);
                    key.Add((double)curve.Values[i]);
                    key.Add(new FbxChar('U'));
                    key.Add(new FbxChar('a'));
                    key.Add(new FbxChar('n'));
                }
            }
            channel.Child("Color", 1.0, 1.0, 1.0);
        }

        private FbxRecord Version5()
        {
            var v = new FbxRecord("Version5");
            var ambient = v.Child("AmbientRenderSettings");
            ambient.Child("Version", 101);
            ambient.Child("AmbientLightColor", 0.0, 0.0, 0.0, 1.0);
            var fog = v.Child("FogOptions");
            fog.Child("FlogEnable", 0);
            fog.Child("FogMode", 0);
            fog.Child("FogDensity", 0.002);
            fog.Child("FogStart", 0.3);
            fog.Child("FogEnd", 1000.0);
            fog.Child("FogColor", 1.0, 1.0, 1.0, 1.0);
            var settings = v.Child("Settings");
            settings.Child("FrameRate", scene.Frames60 ? "60" : "30");
            settings.Child("TimeFormat", 1);
            settings.Child("SnapOnFrames", 0);
            settings.Child("ReferenceTimeIndex", -1);
            settings.Child("TimeLineStartTime", 0L);
            settings.Child("TimeLineStopTime", 141120000L);
            var renderer = v.Child("RendererSetting");
            renderer.Child("DefaultCamera", "Producer Perspective");
            renderer.Child("DefaultViewingMode", 0);
            return v;
        }
    }
}
