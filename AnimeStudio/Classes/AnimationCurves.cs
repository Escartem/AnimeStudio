using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace AnimeStudio
{
    // as they are in the file, curves can have thousands of them
    internal struct KeyframeData<T> where T : unmanaged
    {
        public float time;
        public T value;
        public T inSlope;
        public T outSlope;
    }

    // 2018 and up
    internal struct WeightedKeyframeData<T> where T : unmanaged
    {
        public KeyframeData<T> key;
        public int weightedMode;
        public T inWeight;
        public T outWeight;
    }

    public class Keyframe<T> : IYAMLExportable where T : unmanaged, IYAMLExportable
    {
        public float time;
        public T value;
        public T inSlope;
        public T outSlope;
        public int weightedMode;
        public T inWeight;
        public T outWeight;

        public Keyframe(float time, T value, T inSlope, T outSlope, T weight)
        {
            this.time = time;
            this.value = value;
            this.inSlope = inSlope;
            this.outSlope = outSlope;
            weightedMode = 0;
            inWeight = weight;
            outWeight = weight;
        }

        internal Keyframe(in KeyframeData<T> data)
        {
            time = data.time;
            value = data.value;
            inSlope = data.inSlope;
            outSlope = data.outSlope;
        }

        internal Keyframe(in WeightedKeyframeData<T> data) : this(data.key)
        {
            weightedMode = data.weightedMode;
            inWeight = data.inWeight;
            outWeight = data.outWeight;
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.AddSerializedVersion(ToSerializedVersion(version));
            node.Add(nameof(time), time);
            node.Add(nameof(value), value.ExportYAML(version));
            node.Add(nameof(inSlope), inSlope.ExportYAML(version));
            node.Add(nameof(outSlope), outSlope.ExportYAML(version));
            if (version[0] >= 2018) //2018 and up
            {
                node.Add(nameof(weightedMode), weightedMode);
                node.Add(nameof(inWeight), inWeight.ExportYAML(version));
                node.Add(nameof(outWeight), outWeight.ExportYAML(version));
            }
            return node;
        }

        private int ToSerializedVersion(int[] version)
        {
            if (version[0] >= 2018) //2018 and up
            {
                return 3;
            }
            else if (version[0] > 5 || (version[0] == 5 && version[1] >= 5))
            {
                return 2;
            }
            return 1;
        }
    }

    public class AnimationCurve<T> : IYAMLExportable where T : unmanaged, IYAMLExportable
    {
        public List<Keyframe<T>> m_Curve;
        public int m_PreInfinity;
        public int m_PostInfinity;
        public int m_RotationOrder;

        public AnimationCurve()
        {
            m_PreInfinity = 2;
            m_PostInfinity = 2;
            m_RotationOrder = 4;
            m_Curve = new List<Keyframe<T>>();
        }

        public AnimationCurve(ref FieldReader f)
        {
            if (f.ElementSizeOf("m_Curve") == Unsafe.SizeOf<KeyframeData<T>>())
                m_Curve = f.Array<KeyframeData<T>>("m_Curve").Select(x => new Keyframe<T>(x)).ToList();
            else
                m_Curve = f.Array<WeightedKeyframeData<T>>("m_Curve").Select(x => new Keyframe<T>(x)).ToList();
            m_PreInfinity = f.Int32("m_PreInfinity");
            m_PostInfinity = f.Int32("m_PostInfinity");
            if (f.Has("m_RotationOrder"))
                m_RotationOrder = f.Int32("m_RotationOrder");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.AddSerializedVersion(ToSerializedVersion(version));
            node.Add(nameof(m_Curve), m_Curve.ExportYAML(version));
            node.Add(nameof(m_PreInfinity), m_PreInfinity);
            node.Add(nameof(m_PostInfinity), m_PostInfinity);
            if (version[0] > 5 || (version[0] == 5 && version[1] >= 3))//5.3 and up
            {
                node.Add(nameof(m_RotationOrder), m_RotationOrder);
            }
            return node;
        }

        private int ToSerializedVersion(int[] version)
        {
            if (version[0] > 2 || (version[0] == 2 && version[1] >= 1))
            {
                return 2;
            }
            return 1;
        }
    }

    public class QuaternionCurve : IYAMLExportable
    {
        public AnimationCurve<Quaternion> curve;
        public string path;

        public QuaternionCurve(string path)
        {
            curve = new AnimationCurve<Quaternion>();
            this.path = path;
        }

        public QuaternionCurve(ref FieldReader f)
        {
            curve = f.Struct("curve", static (ref FieldReader s) => new AnimationCurve<Quaternion>(ref s));
            path = f.String("path");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            YAMLMappingNode node = new YAMLMappingNode();
            node.Add(nameof(curve), curve.ExportYAML(version));
            node.Add(nameof(path), path);
            return node;
        }
        public override bool Equals(object obj)
        {
            if (obj is QuaternionCurve quaternionCurve)
            {
                return path == quaternionCurve.path;
            }
            return false;
        }

        public override int GetHashCode()
        {
            int hash = 199;
            unchecked
            {
                hash = 617 + hash * path.GetHashCode();
            }
            return hash;
        }
    }

    public class CompressedAnimationCurve : IYAMLExportable
    {
        public string m_Path;
        public PackedIntVector m_Times;
        public PackedQuatVector m_Values;
        public PackedFloatVector m_Slopes;
        public int m_PreInfinity;
        public int m_PostInfinity;

        public CompressedAnimationCurve(ref FieldReader f)
        {
            m_Path = f.String("m_Path");
            m_Times = f.Struct("m_Times", static (ref FieldReader s) => new PackedIntVector(ref s));
            m_Values = f.Struct("m_Values", static (ref FieldReader s) => new PackedQuatVector(ref s));
            m_Slopes = f.Struct("m_Slopes", static (ref FieldReader s) => new PackedFloatVector(ref s));
            m_PreInfinity = f.Int32("m_PreInfinity");
            m_PostInfinity = f.Int32("m_PostInfinity");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.Add(nameof(m_Path), m_Path);
            node.Add(nameof(m_Times), m_Times.ExportYAML(version));
            node.Add(nameof(m_Values), m_Values.ExportYAML(version));
            node.Add(nameof(m_Slopes), m_Slopes.ExportYAML(version));
            node.Add(nameof(m_PreInfinity), m_PreInfinity);
            node.Add(nameof(m_PostInfinity), m_PostInfinity);
            return node;
        }
    }

    public class Vector3Curve : IYAMLExportable
    {
        public AnimationCurve<Vector3> curve;
        public string path;

        public Vector3Curve(string path)
        {
            curve = new AnimationCurve<Vector3>();
            this.path = path;
        }

        public Vector3Curve(ref FieldReader f)
        {
            curve = f.Struct("curve", static (ref FieldReader s) => new AnimationCurve<Vector3>(ref s));
            path = f.String("path");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            YAMLMappingNode node = new YAMLMappingNode();
            node.Add(nameof(curve), curve.ExportYAML(version));
            node.Add(nameof(path), path);
            return node;
        }

        public override bool Equals(object obj)
        {
            if (obj is Vector3Curve vector3Curve)
            {
                return path == vector3Curve.path;
            }
            return false;
        }

        public override int GetHashCode()
        {
            int hash = 577;
            unchecked
            {
                hash = 419 + hash * path.GetHashCode();
            }
            return hash;
        }
    }

    public class FloatCurve : IYAMLExportable
    {
        public AnimationCurve<Float> curve;
        public string attribute;
        public string path;
        public ClassIDType classID;
        public PPtr<MonoScript> script;
        public int flags;

        public FloatCurve(string path, string attribute, ClassIDType classID, PPtr<MonoScript> script)
        {
            curve = new AnimationCurve<Float>();
            this.attribute = attribute;
            this.path = path;
            this.classID = classID;
            this.script = script;
            flags = 0;
        }

        public FloatCurve(ref FieldReader f)
        {
            curve = f.Struct("curve", static (ref FieldReader s) => new AnimationCurve<Float>(ref s));
            attribute = f.String("attribute");
            path = f.String("path");
            classID = (ClassIDType)f.Int32("classID");
            script = f.PPtr<MonoScript>("script");
            if (f.Has("flags"))
                flags = f.Int32("flags");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            YAMLMappingNode node = new YAMLMappingNode();
            node.Add(nameof(curve), curve.ExportYAML(version));
            node.Add(nameof(attribute), attribute);
            node.Add(nameof(path), path);
            node.Add(nameof(classID), (int)classID);
            if (version[0] >= 2)
            {
                node.Add(nameof(script), script.ExportYAML(version));
            }
            node.Add(nameof(flags), flags);
            return node;
        }

        public override bool Equals(object obj)
        {
            if (obj is FloatCurve floatCurve)
            {
                return attribute == floatCurve.attribute && path == floatCurve.path && classID == floatCurve.classID
                    && script.m_FileID == floatCurve.script.m_FileID && script.m_PathID == floatCurve.script.m_PathID;
            }
            return false;
        }

        public override int GetHashCode()
        {
            int hash = 17;
            unchecked
            {
                hash = hash * 23 + path.GetHashCode();
            }
            return hash;
        }
    }

    public class PPtrKeyframe : IYAMLExportable
    {
        public float time;
        public PPtr<Object> value;

        public PPtrKeyframe(float time, PPtr<Object> value)
        {
            this.time = time;
            this.value = value;
        }

        public PPtrKeyframe(ref FieldReader f)
        {
            time = f.Single("time");
            value = f.PPtr<Object>("value");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.Add(nameof(time), time);
            node.Add(nameof(value), value.ExportYAML(version));
            return node;
        }
    }

    public class PPtrCurve : IYAMLExportable
    {
        public List<PPtrKeyframe> curve;
        public string attribute;
        public string path;
        public int classID;
        public PPtr<MonoScript> script;
        public int flags;

        public PPtrCurve(string path, string attribute, ClassIDType classID, PPtr<MonoScript> script)
        {
            curve = new List<PPtrKeyframe>();
            this.attribute = attribute;
            this.path = path;
            this.classID = (int)classID;
            this.script = script;
            flags = 0;
        }

        public PPtrCurve(ref FieldReader f)
        {
            curve = f.List("curve", static (ref FieldReader e) => new PPtrKeyframe(ref e));
            attribute = f.String("attribute");
            path = f.String("path");
            classID = f.Int32("classID");
            script = f.PPtr<MonoScript>("script");
            if (f.Has("flags"))
                flags = f.Int32("flags");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            YAMLMappingNode node = new YAMLMappingNode();
            node.Add(nameof(curve), curve.ExportYAML(version));
            node.Add(nameof(attribute), attribute);
            node.Add(nameof(path), path);
            node.Add(nameof(classID), (classID).ToString());
            node.Add(nameof(script), script.ExportYAML(version));
            node.Add(nameof(flags), flags);
            return node;
        }

        public override bool Equals(object obj)
        {
            if (obj is PPtrCurve pptrCurve)
            {
                return attribute == pptrCurve.attribute && path == pptrCurve.path && classID == pptrCurve.classID
                    && script.m_FileID == pptrCurve.script.m_FileID && script.m_PathID == pptrCurve.script.m_PathID;
            }
            return false;
        }

        public override int GetHashCode()
        {
            return System.HashCode.Combine(attribute, path, classID, script.m_FileID, script.m_PathID);
        }
    }
}
