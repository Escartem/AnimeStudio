using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.FbxExport
{
    internal sealed class FbxUVElement
    {
        public string Name;
        public int TextureType; // 0 diffuse, 1 normal map, ... same as ImportedMesh.uvType
        public int Layer;
        public readonly List<double> Values = new();

        public string RecordName => TextureType switch
        {
            1 => "LayerElementNormalMapUV",
            2 => "LayerElementSpecularUV",
            3 => "LayerElementBumpUV",
            4 => "LayerElementAmbientUV",
            5 => "LayerElementEmissiveUV",
            6 => "LayerElementReflectionUV",
            7 => "LayerElementDisplacementUV",
            _ => "LayerElementUV",
        };

        public int Order => TextureType switch
        {
            5 => 1,
            4 => 2,
            2 => 3,
            1 => 4,
            3 => 5,
            6 or 7 => TextureType,
            _ => 0,
        };
    }

    internal sealed class FbxMesh : FbxObject
    {
        public double[] ControlPoints = Array.Empty<double>();
        public readonly List<int> PolygonVertexIndex = new();
        public readonly List<int> PolygonMaterials = new();
        public List<double> Normals, Tangents, Colors;
        public readonly List<FbxUVElement> UVs = new();
        public bool HasMaterialElement;
        public readonly List<FbxBlendShape> BlendShapes = new();

        public override string Type => "Geometry";
        public override string SubType => "Mesh";
        public override string Template => "FbxMesh";

        public int ControlPointCount => ControlPoints.Length / 3;

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            var v74 = scene.Version >= 7400;
            if (ControlPointCount == 0)
                return r;
            // 7.1 keeps blendshapes in the geometry: one property per channel, the shapes after the layers
            var legacyShapes = scene.Version < 7200 ? BlendShapes.SelectMany(b => b.Channels).ToList() : null;
            if (legacyShapes?.Count > 0)
            {
                var p = r.Child("Properties70");
                foreach (var channel in legacyShapes)
                    p.P(channel.Name, "Number", "", "A", 0.0);
            }
            r.Child("Vertices", ControlPoints).ArrayGroup = 3;
            if (PolygonVertexIndex.Count > 0)
                r.Child("PolygonVertexIndex", PolygonVertexIndex.ToArray());
            r.Child("GeometryVersion", 124);

            if (Normals != null)
                Vector4Element(r, "LayerElementNormal", "Normals", Normals, v74);
            if (Tangents != null)
                Vector4Element(r, "LayerElementTangent", "Tangents", Tangents, v74);
            if (Colors != null)
            {
                var e = r.Child("LayerElementColor", 0);
                e.Child("Version", 101);
                e.Child("Name", "");
                e.Child("MappingInformationType", "ByVertice");
                e.Child("ReferenceInformationType", "Direct");
                e.Child("Colors", Colors.ToArray());
            }
            foreach (var group in UVs.GroupBy(u => u.Order).OrderBy(g => g.Key))
            {
                var index = 0;
                foreach (var uv in group.OrderBy(u => u.Layer))
                {
                    var e = r.Child(uv.RecordName, index++);
                    e.Child("Version", 101);
                    e.Child("Name", uv.Name);
                    e.Child("MappingInformationType", "ByVertice");
                    e.Child("ReferenceInformationType", "Direct");
                    e.Child("UV", uv.Values.ToArray()).ArrayGroup = 2;
                }
            }
            if (HasMaterialElement)
            {
                var e = r.Child("LayerElementMaterial", 0);
                e.Child("Version", 101);
                e.Child("Name", "");
                e.Child("MappingInformationType", "ByPolygon");
                e.Child("ReferenceInformationType", "IndexToDirect");
                if (PolygonMaterials.Count > 0)
                    e.Child("Materials", PolygonMaterials.ToArray());
            }

            var layerCount = Math.Max(1, UVs.Count == 0 ? 1 : UVs.Max(u => u.Layer) + 1);
            for (var layer = 0; layer < layerCount; layer++)
            {
                var l = r.Child("Layer", layer);
                l.Child("Version", 100);
                void Ref(string type, int typedIndex)
                {
                    var le = l.Child("LayerElement");
                    le.Child("Type", type);
                    le.Child("TypedIndex", typedIndex);
                }
                if (layer == 0)
                {
                    if (Normals != null)
                        Ref("LayerElementNormal", 0);
                    if (Tangents != null)
                        Ref("LayerElementTangent", 0);
                    if (HasMaterialElement)
                        Ref("LayerElementMaterial", 0);
                    if (Colors != null)
                        Ref("LayerElementColor", 0);
                }
                foreach (var group in UVs.GroupBy(u => u.Order).OrderBy(g => g.Key))
                {
                    var index = 0;
                    foreach (var uv in group.OrderBy(u => u.Layer))
                    {
                        if (uv.Layer == layer)
                            Ref(uv.RecordName, index);
                        index++;
                    }
                }
            }
            if (legacyShapes != null)
            {
                foreach (var channel in legacyShapes.Where(c => c.Shapes.Count > 0))
                {
                    var (indexes, vertices, normals) = channel.Shapes[0].Shape.Deltas();
                    var shape = r.Child("Shape", channel.Name);
                    shape.Child("Indexes", indexes);
                    shape.Child("Vertices", vertices);
                    if (normals != null)
                        shape.Child("Normals", normals);
                }
            }
            return r;
        }

        private static void Vector4Element(FbxRecord r, string record, string name, List<double> xyzw, bool withW)
        {
            var e = r.Child(record, 0);
            e.Child("Version", withW ? 102 : 101);
            e.Child("Name", "");
            e.Child("MappingInformationType", "ByVertice");
            e.Child("ReferenceInformationType", "Direct");
            var count = xyzw.Count / 4;
            var xyz = new double[count * 3];
            var w = new double[count];
            for (var i = 0; i < count; i++)
            {
                xyz[i * 3] = xyzw[i * 4];
                xyz[i * 3 + 1] = xyzw[i * 4 + 1];
                xyz[i * 3 + 2] = xyzw[i * 4 + 2];
                w[i] = xyzw[i * 4 + 3];
            }
            e.Child(name, xyz).ArrayGroup = 3;
            if (withW)
                e.Child(name + "W", w);
        }
    }

    // every point like FbxShape, only the ones that move are written, as offsets
    internal sealed class FbxShape : FbxObject
    {
        public override bool InFile(FbxScene scene) => scene.Version >= 7200;
        public FbxMesh BaseMesh;
        public double[] Points;
        public double[] Normals;

        public override string Type => "Geometry";
        public override string SubType => "Shape";

        private const double Unmoved = 1e-6;

        public (int[] Indexes, double[] Vertices, double[] Normals) Deltas()
        {
            var indexes = new List<int>();
            var vertices = new List<double>();
            var normals = new List<double>();
            var baseNormals = BaseMesh.Normals;
            for (var i = 0; i < BaseMesh.ControlPointCount; i++)
            {
                double dx = Points[i * 3] - BaseMesh.ControlPoints[i * 3];
                double dy = Points[i * 3 + 1] - BaseMesh.ControlPoints[i * 3 + 1];
                double dz = Points[i * 3 + 2] - BaseMesh.ControlPoints[i * 3 + 2];
                double nx = 0, ny = 0, nz = 0;
                if (Normals != null && baseNormals != null)
                {
                    nx = Normals[i * 3] - baseNormals[i * 4];
                    ny = Normals[i * 3 + 1] - baseNormals[i * 4 + 1];
                    nz = Normals[i * 3 + 2] - baseNormals[i * 4 + 2];
                }
                if (Math.Abs(dx) < Unmoved && Math.Abs(dy) < Unmoved && Math.Abs(dz) < Unmoved && nx == 0 && ny == 0 && nz == 0)
                    continue;
                indexes.Add(i);
                vertices.Add(dx);
                vertices.Add(dy);
                vertices.Add(dz);
                normals.Add(nx);
                normals.Add(ny);
                normals.Add(nz);
            }
            // some importers refuse a shape without vertices
            if (indexes.Count == 0)
            {
                indexes.Add(0);
                vertices.AddRange(new double[3]);
                normals.AddRange(new double[3]);
            }
            return (indexes.ToArray(), vertices.ToArray(), baseNormals != null ? normals.ToArray() : null);
        }

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Version", 100);
            var (indexes, vertices, normals) = Deltas();
            r.Child("Indexes", indexes);
            r.Child("Vertices", vertices);
            if (normals != null)
                r.Child("Normals", normals);
            return r;
        }
    }

    internal sealed class FbxPose : FbxObject
    {
        public readonly List<(FbxNode Node, DMat Matrix)> Nodes = new();

        public override string Type => "Pose";
        public bool IsBind;
        public override string SubType => IsBind ? "BindPose" : "RestPose";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Type", SubType);
            r.Child("Version", 100);
            r.Child("NbPoseNodes", Nodes.Count);
            foreach (var (node, matrix) in Nodes)
            {
                var n = r.Child("PoseNode");
                n.Child("Node", node.Id);
                n.Child("Matrix", matrix.ToArray());
                n.Child("Local", 0);
            }
            return r;
        }
    }

    internal sealed class FbxMaterial : FbxObject
    {
        public DVec3 Diffuse, Ambient, Emissive, Specular, Reflection;
        public double Shininess, TransparencyFactor;
        public double Reflectivity => (Reflection.X + Reflection.Y + Reflection.Z) / 3;

        public override string Type => "Material";
        public override string SubType => "";
        public override string Template => "FbxSurfacePhong";

        public static int PropertyOrder(string property) => property switch
        {
            "DiffuseColor" => 0,
            "Bump" => 1,
            "NormalMap" => 2,
            "SpecularColor" => 3,
            _ => 9,
        };

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Version", 102);
            r.Child("ShadingModel", "phong");
            r.Child("MultiLayer", 0);
            var p = r.Child("Properties70");
            void Color(string name, DVec3 value, double templateValue)
            {
                if (value != new DVec3(templateValue, templateValue, templateValue))
                    p.P(name, "Color", "", "A", value.X, value.Y, value.Z);
            }
            Color("EmissiveColor", Emissive, 0.0);
            Color("AmbientColor", Ambient, 0.2);
            Color("DiffuseColor", Diffuse, 0.8);
            if (TransparencyFactor != 0.0)
                p.P("TransparencyFactor", "Number", "", "A", TransparencyFactor);
            Color("SpecularColor", Specular, 0.2);
            if (Shininess != 20.0)
                p.P("ShininessExponent", "Number", "", "A", Shininess);
            Color("ReflectionColor", Reflection, 0.0);
            p.P("Emissive", "Vector3D", "Vector", "", Emissive.X, Emissive.Y, Emissive.Z);
            p.P("Ambient", "Vector3D", "Vector", "", Ambient.X, Ambient.Y, Ambient.Z);
            p.P("Diffuse", "Vector3D", "Vector", "", Diffuse.X, Diffuse.Y, Diffuse.Z);
            p.P("Specular", "Vector3D", "Vector", "", Specular.X, Specular.Y, Specular.Z);
            p.P("Shininess", "double", "Number", "", Shininess);
            // the transparent color stays black, whatever its factor
            p.P("Opacity", "double", "Number", "", 1.0);
            p.P("Reflectivity", "double", "Number", "", Reflectivity);
            return r;
        }
    }

    internal sealed class FbxSkin : FbxObject
    {
        public readonly List<FbxCluster> Clusters = new();
        public override string Type => "Deformer";
        public override string SubType => "Skin";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Version", 101);
            r.Child("Link_DeformAcuracy", 50.0);
            return r;
        }
    }

    internal sealed class FbxCluster : FbxObject
    {
        public FbxNode Link;
        public readonly List<int> Indexes = new();
        public readonly List<double> Weights = new();
        public DMat Transform = DMat.Identity(), TransformLink = DMat.Identity(), TransformAssociateModel = DMat.Identity();

        public override string Type => "Deformer";
        public override string NameClass => "SubDeformer";
        public override string SubType => "Cluster";
        public override string Template => "FbxCluster";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Version", 100);
            r.Child("Mode", "Total1");
            r.Child("UserData", "", "");
            if (Indexes.Count > 0)
            {
                r.Child("Indexes", Indexes.ToArray());
                r.Child("Weights", Weights.ToArray());
            }
            r.Child("Transform", Transform.ToArray());
            r.Child("TransformLink", TransformLink.ToArray());
            // blender needs to know where the skeleton was
            r.Child("TransformAssociateModel", TransformAssociateModel.ToArray());
            return r;
        }
    }

    internal sealed class FbxBlendShape : FbxObject
    {
        public override bool InFile(FbxScene scene) => scene.Version >= 7200;
        public readonly List<FbxBlendShapeChannel> Channels = new();
        public override string Type => "Deformer";
        public override string SubType => "BlendShape";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Version", 100);
            return r;
        }
    }

    internal sealed class FbxBlendShapeChannel : FbxObject
    {
        public override bool InFile(FbxScene scene) => scene.Version >= 7200;
        public readonly List<(FbxShape Shape, double Weight)> Shapes = new();
        public bool Animated;

        public override string Type => "Deformer";
        public override string NameClass => "SubDeformer";
        public override string SubType => "BlendShapeChannel";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Version", 100);
            r.Child("DeformPercent", 0.0);
            r.Child("FullWeights", Shapes.Select(s => s.Weight).ToArray());
            return r;
        }
    }

    internal sealed class FbxVideo : FbxObject
    {
        public string FileName;
        public override string Type => "Video";
        public override string SubType => "Clip";
        public override string Template => "FbxVideo";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Type", "Clip");
            var p = r.Child("Properties70");
            p.P("Path", "KString", "XRefUrl", "", FileName);
            p.P("RelPath", "KString", "XRefUrl", "", FileName);
            r.Child("UseMipMap", 0);
            r.Child("Filename", FileName);
            r.Child("RelativeFilename", FileName);
            return r;
        }
    }

    internal sealed class FbxTexture : FbxObject
    {
        public string FileName;
        public FbxVideo Video;
        public double TranslationU, TranslationV, ScaleU = 1, ScaleV = 1;

        public override string Type => "Texture";
        public override string SubType => "";
        public override string Template => "FbxFileTexture";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Type", "TextureVideoClip");
            r.Child("Version", 202);
            r.Child("TextureName", new FbxName(Name, "Texture"));
            var p = r.Child("Properties70");
            if (TranslationU != 0 || TranslationV != 0)
                p.P("Translation", "Vector", "", "A", TranslationU, TranslationV, 0.0);
            if (ScaleU != 1 || ScaleV != 1)
                p.P("Scaling", "Vector", "", "A", ScaleU, ScaleV, 1.0);
            p.P("UseMaterial", "bool", "", "", 1);
            r.Child("Media", new FbxName(Video.Name, "Video"));
            r.Child("FileName", FileName);
            r.Child("RelativeFilename", FileName);
            r.Child("ModelUVTranslation", 0.0, 0.0);
            r.Child("ModelUVScaling", 1.0, 1.0);
            r.Child("Texture_Alpha_Source", "None");
            r.Child("Cropping", 0, 0, 0, 0);
            return r;
        }
    }

    internal sealed class FbxAnimStack : FbxObject
    {
        public FbxAnimLayer Layer;
        public override string Type => "AnimationStack";
        public override string NameClass => "AnimStack";
        public override string SubType => "";
        public override string Template => "FbxAnimStack";

        public (long Start, long Stop) TimeSpan()
        {
            long start = long.MaxValue, stop = long.MinValue;
            foreach (var curve in Layer.CurveNodes.SelectMany(n => n.Curves).Where(c => c.Times.Count > 0))
            {
                start = Math.Min(start, curve.Times[0]);
                stop = Math.Max(stop, curve.Times[^1]);
            }
            return stop <= start ? (0, FbxMath.TicksPerSecond) : (start, stop);
        }

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.AlwaysBlock = true;
            return r;
        }
    }

    internal sealed class FbxAnimLayer : FbxObject
    {
        public readonly List<FbxAnimCurveNode> CurveNodes = new();
        public override string Type => "AnimationLayer";
        public override string NameClass => "AnimLayer";
        public override string SubType => "";
        public override string Template => "FbxAnimLayer";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.AlwaysBlock = true;
            return r;
        }
    }

    internal sealed class FbxAnimCurveNode : FbxObject
    {
        public readonly List<(string Channel, double Value)> Channels = new();
        public readonly List<FbxAnimCurve> Curves = new();
        public override string Type => "AnimationCurveNode";
        public override string NameClass => "AnimCurveNode";
        public override string SubType => "";
        public override string Template => "FbxAnimCurveNode";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            var p = r.Child("Properties70");
            foreach (var (channel, value) in Channels)
                p.P(channel, "Number", "", "A", value);
            return r;
        }
    }

    internal sealed class FbxAnimCurve : FbxObject
    {
        public double Default;
        public readonly List<long> Times = new();
        public readonly List<float> Values = new();

        // cubic, auto tangents, default weights packed as 0x0D05 twice
        private const int KeyFlags = 8456;
        private static readonly float PackedWeights = BitConverter.Int32BitsToSingle(0x0D050D05);

        public override string Type => "AnimationCurve";
        public override string NameClass => "AnimCurve";
        public override string SubType => "";
        public override bool Written => Times.Count > 0;

        public void SetKey(long time, float value)
        {
            var index = Times.BinarySearch(time);
            if (index >= 0)
            {
                Values[index] = value;
                return;
            }
            index = ~index;
            Times.Insert(index, time);
            Values.Insert(index, value);
        }

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Default", Default);
            r.Child("KeyVer", scene.Version >= 7200 ? 4009 : 4007);
            r.Child("KeyTime", Times.ToArray());
            r.Child("KeyValueFloat", Values.ToArray());
            r.Child("KeyAttrFlags", new[] { KeyFlags }).Comment = ";KeyAttrFlags: Cubic|TangeantAuto|GenericTimeIndependent";
            var data = r.Child("KeyAttrDataFloat", new[] { 0f, 0f, PackedWeights, 0f });
            // 7.1 ASCII writes them as plain floats without the comment
            if (scene.Version >= 7200)
            {
                data.Comment = ";KeyAttrDataFloat: RightAuto:0, NextLeftAuto:0";
                data.AsciiFloatBits = true;
            }
            r.Child("KeyAttrRefCount", new[] { Times.Count });
            return r;
        }
    }
}
