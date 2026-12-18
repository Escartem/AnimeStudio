using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio
{
    public class StreamedClip
    {
        public uint[] data;
        public uint curveCount;
        public StreamedClip() { }

        public StreamedClip(ref FieldReader f)
        {
            data = f.Array<uint>("data");
            curveCount = (uint)f.Integer("curveCount");
            // since 2022.3, sprites and integers, they come after the others in the stream
            if (f.Has("discreteCurveCount"))
                curveCount += (uint)f.Integer("discreteCurveCount");
        }

        public static StreamedClip ParseGI(ObjectReader reader)
        {
            var streamedClipCount = (int)reader.ReadUInt64();
            var streamedClipOffset = reader.Position + reader.ReadInt64();
            var streamedClipCurveCount = (uint)reader.ReadUInt64();
            if (streamedClipOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            var pos = reader.Position;
            reader.Position = streamedClipOffset;

            var streamedClip = new StreamedClip()
            {
                data = reader.ReadUInt32Array(streamedClipCount),
                curveCount = streamedClipCurveCount
            };

            reader.Position = pos;

            return streamedClip;
        }

        public class StreamedCurveKey
        {
            public int index;
            public float[] coeff;

            public float value;
            public float outSlope;
            public float inSlope;

            public StreamedCurveKey(EndianBinaryReader reader)
            {
                index = reader.ReadInt32();
                coeff = reader.ReadSingleArray(4);

                outSlope = coeff[2];
                value = coeff[3];
            }

            public float CalculateNextInSlope(float dx, StreamedCurveKey rhs)
            {
                //Stepped
                if (coeff[0] == 0f && coeff[1] == 0f && coeff[2] == 0f)
                {
                    return float.PositiveInfinity;
                }

                dx = Math.Max(dx, 0.0001f);
                var dy = rhs.value - value;
                var length = 1.0f / (dx * dx);
                var d1 = outSlope * dx;
                var d2 = dy + dy + dy - d1 - d1 - coeff[1] / length;
                return d2 / dx;
            }
        }

        public class StreamedFrame
        {
            public float time;
            public List<StreamedCurveKey> keyList;

            public StreamedFrame(EndianBinaryReader reader)
            {
                time = reader.ReadSingle();

                int numKeys = reader.ReadInt32();
                keyList = new List<StreamedCurveKey>();
                for (int i = 0; i < numKeys; i++)
                {
                    keyList.Add(new StreamedCurveKey(reader));
                }
            }
        }

        public List<StreamedFrame> ReadFrames()
        {
            var frameList = new List<StreamedFrame>();
            var buffer = new byte[data.Length * 4];
            Buffer.BlockCopy(data, 0, buffer, 0, buffer.Length);
            using (var reader = new EndianBinaryReader(new MemoryStream(buffer), EndianType.LittleEndian))
            {
                while (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    frameList.Add(new StreamedFrame(reader));
                }
            }
            return frameList;
        }
    }

    public class DenseClip
    {
        public int m_FrameCount;
        public uint m_CurveCount;
        public float m_SampleRate;
        public float m_BeginTime;
        public float[] m_SampleArray;

        public DenseClip() { }

        // there are up to two frames after the end, the clip would be longer with them
        public void Process(float stop, out float[] values, out float[] times)
        {
            const float SameTime = 1e-4f;

            var count = (int)m_CurveCount;
            values = m_SampleArray;
            times = new float[count > 0 ? Math.Clamp(m_FrameCount, 0, values.Length / count) : 0];
            for (var i = 0; i < times.Length; i++)
                times[i] = m_BeginTime + i / m_SampleRate;

            var last = Array.FindIndex(times, x => x > stop - SameTime);
            if (last < 0 || times[0] > stop + SameTime)
                return;
            if (times[last] > stop + SameTime)
            {
                var amount = (stop - times[last - 1]) * m_SampleRate;
                values = values.AsSpan(0, (last + 1) * count).ToArray();
                for (var i = last * count; i < values.Length; i++)
                    values[i] = values[i - count] + (values[i] - values[i - count]) * amount;
            }
            Array.Resize(ref times, last + 1);
            times[last] = stop;
        }

        public DenseClip(ref FieldReader f)
        {
            m_FrameCount = f.Int32("m_FrameCount");
            m_CurveCount = f.UInt32("m_CurveCount");
            m_SampleRate = f.Single("m_SampleRate");
            m_BeginTime = f.Single("m_BeginTime");
            m_SampleArray = f.Array<float>("m_SampleArray");
        }

        public static DenseClip ParseGI(ObjectReader reader)
        {
            var denseClip = new DenseClip();

            denseClip.m_FrameCount = reader.ReadInt32();
            denseClip.m_CurveCount = reader.ReadUInt32();
            denseClip.m_SampleRate = reader.ReadSingle();
            denseClip.m_BeginTime = reader.ReadSingle();

            var denseClipCount = (int)reader.ReadUInt64();
            var denseClipOffset = reader.Position + reader.ReadInt64();
            if (denseClipOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            var pos = reader.Position;
            reader.Position = denseClipOffset;

            denseClip.m_SampleArray = reader.ReadSingleArray(denseClipCount);

            reader.Position = pos;

            return denseClip;
        }
    }

    public class ACLDenseClip : DenseClip
    {
        public int m_ACLType;
        public byte[] m_ACLArray;
        public float m_PositionFactor;
        public float m_EulerFactor;
        public float m_ScaleFactor;
        public float m_FloatFactor;
        public uint m_nPositionCurves;
        public uint m_nRotationCurves;
        public uint m_nEulerCurves;
        public uint m_nScaleCurves;
        public uint m_nGenericCurves;

        public ACLDenseClip(ref FieldReader f) : base(ref f)
        {
            m_ACLType = f.Int32("m_ACLType");
            // Ex Astris has the data last, Endfield first
            if (f.Has("m_nGenericCurves"))
            {
                ReadCurveCounts(ref f);
                m_nGenericCurves = f.UInt32("m_nGenericCurves");
                ReadFactors(ref f);
                m_ACLArray = f.Bytes("m_ACLArray");
            }
            else
            {
                m_ACLArray = f.Bytes("m_ACLArray");
                ReadFactors(ref f);
                ReadCurveCounts(ref f);
            }
            Process();
        }

        private void ReadCurveCounts(ref FieldReader f)
        {
            m_nPositionCurves = f.UInt32("m_nPositionCurves");
            m_nRotationCurves = f.UInt32("m_nRotationCurves");
            m_nEulerCurves = f.UInt32("m_nEulerCurves");
            m_nScaleCurves = f.UInt32("m_nScaleCurves");
        }

        private void ReadFactors(ref FieldReader f)
        {
            m_PositionFactor = f.Single("m_PositionFactor");
            m_EulerFactor = f.Single("m_EulerFactor");
            m_ScaleFactor = f.Single("m_ScaleFactor");
            m_FloatFactor = f.Single("m_FloatFactor");
        }

        private void Process()
        {
            if (m_ACLType == 0 || !m_SampleArray.IsNullOrEmpty())
            {
                return;
            }

            var sampleArray = new List<float>();

            var size = m_ACLType >> 2;
            if (m_FrameCount > 0 && (size == 0 || m_FrameCount * (long)m_CurveCount * size > m_ACLArray.Length * 2L))
                throw new InvalidDataException($"{m_FrameCount} frames of {m_CurveCount} curves in {m_ACLArray.Length} bytes");
            var aclSpan = m_ACLArray.ToUInt4Array().AsSpan();

            for (int i = 0; i < m_FrameCount; i++)
            {
                var index = i * (int)(m_CurveCount * size);
                for (int j = 0; j < m_nPositionCurves; j++)
                {
                    sampleArray.Add(ReadCurve(aclSpan, m_PositionFactor, ref index));
                }
                for (int j = 0; j < m_nRotationCurves; j++)
                {
                    sampleArray.Add(ReadCurve(aclSpan, 1.0f, ref index));
                }
                for (int j = 0; j < m_nEulerCurves; j++)
                {
                    sampleArray.Add(ReadCurve(aclSpan, m_EulerFactor, ref index));
                }
                for (int j = 0; j < m_nScaleCurves; j++)
                {
                    sampleArray.Add(ReadCurve(aclSpan, m_ScaleFactor, ref index));
                }
                var m_nFloatCurves = m_CurveCount - (m_nPositionCurves + m_nRotationCurves + m_nEulerCurves + m_nScaleCurves + m_nGenericCurves);
                for (int j = 0; j < m_nFloatCurves; j++)
                {
                    sampleArray.Add(ReadCurve(aclSpan, m_FloatFactor, ref index));
                }
            }

            m_SampleArray = sampleArray.ToArray();
        }

        private float ReadCurve(Span<byte> aclSpan, float curveFactor, ref int curveIndex)
        {
            var buffer = (stackalloc byte[8]);

            var curveSize = m_ACLType >> 2;
            var factor = (float)((1 << m_ACLType) - 1);

            aclSpan.Slice(curveIndex, curveSize).CopyTo(buffer);
            var temp = buffer.ToArray().ToUInt8Array(0, curveSize);
            buffer.Clear();
            temp.CopyTo(buffer);

            float curve;
            var value = BitConverter.ToUInt64(buffer);
            if (value != 0)
            {
                curve = ((value / factor) - 0.5f) * 2;
            }
            else
            {
                curve = -1.0f;
            }

            curve *= curveFactor;
            curveIndex += curveSize;

            return curve;
        }
    }

    public class ConstantClip
    {
        public float[] data;
        public ConstantClip() { }

        public ConstantClip(ref FieldReader f)
        {
            data = f.Array<float>("data");
        }

        public static ConstantClip ParseGI(ObjectReader reader)
        {
            var constantClipCount = (int)reader.ReadUInt64();
            var constantClipOffset = reader.Position + reader.ReadInt64();
            if (constantClipOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            var pos = reader.Position;
            reader.Position = constantClipOffset;

            var constantClip = new ConstantClip();
            constantClip.data = reader.ReadSingleArray(constantClipCount);

            reader.Position = pos;

            return constantClip;
        }
    }

    public class ValueConstant
    {
        public uint m_ID;
        public uint m_TypeID;
        public uint m_Type;
        public uint m_Index;

        public ValueConstant(ref FieldReader f)
        {
            m_ID = f.UInt32("m_ID");
            if (f.Has("m_TypeID"))
                m_TypeID = f.UInt32("m_TypeID");
            m_Type = f.UInt32("m_Type");
            m_Index = f.UInt32("m_Index");
        }
    }

    public class ValueArrayConstant
    {
        public List<ValueConstant> m_ValueArray;

        public ValueArrayConstant(ref FieldReader f)
        {
            m_ValueArray = f.List("m_ValueArray", static (ref FieldReader e) => new ValueConstant(ref e));
        }
    }

    public class Clip
    {
        public ACLClip m_ACLClip = new EmptyACLClip();
        public StreamedClip m_StreamedClip;
        public DenseClip m_DenseClip;
        public ConstantClip m_ConstantClip;
        public ValueArrayConstant m_Binding;
        public Clip() { }

        public Clip(ref FieldReader f)
        {
            m_StreamedClip = f.Struct("m_StreamedClip", static (ref FieldReader s) => new StreamedClip(ref s));
            m_DenseClip = f.Struct("m_DenseClip", static (ref FieldReader s) => s.Has("m_ACLType") ? new ACLDenseClip(ref s) : new DenseClip(ref s));
            // Star Rail has it before the constant clip, the others after
            var aclFirst = f.Has("m_AclClip");
            if (aclFirst)
                m_ACLClip = ACLClip.Read(ref f);
            if (f.Has("m_ConstantClip"))
                m_ConstantClip = f.Struct("m_ConstantClip", static (ref FieldReader s) => new ConstantClip(ref s));
            if (!aclFirst)
                m_ACLClip = ACLClip.Read(ref f);
            if (f.Has("m_Binding"))
                m_Binding = f.OffsetPtr("m_Binding", static (ref FieldReader s) => new ValueArrayConstant(ref s));
        }

        public static Clip ParseGI(ObjectReader reader)
        {
            var clipOffset = reader.Position + reader.ReadInt64();
            if (clipOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            var pos = reader.Position;
            reader.Position = clipOffset;

            var clip = new Clip();
            clip.m_StreamedClip = StreamedClip.ParseGI(reader);
            clip.m_DenseClip = DenseClip.ParseGI(reader);
            clip.m_ConstantClip = ConstantClip.ParseGI(reader);
            var aclClip = new GIACLClip();
            aclClip.Read(reader);
            clip.m_ACLClip = aclClip;

            reader.Position = pos;

            return clip;
        }

        public AnimationClipBindingConstant ConvertValueArrayToGenericBinding()
        {
            var bindings = new AnimationClipBindingConstant();
            var genericBindings = new List<GenericBinding>();
            var values = m_Binding;
            for (int i = 0; i < values.m_ValueArray.Count;)
            {
                var curveID = values.m_ValueArray[i].m_ID;
                var curveTypeID = values.m_ValueArray[i].m_TypeID;
                var binding = new GenericBinding();
                genericBindings.Add(binding);
                if (curveTypeID == 4174552735) //CRC(PositionX))
                {
                    binding.path = curveID;
                    binding.attribute = 1; //kBindTransformPosition
                    binding.typeID = ClassIDType.Transform;
                    i += 3;
                }
                else if (curveTypeID == 2211994246) //CRC(QuaternionX))
                {
                    binding.path = curveID;
                    binding.attribute = 2; //kBindTransformRotation
                    binding.typeID = ClassIDType.Transform;
                    i += 4;
                }
                else if (curveTypeID == 1512518241) //CRC(ScaleX))
                {
                    binding.path = curveID;
                    binding.attribute = 3; //kBindTransformScale
                    binding.typeID = ClassIDType.Transform;
                    i += 3;
                }
                else
                {
                    binding.typeID = ClassIDType.Animator;
                    binding.path = 0;
                    binding.attribute = curveID;
                    i++;
                }
            }
            bindings.genericBindings = genericBindings;
            return bindings;
        }
    }

    public class ValueDelta
    {
        public float m_Start;
        public float m_Stop;

        public ValueDelta(ref FieldReader f)
        {
            m_Start = f.Single("m_Start");
            m_Stop = f.Single("m_Stop");
        }

        public ValueDelta(ObjectReader reader)
        {
            m_Start = reader.ReadSingle();
            m_Stop = reader.ReadSingle();
        }
    }

    public class ClipMuscleConstant : IYAMLExportable
    {
        public HumanPose m_DeltaPose;
        public XForm m_StartX;
        public XForm m_StopX;
        public XForm m_LeftFootStartX;
        public XForm m_RightFootStartX;
        public XForm m_MotionStartX;
        public XForm m_MotionStopX;
        public Vector3 m_AverageSpeed;
        public Clip m_Clip;
        public float m_StartTime;
        public float m_StopTime;
        public float m_OrientationOffsetY;
        public float m_Level;
        public float m_CycleOffset;
        public float m_AverageAngularSpeed;
        public int[] m_IndexArray;
        public List<ValueDelta> m_ValueArrayDelta;
        public float[] m_ValueArrayReferencePose;
        public bool m_Mirror;
        public bool m_LoopTime;
        public bool m_LoopBlend;
        public bool m_LoopBlendOrientation;
        public bool m_LoopBlendPositionY;
        public bool m_LoopBlendPositionXZ;
        public bool m_StartAtOrigin;
        public bool m_KeepOriginalOrientation;
        public bool m_KeepOriginalPositionY;
        public bool m_KeepOriginalPositionXZ;
        public bool m_HeightFromFeet;
        public bool m_ReducedDeltaValue;
        public ClipMuscleConstant() { }

        public ClipMuscleConstant(ref FieldReader f)
        {
            // no human pose and feet in Love and Deepspace
            if (f.Has("m_DeltaPose"))
                m_DeltaPose = f.Struct("m_DeltaPose", static (ref FieldReader s) => new HumanPose(ref s));
            m_StartX = f.Struct("m_StartX", XFormFields.Read);
            if (f.Has("m_StopX"))
                m_StopX = f.Struct("m_StopX", XFormFields.Read);
            if (f.Has("m_LeftFootStartX"))
            {
                m_LeftFootStartX = f.Struct("m_LeftFootStartX", XFormFields.Read);
                m_RightFootStartX = f.Struct("m_RightFootStartX", XFormFields.Read);
            }
            if (f.Has("m_MotionStartX"))
            {
                m_MotionStartX = f.Struct("m_MotionStartX", XFormFields.Read);
                m_MotionStopX = f.Struct("m_MotionStopX", XFormFields.Read);
            }
            m_AverageSpeed = f.Vector3("m_AverageSpeed");
            m_Clip = f.OffsetPtr("m_Clip", static (ref FieldReader s) => new Clip(ref s));
            m_StartTime = f.Single("m_StartTime");
            m_StopTime = f.Single("m_StopTime");
            m_OrientationOffsetY = f.Single("m_OrientationOffsetY");
            m_Level = f.Single("m_Level");
            m_CycleOffset = f.Single("m_CycleOffset");
            m_AverageAngularSpeed = f.Single("m_AverageAngularSpeed");
            m_IndexArray = f.Integers("m_IndexArray");
            m_ValueArrayDelta = f.List("m_ValueArrayDelta", static (ref FieldReader e) => new ValueDelta(ref e));
            if (f.Has("m_ValueArrayReferencePose"))
                m_ValueArrayReferencePose = f.Array<float>("m_ValueArrayReferencePose");
            m_Mirror = f.Bool("m_Mirror");
            if (f.Has("m_LoopTime"))
                m_LoopTime = f.Bool("m_LoopTime");
            m_LoopBlend = f.Bool("m_LoopBlend");
            m_LoopBlendOrientation = f.Bool("m_LoopBlendOrientation");
            m_LoopBlendPositionY = f.Bool("m_LoopBlendPositionY");
            m_LoopBlendPositionXZ = f.Bool("m_LoopBlendPositionXZ");
            if (f.Has("m_StartAtOrigin"))
                m_StartAtOrigin = f.Bool("m_StartAtOrigin");
            m_KeepOriginalOrientation = f.Bool("m_KeepOriginalOrientation");
            m_KeepOriginalPositionY = f.Bool("m_KeepOriginalPositionY");
            m_KeepOriginalPositionXZ = f.Bool("m_KeepOriginalPositionXZ");
            m_HeightFromFeet = f.Bool("m_HeightFromFeet");
            if (f.Has("m_ReducedDeltaValue"))
                m_ReducedDeltaValue = f.Bool("m_ReducedDeltaValue");
        }

        public static ClipMuscleConstant ParseGI(ObjectReader reader)
        {
            var version = reader.version;
            var clipMuscleConstant = new ClipMuscleConstant();

            clipMuscleConstant.m_DeltaPose = HumanPose.ParseGI(reader);
            clipMuscleConstant.m_StartX = reader.ReadXForm4();
            clipMuscleConstant.m_StopX = reader.ReadXForm4();
            clipMuscleConstant.m_LeftFootStartX = reader.ReadXForm4();
            clipMuscleConstant.m_RightFootStartX = reader.ReadXForm4();

            clipMuscleConstant.m_AverageSpeed = (Vector3)reader.ReadVector4();

            clipMuscleConstant.m_Clip = Clip.ParseGI(reader);

            clipMuscleConstant.m_StartTime = reader.ReadSingle();
            clipMuscleConstant.m_StopTime = reader.ReadSingle();
            clipMuscleConstant.m_OrientationOffsetY = reader.ReadSingle();
            clipMuscleConstant.m_Level = reader.ReadSingle();
            clipMuscleConstant.m_CycleOffset = reader.ReadSingle();
            clipMuscleConstant.m_AverageAngularSpeed = reader.ReadSingle();

            clipMuscleConstant.m_IndexArray = reader.ReadInt16Array(0xC8).Select(x => (int)x).ToArray();

            var valueArrayDeltaCount = (int)reader.ReadUInt64();
            var valueArrayDeltaOffset = reader.Position + reader.ReadInt64();

            if (valueArrayDeltaOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            var valueArrayReferencePoseCount = (int)reader.ReadUInt64();
            var valueArrayReferencePoseOffset = reader.Position + reader.ReadInt64();

            if (valueArrayReferencePoseOffset > reader.Length)
            {
                throw new IOException("Offset outside of range");
            }

            clipMuscleConstant.m_Mirror = reader.ReadBoolean();
            clipMuscleConstant.m_LoopTime = reader.ReadBoolean();
            clipMuscleConstant.m_LoopBlend = reader.ReadBoolean();
            clipMuscleConstant.m_LoopBlendOrientation = reader.ReadBoolean();
            clipMuscleConstant.m_LoopBlendPositionY = reader.ReadBoolean();
            clipMuscleConstant.m_LoopBlendPositionXZ = reader.ReadBoolean();
            clipMuscleConstant.m_StartAtOrigin = reader.ReadBoolean();
            clipMuscleConstant.m_KeepOriginalOrientation = reader.ReadBoolean();
            clipMuscleConstant.m_KeepOriginalPositionY = reader.ReadBoolean();
            clipMuscleConstant.m_KeepOriginalPositionXZ = reader.ReadBoolean();
            clipMuscleConstant.m_HeightFromFeet = reader.ReadBoolean();
            reader.AlignStream();

            if (valueArrayDeltaCount > 0)
            {
                reader.Position = valueArrayDeltaOffset;
                clipMuscleConstant.m_ValueArrayDelta = new List<ValueDelta>();
                for (int i = 0; i < valueArrayDeltaCount; i++)
                {
                    clipMuscleConstant.m_ValueArrayDelta.Add(new ValueDelta(reader));
                }
            }

            if (valueArrayReferencePoseCount > 0)
            {
                reader.Position = valueArrayReferencePoseOffset;
                clipMuscleConstant.m_ValueArrayReferencePose = reader.ReadSingleArray(valueArrayReferencePoseCount);
            }

            return clipMuscleConstant;
        }
        public YAMLNode ExportYAML(int[] version)
        {
            var node = new YAMLMappingNode();
            node.AddSerializedVersion(ToSerializedVersion(version));
            node.Add(nameof(m_StartTime), m_StartTime);
            node.Add(nameof(m_StopTime), m_StopTime);
            node.Add(nameof(m_OrientationOffsetY), m_OrientationOffsetY);
            node.Add(nameof(m_Level), m_Level);
            node.Add(nameof(m_CycleOffset), m_CycleOffset);
            node.Add(nameof(m_LoopTime), m_LoopTime);
            node.Add(nameof(m_LoopBlend), m_LoopBlend);
            node.Add(nameof(m_LoopBlendOrientation), m_LoopBlendOrientation);
            node.Add(nameof(m_LoopBlendPositionY), m_LoopBlendPositionY);
            node.Add(nameof(m_LoopBlendPositionXZ), m_LoopBlendPositionXZ);
            node.Add(nameof(m_KeepOriginalOrientation), m_KeepOriginalOrientation);
            node.Add(nameof(m_KeepOriginalPositionY), m_KeepOriginalPositionY);
            node.Add(nameof(m_KeepOriginalPositionXZ), m_KeepOriginalPositionXZ);
            node.Add(nameof(m_HeightFromFeet), m_HeightFromFeet);
            node.Add(nameof(m_Mirror), m_Mirror);
            return node;
        }
        private int ToSerializedVersion(int[] version)
        {
            if (version[0] > 5 || (version[0] == 5 && version[1] >= 6))
            {
                return 3;
            }
            else if (version[0] > 4 || (version[0] == 4 && version[1] >= 3))
            {
                return 2;
            }
            return 1;
        }
    }
}
