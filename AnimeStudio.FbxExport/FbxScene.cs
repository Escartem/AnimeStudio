using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.FbxExport
{
    // laid out like the FBX SDK 2020 does, the creation order decides the order of Definitions and Connections
    internal abstract class FbxObject
    {
        public long Id;
        public int Sequence;
        public string Name = "";

        public abstract string Type { get; }
        public virtual string NameClass => Type;
        public abstract string SubType { get; }
        public virtual string Template => null;
        // false for objects only counted in Definitions, like curves without keys
        public virtual bool Written => true;
        public virtual bool InFile(FbxScene scene) => true;

        public readonly List<FbxConnection> Incoming = new();

        public abstract FbxRecord Build(FbxScene scene);

        protected FbxRecord Header() => new FbxRecord(Type, Id, new FbxName(Name, NameClass), SubType);
    }

    internal sealed class FbxConnection
    {
        public FbxObject Source;
        public long SourceId;
        public string Property;
        public int PropertyOrder;
    }

    internal static class P70
    {
        public static FbxRecord P(this FbxRecord props, string name, string type, string label, string flags, params object[] values)
        {
            var p = props.Child("P", name, type, label, flags);
            foreach (var v in values)
                p.Add(v);
            return p;
        }
    }

    internal abstract class FbxNodeAttribute : FbxObject
    {
        public override string Type => "NodeAttribute";
        public FbxNode Owner;
    }

    internal sealed class FbxNullAttribute : FbxNodeAttribute
    {
        public bool LookNone;
        public override string SubType => "Null";
        public override string Template => "FbxNull";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            if (LookNone)
                r.Child("Properties70").P("Look", "enum", "", "", 0);
            r.Child("TypeFlags", "Null");
            return r;
        }
    }

    internal sealed class FbxSkeletonAttribute : FbxNodeAttribute
    {
        public double Size;
        public override string SubType => "LimbNode";
        public override string Template => "FbxSkeleton";

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            if (Size != 100.0)
                r.Child("Properties70").P("Size", "double", "Number", "", Size);
            if (Owner != null)
                r.Child("TypeFlags", "Skeleton");
            return r;
        }
    }

    internal sealed class FbxNode : FbxObject
    {
        public FbxNode Parent;
        public readonly List<FbxNode> Children = new();
        public DVec3 Translation = DVec3.Zero, Rotation = DVec3.Zero, Scaling = DVec3.One;
        public DVec3 PreferedAngle = DVec3.Zero;
        public FbxObject Attribute;
        public readonly List<FbxMaterial> Materials = new();
        public bool AnimatedT, AnimatedR, AnimatedS;
        public bool TextureShading;

        public override string Type => "Model";
        public override string SubType => Attribute switch
        {
            FbxSkeletonAttribute => "LimbNode",
            FbxMesh => "Mesh",
            _ => "Null",
        };
        public override string Template => "FbxNode";

        public FbxMesh Mesh => Attribute as FbxMesh;

        private static double Size(double scale) => Math.Abs(scale) < 1e-9 ? 1 : scale;

        public bool IsFlat => Size(Scaling.X) != Scaling.X || Size(Scaling.Y) != Scaling.Y || Size(Scaling.Z) != Scaling.Z || Parent?.IsFlat == true;

        public int Depth => Parent == null ? 0 : Parent.Depth + 1;

        // with the RSrs inherit type
        public DMat EvaluateGlobalTransform()
        {
            var local = DMat.TRS(Translation, Rotation, Scaling);
            if (Parent == null)
                return local;
            return local * Parent.EvaluateGlobalTransform();
        }

        // skins can't be bound to an object without size, like those of a hidden canvas
        public DMat EvaluateBindTransform()
        {
            var local = DMat.TRS(Translation, Rotation, new DVec3(Size(Scaling.X), Size(Scaling.Y), Size(Scaling.Z)));
            return Parent == null ? local : local * Parent.EvaluateBindTransform();
        }

        public override FbxRecord Build(FbxScene scene)
        {
            var r = Header();
            r.Child("Version", 232);
            var p = r.Child("Properties70");
            // multiplied like in Unity, the default keeps the scale of the parents out of the rotation
            p.P("InheritType", "enum", "", "", 1);
            p.P("ScalingMax", "Vector3D", "Vector", "", 0.0, 0.0, 0.0);
            if (PreferedAngle.X != 0)
                p.P("PreferedAngleX", "double", "Number", "", PreferedAngle.X);
            if (PreferedAngle.Y != 0)
                p.P("PreferedAngleY", "double", "Number", "", PreferedAngle.Y);
            if (PreferedAngle.Z != 0)
                p.P("PreferedAngleZ", "double", "Number", "", PreferedAngle.Z);
            if (Attribute != null)
                p.P("DefaultAttributeIndex", "int", "Integer", "", 0);
            if (Translation != DVec3.Zero)
                p.P("Lcl Translation", "Lcl Translation", "", AnimatedT ? "A+" : "A", Translation.X, Translation.Y, Translation.Z);
            if (Rotation != DVec3.Zero)
                p.P("Lcl Rotation", "Lcl Rotation", "", AnimatedR ? "A+" : "A", Rotation.X, Rotation.Y, Rotation.Z);
            if (Scaling != DVec3.One)
                p.P("Lcl Scaling", "Lcl Scaling", "", AnimatedS ? "A+" : "A", Scaling.X, Scaling.Y, Scaling.Z);
            r.Child("Shading", new FbxChar(TextureShading ? 'T' : 'Y'));
            r.Child("Culling", "CullingOff");
            return r;
        }
    }

    internal sealed class FbxScene
    {
        public int Version;
        public double UnitScaleFactor = 1;
        public bool Frames60;
        public string FileName = "";
        public DateTime CreationTime = DateTime.Now;

        public readonly FbxNode Root = new() { Id = 0 };
        public readonly List<FbxObject> Objects = new();
        public FbxPose BindPose;
        public readonly List<FbxAnimStack> AnimStacks = new();

        private long nextId = 0x10000000L;
        private int nextSequence;

        public T Create<T>(T obj) where T : FbxObject
        {
            obj.Id = nextId += 0x40; // 0 is the scene root
            obj.Sequence = nextSequence++;
            Objects.Add(obj);
            return obj;
        }

        public static void Connect(FbxObject source, FbxObject destination, string property = null, int propertyOrder = 0)
        {
            destination.Incoming.Add(new FbxConnection { Source = source, SourceId = source.Id, Property = property, PropertyOrder = propertyOrder });
        }

        public static void Disconnect(FbxObject source, FbxObject destination)
        {
            destination.Incoming.RemoveAll(c => c.Source == source && c.Property == null);
        }

        private static int ObjectsRank(FbxObject o) => o switch
        {
            FbxNodeAttribute => 0,
            FbxMesh => 1,
            FbxShape => 2,
            FbxNode => 3,
            FbxPose => 4,
            FbxMaterial => 5,
            FbxSkin => 6,
            FbxCluster => 7,
            FbxBlendShape => 8,
            FbxBlendShapeChannel => 9,
            FbxVideo => 10,
            FbxTexture => 11,
            FbxAnimStack => 12,
            FbxAnimCurve => 13,
            FbxAnimCurveNode => 14,
            FbxAnimLayer => 15,
            _ => 99,
        };

        public List<FbxRecord> BuildDocument()
        {
            var records = new List<FbxRecord>
            {
                HeaderExtension(),
                new FbxRecord("FileId", FbxBinaryWriter.FileId),
                new FbxRecord("CreationTime", FbxBinaryWriter.CreationTime),
                new FbxRecord("Creator", "FBX SDK/FBX Plugins version 2020.3.7 build=0"),
                GlobalSettings(),
                Documents(),
                new FbxRecord("References"),
                Definitions(),
            };

            var objects = new FbxRecord("Objects");
            foreach (var obj in Objects.Where(o => o.Written && o.InFile(this)).OrderBy(ObjectsRank).ThenBy(o => o.Sequence))
                objects.Children.Add(obj.Build(this));
            records.Add(objects);

            var connections = new FbxRecord("Connections");
            foreach (var destination in new FbxObject[] { Root }.Concat(Objects).Where(o => o.InFile(this)))
            {
                var ordered = destination.Incoming.Where(c => c.Source == null || c.Source.InFile(this)).Where(c => c.Property == null)
                    .Concat(destination.Incoming.Where(c => c.Source == null || c.Source.InFile(this)).Where(c => c.Property != null).OrderBy(c => c.PropertyOrder));
                foreach (var c in ordered)
                {
                    var record = c.Property == null
                        ? connections.Child("C", "OO", c.SourceId, destination.Id)
                        : connections.Child("C", "OP", c.SourceId, destination.Id, c.Property);
                    record.Comment = $";{Describe(c.Source)}, {Describe(destination)}";
                    record.BlankLineBefore = true;
                }
            }
            records.Add(connections);
            records.Add(Takes());
            return records;
        }

        private string Describe(FbxObject o) => o == Root ? "Model::RootNode" : $"{o.NameClass}::{o.Name.ReplaceLineEndings(" ")}";

        private FbxRecord HeaderExtension()
        {
            var h = new FbxRecord("FBXHeaderExtension");
            h.Child("FBXHeaderVersion", 1003);
            h.Child("FBXVersion", Version);
            h.Child("EncryptionType", 0);
            var ts = h.Child("CreationTimeStamp");
            ts.Child("Version", 1000);
            ts.Child("Year", CreationTime.Year);
            ts.Child("Month", CreationTime.Month);
            ts.Child("Day", CreationTime.Day);
            ts.Child("Hour", CreationTime.Hour);
            ts.Child("Minute", CreationTime.Minute);
            ts.Child("Second", CreationTime.Second);
            ts.Child("Millisecond", CreationTime.Millisecond);
            h.Child("Creator", "FBX SDK/FBX Plugins version 2020.3.7");
            var info = h.Child("SceneInfo", new FbxName("GlobalInfo", "SceneInfo"), "UserData");
            info.Child("Type", "UserData");
            info.Child("Version", 100);
            var meta = info.Child("MetaData");
            meta.Child("Version", 100);
            foreach (var key in new[] { "Title", "Subject", "Author", "Keywords", "Revision", "Comment" })
                meta.Child(key, "");
            var p = info.Child("Properties70");
            p.P("DocumentUrl", "KString", "Url", "", FileName);
            p.P("SrcDocumentUrl", "KString", "Url", "", FileName);
            p.P("Original", "Compound", "", "");
            p.P("Original|ApplicationVendor", "KString", "", "", "");
            p.P("Original|ApplicationName", "KString", "", "", "");
            p.P("Original|ApplicationVersion", "KString", "", "", "");
            p.P("Original|DateTime_GMT", "DateTime", "", "", "");
            p.P("Original|FileName", "KString", "", "", "");
            p.P("LastSaved", "Compound", "", "");
            p.P("LastSaved|ApplicationVendor", "KString", "", "", "");
            p.P("LastSaved|ApplicationName", "KString", "", "", "");
            p.P("LastSaved|ApplicationVersion", "KString", "", "", "");
            p.P("LastSaved|DateTime_GMT", "DateTime", "", "", "");
            return h;
        }

        private FbxRecord GlobalSettings()
        {
            var g = new FbxRecord("GlobalSettings");
            g.Child("Version", 1000);
            var p = g.Child("Properties70");
            p.P("UpAxis", "int", "Integer", "", 1);
            p.P("UpAxisSign", "int", "Integer", "", 1);
            p.P("FrontAxis", "int", "Integer", "", 2);
            p.P("FrontAxisSign", "int", "Integer", "", 1);
            p.P("CoordAxis", "int", "Integer", "", 0);
            p.P("CoordAxisSign", "int", "Integer", "", 1);
            p.P("OriginalUpAxis", "int", "Integer", "", -1);
            p.P("OriginalUpAxisSign", "int", "Integer", "", 1);
            p.P("UnitScaleFactor", "double", "Number", "", UnitScaleFactor);
            p.P("OriginalUnitScaleFactor", "double", "Number", "", 1.0);
            p.P("AmbientColor", "ColorRGB", "Color", "", 0.0, 0.0, 0.0);
            p.P("DefaultCamera", "KString", "", "", "Producer Perspective");
            p.P("TimeMode", "enum", "", "", Frames60 ? 3 : 0);
            p.P("TimeProtocol", "enum", "", "", 2);
            p.P("SnapOnFrameMode", "enum", "", "", 0);
            p.P("TimeSpanStart", "KTime", "Time", "", 0L);
            p.P("TimeSpanStop", "KTime", "Time", "", FbxMath.TicksPerSecond);
            p.P("CustomFrameRate", "double", "Number", "", -1.0);
            p.P("TimeMarker", "Compound", "", "");
            p.P("CurrentTimeMarker", "int", "Integer", "", -1);
            return g;
        }

        private static FbxRecord Documents()
        {
            var d = new FbxRecord("Documents");
            d.Child("Count", 1);
            var doc = d.Child("Document", 0x0ABCDEF0L, "", "Scene");
            var p = doc.Child("Properties70");
            p.P("SourceObject", "object", "", "");
            p.P("ActiveAnimStackName", "KString", "", "", "");
            doc.Child("RootNode", 0L);
            return d;
        }

        private FbxRecord Definitions()
        {
            var d = new FbxRecord("Definitions");
            d.Child("Version", 100);
            var types = new List<(string Type, int Count, string Template)> { ("GlobalSettings", 1, null) };
            foreach (var group in Objects.Where(o => o.InFile(this)).GroupBy(o => o.Type).OrderBy(g => g.Min(o => o.Sequence)))
            {
                var first = group.OrderBy(o => o.Sequence).First();
                types.Add((group.Key, group.Count(), first.Template));
            }
            d.Child("Count", types.Sum(t => t.Count));
            foreach (var (type, count, template) in types)
            {
                var t = d.Child("ObjectType", type);
                t.Child("Count", count);
                if (template != null)
                    t.Children.Add(FbxTemplates.Get(template));
            }
            return d;
        }

        private FbxRecord Takes()
        {
            var t = new FbxRecord("Takes");
            t.Child("Current", "");
            foreach (var stack in AnimStacks)
            {
                var take = t.Child("Take", stack.Name);
                take.Child("FileName", stack.Name.Replace(' ', '_') + ".tak");
                var (start, stop) = stack.TimeSpan();
                take.Child("LocalTime", start, stop);
                take.Child("ReferenceTime", start, stop);
            }
            return t;
        }
    }
}
