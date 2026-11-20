using System;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    public class GenericBinding : IYAMLExportable
    {
        public int[] version;
        public uint path;
        public uint attribute;
        public PPtr<Object> script;
        public ClassIDType typeID;
        public byte customType;
        public byte isPPtrCurve;
        public byte isIntCurve;

        public GenericBinding() { }

        public GenericBinding(ref FieldReader f)
        {
            version = f.Object.version;
            path = f.UInt32("path");
            attribute = f.UInt32("attribute");
            script = f.PPtr<Object>("script");
            typeID = (ClassIDType)f.Integer(f.Has("typeID") ? "typeID" : "classID");
            customType = f.Byte("customType");
            isPPtrCurve = f.Byte("isPPtrCurve");
            if (f.Has("isIntCurve"))
                isIntCurve = f.Byte("isIntCurve");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.Add(nameof(path), path);
            node.Add(nameof(attribute), attribute);
            node.Add(nameof(script), script.ExportYAML(version));
            node.Add("classID", ((int)typeID).ToString());
            node.Add(nameof(customType), customType);
            node.Add(nameof(isPPtrCurve), isPPtrCurve);
            return node;
        }
    }

    public class AnimationClipBindingConstant : IYAMLExportable
    {
        public List<GenericBinding> genericBindings;
        public List<PPtr<Object>> pptrCurveMapping;

        public AnimationClipBindingConstant() { }

        public AnimationClipBindingConstant(ref FieldReader f)
        {
            genericBindings = f.List("genericBindings", static (ref FieldReader e) => new GenericBinding(ref e));
            pptrCurveMapping = f.PPtrList<Object>("pptrCurveMapping");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.Add(nameof(genericBindings), genericBindings.ExportYAML(version));
            node.Add(nameof(pptrCurveMapping), pptrCurveMapping.ExportYAML(version));
            return node;
        }

        public GenericBinding FindBinding(int index)
        {
            int curves = 0;
            foreach (var b in genericBindings)
            {
                if (b.typeID == ClassIDType.Transform)
                {
                    switch (b.attribute)
                    {
                        case 1: //kBindTransformPosition
                        case 3: //kBindTransformScale
                        case 4: //kBindTransformEuler
                            curves += 3;
                            break;
                        case 2: //kBindTransformRotation
                            curves += 4;
                            break;
                        default:
                            curves += 1;
                            break;
                    }
                }
                else
                {
                    curves += 1;
                }
                if (curves > index)
                {
                    return b;
                }
            }

            return null;
        }
    }

    public class AnimationEvent : IYAMLExportable
    {
        public float time;
        public string functionName;
        public string data;
        public PPtr<Object> objectReferenceParameter;
        public float floatParameter;
        public int intParameter;
        public int messageOptions;
        public int hashCodeType;

        public AnimationEvent(ref FieldReader f)
        {
            time = f.Single("time");
            functionName = f.String("functionName");
            data = f.String("data");
            objectReferenceParameter = f.PPtr<Object>("objectReferenceParameter");
            floatParameter = f.Single("floatParameter");
            if (f.Has("intParameter"))
                intParameter = f.Int32("intParameter");
            messageOptions = f.Int32("messageOptions");
            if (f.Has("hashCodeType"))
                hashCodeType = f.Int32("hashCodeType");
        }

        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.Add(nameof(time), time);
            node.Add(nameof(functionName), functionName);
            node.Add(nameof(data), data);
            node.Add(nameof(objectReferenceParameter), objectReferenceParameter.ExportYAML(version));
            node.Add(nameof(floatParameter), floatParameter);
            node.Add(nameof(intParameter), intParameter);
            node.Add(nameof(messageOptions), messageOptions);
            return node;
        }
    }

    public enum AnimationType
    {
        Legacy = 1,
        Generic = 2,
        Humanoid = 3
    };

    public sealed class AnimationClip : NamedObject
    {
        public AnimationType m_AnimationType;
        public bool m_Legacy;
        public bool m_Compressed;
        public bool m_UseHighQualityCurve;
        public List<QuaternionCurve> m_RotationCurves;
        public List<CompressedAnimationCurve> m_CompressedRotationCurves;
        public List<Vector3Curve> m_EulerCurves;
        public List<Vector3Curve> m_PositionCurves;
        public List<Vector3Curve> m_ScaleCurves;
        public List<FloatCurve> m_FloatCurves;
        public List<PPtrCurve> m_PPtrCurves;
        public float m_SampleRate;
        public int m_WrapMode;
        public AABB m_Bounds;
        public uint m_MuscleClipSize;
        public ClipMuscleConstant m_MuscleClip;
        public AnimationClipBindingConstant m_ClipBindingConstant;
        public AnimClipAclCompressedBuffer m_AclCompressedBuffer;
        public List<AnimationEvent> m_Events;
        public StreamingInfo m_StreamData;

        public AnimationClip(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            if (f.Has("m_AnimationType"))
            {
                m_AnimationType = (AnimationType)f.Int32("m_AnimationType");
                m_Legacy = m_AnimationType == AnimationType.Legacy;
            }
            else
            {
                m_Legacy = !f.Has("m_Legacy") || f.Bool("m_Legacy");
            }
            m_Compressed = f.Bool("m_Compressed");
            if (f.Has("m_UseHighQualityCurve"))
                m_UseHighQualityCurve = f.Bool("m_UseHighQualityCurve");
            m_RotationCurves = f.List("m_RotationCurves", static (ref FieldReader e) => new QuaternionCurve(ref e));
            m_CompressedRotationCurves = f.List("m_CompressedRotationCurves", static (ref FieldReader e) => new CompressedAnimationCurve(ref e));
            if (f.Has("m_EulerCurves"))
                m_EulerCurves = f.List("m_EulerCurves", static (ref FieldReader e) => new Vector3Curve(ref e));
            m_PositionCurves = f.List("m_PositionCurves", static (ref FieldReader e) => new Vector3Curve(ref e));
            m_ScaleCurves = f.List("m_ScaleCurves", static (ref FieldReader e) => new Vector3Curve(ref e));
            m_FloatCurves = f.List("m_FloatCurves", static (ref FieldReader e) => new FloatCurve(ref e));
            if (f.Has("m_PPtrCurves"))
                m_PPtrCurves = f.List("m_PPtrCurves", static (ref FieldReader e) => new PPtrCurve(ref e));
            m_SampleRate = f.Single("m_SampleRate");
            m_WrapMode = f.Int32("m_WrapMode");
            if (f.Has("m_Bounds"))
                m_Bounds = f.Struct("m_Bounds", static (ref FieldReader s) => new AABB(ref s));
            if (f.Has("m_MuscleClip"))
            {
                m_MuscleClipSize = f.UInt32("m_MuscleClipSize");
                if (f.TypeOf("m_MuscleClip") == "TypelessData")
                    ReadPackedMuscleClip(ref f);
                else
                    m_MuscleClip = f.Struct("m_MuscleClip", static (ref FieldReader s) => new ClipMuscleConstant(ref s));
            }
            if (f.Has("m_ClipBindingConstant"))
                m_ClipBindingConstant = f.Struct("m_ClipBindingConstant", static (ref FieldReader s) => new AnimationClipBindingConstant(ref s));
            if (f.Has("m_AclCompressedBuffer"))
                m_AclCompressedBuffer = f.Struct("m_AclCompressedBuffer", static (ref FieldReader s) => new AnimClipAclCompressedBuffer(ref s));
            m_Events = f.List("m_Events", static (ref FieldReader e) => new AnimationEvent(ref e));
            if (f.Has("m_StreamData"))
            {
                m_StreamData = f.Struct("m_StreamData", static (ref FieldReader s) => new StreamingInfo(ref s));
                ReadStreamedData();
            }
        }

        // GI 4.0 and up, the clip as the game has it in memory
        private void ReadPackedMuscleClip(ref FieldReader f)
        {
            var reader = f.Raw("m_MuscleClip");
            m_MuscleClipSize = reader.ReadUInt32();
            var end = reader.Position + m_MuscleClipSize;
            if (m_MuscleClipSize > 0)
                m_MuscleClip = ClipMuscleConstant.ParseGI(reader);
            reader.Position = end;
            reader.AlignStream();
        }

        private void ReadStreamedData()
        {
            if (string.IsNullOrEmpty(m_StreamData.path))
                return;
            var streamed = new ResourceReader(m_StreamData.path, assetsFile, m_StreamData.offset, m_StreamData.size);
            switch (m_MuscleClip?.m_Clip?.m_ACLClip)
            {
                case GIACLClip aclClip:
                    using (var ms = new MemoryStream())
                    {
                        ms.Write(aclClip.m_DatabaseData);
                        ms.Write(streamed.GetData());
                        ms.AlignStream();
                        aclClip.m_DatabaseData = ms.ToArray();
                    }
                    break;
                case ZZZACLClip aclClip:
                    aclClip.m_DatabaseData = streamed.GetData();
                    break;
            }
        }
    }
}
