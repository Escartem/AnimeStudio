using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio
{
    public class HumanPoseMask
    {
        public uint word0;
        public uint word1;
        public uint word2;

        public HumanPoseMask(ref FieldReader f)
        {
            word0 = f.UInt32("word0");
            word1 = f.UInt32("word1");
            // since 5.2
            if (f.Has("word2"))
                word2 = f.UInt32("word2");
        }
    }

    public class SkeletonMaskElement
    {
        public uint m_PathHash;
        public float m_Weight;

        public SkeletonMaskElement(ref FieldReader f)
        {
            m_PathHash = f.UInt32("m_PathHash");
            m_Weight = f.Single("m_Weight");
        }
    }

    public class SkeletonMask
    {
        public List<SkeletonMaskElement> m_Data;

        public SkeletonMask(ref FieldReader f)
        {
            m_Data = f.List("m_Data", static (ref FieldReader e) => new SkeletonMaskElement(ref e));
        }
    }

    public class LayerConstant
    {
        public uint m_StateMachineIndex;
        public uint m_StateMachineMotionSetIndex;
        public HumanPoseMask m_BodyMask;
        public SkeletonMask m_SkeletonMask;
        public uint m_Binding;
        public int m_LayerBlendingMode;
        public float m_DefaultWeight;
        public bool m_IKPass;
        public bool m_SyncedLayerAffectsTiming;

        public LayerConstant(ref FieldReader f)
        {
            m_StateMachineIndex = f.UInt32("m_StateMachineIndex");
            // renamed in 2018
            m_StateMachineMotionSetIndex = f.UInt32(f.Has("m_StateMachineMotionSetIndex") ? "m_StateMachineMotionSetIndex" : "m_StateMachineSynchronizedLayerIndex");
            m_BodyMask = f.Struct("m_BodyMask", static (ref FieldReader s) => new HumanPoseMask(ref s));
            m_SkeletonMask = f.OffsetPtr("m_SkeletonMask", static (ref FieldReader s) => new SkeletonMask(ref s));
            m_Binding = f.UInt32("m_Binding");
            m_LayerBlendingMode = f.Int32("(int&)m_LayerBlendingMode");
            if (f.Has("m_DefaultWeight"))
                m_DefaultWeight = f.Single("m_DefaultWeight");
            m_IKPass = f.Bool("m_IKPass");
            if (f.Has("m_SyncedLayerAffectsTiming"))
                m_SyncedLayerAffectsTiming = f.Bool("m_SyncedLayerAffectsTiming");
        }
    }

    public class ConditionConstant
    {
        public uint m_ConditionMode;
        public uint m_EventID;
        public float m_EventThreshold;
        public float m_ExitTime;

        public ConditionConstant(ref FieldReader f)
        {
            m_ConditionMode = f.UInt32("m_ConditionMode");
            m_EventID = f.UInt32("m_EventID");
            m_EventThreshold = f.Single("m_EventThreshold");
            m_ExitTime = f.Single("m_ExitTime");
        }
    }

    public class TransitionConstant
    {
        public List<ConditionConstant> m_ConditionConstantArray;
        public uint m_DestinationState;
        public uint m_FullPathID;
        public uint m_ID;
        public uint m_UserID;
        public float m_TransitionDuration;
        public float m_TransitionOffset;
        public float m_ExitTime;
        public bool m_HasExitTime;
        public bool m_HasFixedDuration;
        public int m_InterruptionSource;
        public bool m_OrderedInterruption;
        public bool m_Atomic;
        public bool m_CanTransitionToSelf;
        // ZZZ fields
        public float m_AutoTransitionOffsetValue;
        public float m_AutoTransitionOffsetRatio;
        public int m_FrameCount;
        public int m_TransitionOffsetCount;
        public int m_TotalFramesSrc;
        public int m_TotalFramesDest;
        public bool m_UseFrameCount;
        public bool m_AutoTransitionOffset;
        public bool m_ListenTransition;

        public TransitionConstant(ref FieldReader f)
        {
            m_ConditionConstantArray = f.OffsetPtrList("m_ConditionConstantArray", static (ref FieldReader e) => new ConditionConstant(ref e));
            m_DestinationState = f.UInt32("m_DestinationState");
            if (f.Has("m_FullPathID"))
                m_FullPathID = f.UInt32("m_FullPathID");
            m_ID = f.UInt32("m_ID");
            m_UserID = f.UInt32("m_UserID");
            m_TransitionDuration = f.Single("m_TransitionDuration");
            m_TransitionOffset = f.Single("m_TransitionOffset");
            if (f.Has("m_AutoTransitionOffsetValue"))
                m_AutoTransitionOffsetValue = f.Single("m_AutoTransitionOffsetValue");
            if (f.Has("m_AutoTransitionOffsetRatio"))
                m_AutoTransitionOffsetRatio = f.Single("m_AutoTransitionOffsetRatio");
            if (f.Has("m_ExitTime"))
                m_ExitTime = f.Single("m_ExitTime");
            if (f.Has("m_FrameCount"))
                m_FrameCount = f.Int32("m_FrameCount");
            if (f.Has("m_TransitionOffsetCount"))
                m_TransitionOffsetCount = f.Int32("m_TransitionOffsetCount");
            if (f.Has("m_TotalFramesSrc"))
                m_TotalFramesSrc = f.Int32("m_TotalFramesSrc");
            if (f.Has("m_TotalFramesDest"))
                m_TotalFramesDest = f.Int32("m_TotalFramesDest");
            if (f.Has("m_HasExitTime"))
                m_HasExitTime = f.Bool("m_HasExitTime");
            if (f.Has("m_UseFrameCount"))
                m_UseFrameCount = f.Bool("m_UseFrameCount");
            if (f.Has("m_HasFixedDuration"))
                m_HasFixedDuration = f.Bool("m_HasFixedDuration");
            if (f.Has("m_AutoTransitionOffset"))
                m_AutoTransitionOffset = f.Bool("m_AutoTransitionOffset");
            if (f.Has("m_InterruptionSource"))
                m_InterruptionSource = f.Int32("m_InterruptionSource");
            if (f.Has("m_OrderedInterruption"))
                m_OrderedInterruption = f.Bool("m_OrderedInterruption");
            if (f.Has("m_Atomic"))
                m_Atomic = f.Bool("m_Atomic");
            if (f.Has("m_CanTransitionToSelf"))
                m_CanTransitionToSelf = f.Bool("m_CanTransitionToSelf");
            if (f.Has("m_ListenTransition"))
                m_ListenTransition = f.Bool("m_ListenTransition");
        }
    }

    public class LeafInfoConstant
    {
        public uint[] m_IDArray;
        public uint m_IndexOffset;

        public LeafInfoConstant(ref FieldReader f)
        {
            m_IDArray = f.Array<uint>("m_IDArray");
            m_IndexOffset = f.UInt32("m_IndexOffset");
        }
    }

    public class MotionNeighborList
    {
        public uint[] m_NeighborArray;

        public MotionNeighborList(ref FieldReader f)
        {
            m_NeighborArray = f.Array<uint>("m_NeighborArray");
        }
    }

    public class Blend2dDataConstant
    {
        public Vector2[] m_ChildPositionArray;
        public float[] m_ChildMagnitudeArray;
        public Vector2[] m_ChildPairVectorArray;
        public float[] m_ChildPairAvgMagInvArray;
        public List<MotionNeighborList> m_ChildNeighborListArray;

        public Blend2dDataConstant(ref FieldReader f)
        {
            m_ChildPositionArray = f.Array<Vector2>("m_ChildPositionArray");
            m_ChildMagnitudeArray = f.Array<float>("m_ChildMagnitudeArray");
            m_ChildPairVectorArray = f.Array<Vector2>("m_ChildPairVectorArray");
            m_ChildPairAvgMagInvArray = f.Array<float>("m_ChildPairAvgMagInvArray");
            m_ChildNeighborListArray = f.List("m_ChildNeighborListArray", static (ref FieldReader e) => new MotionNeighborList(ref e));
        }
    }

    public class Blend1dDataConstant // wrong labeled
    {
        public float[] m_ChildThresholdArray;

        public Blend1dDataConstant(ref FieldReader f)
        {
            m_ChildThresholdArray = f.Array<float>("m_ChildThresholdArray");
        }
    }

    public class BlendDirectDataConstant
    {
        public uint[] m_ChildBlendEventIDArray;
        public bool m_NormalizedBlendValues;

        public BlendDirectDataConstant(ref FieldReader f)
        {
            m_ChildBlendEventIDArray = f.Array<uint>("m_ChildBlendEventIDArray");
            m_NormalizedBlendValues = f.Bool("m_NormalizedBlendValues");
        }
    }

    public class BlendTreeNodeConstant
    {
        public uint m_BlendType;
        public uint m_BlendEventID;
        public uint m_BlendEventYID;
        public uint[] m_ChildIndices;
        public float[] m_ChildThresholdArray;
        public Blend1dDataConstant m_Blend1dData;
        public Blend2dDataConstant m_Blend2dData;
        public BlendDirectDataConstant m_BlendDirectData;
        public uint m_ClipID;
        public uint m_ClipIndex;
        public float m_Duration;
        public float m_CycleOffset;
        public bool m_Mirror;

        public BlendTreeNodeConstant(ref FieldReader f)
        {
            if (f.Has("m_BlendType"))
                m_BlendType = f.UInt32("m_BlendType");
            m_BlendEventID = f.UInt32("m_BlendEventID");
            if (f.Has("m_BlendEventYID"))
                m_BlendEventYID = f.UInt32("m_BlendEventYID");
            m_ChildIndices = f.Array<uint>("m_ChildIndices");
            if (f.Has("m_ChildThresholdArray"))
                m_ChildThresholdArray = f.Array<float>("m_ChildThresholdArray");
            if (f.Has("m_Blend1dData"))
                m_Blend1dData = f.OffsetPtr("m_Blend1dData", static (ref FieldReader s) => new Blend1dDataConstant(ref s));
            if (f.Has("m_Blend2dData"))
                m_Blend2dData = f.OffsetPtr("m_Blend2dData", static (ref FieldReader s) => new Blend2dDataConstant(ref s));
            if (f.Has("m_BlendDirectData"))
                m_BlendDirectData = f.OffsetPtr("m_BlendDirectData", static (ref FieldReader s) => new BlendDirectDataConstant(ref s));
            m_ClipID = f.UInt32("m_ClipID");
            if (f.Has("m_ClipIndex"))
                m_ClipIndex = f.UInt32("m_ClipIndex");
            m_Duration = f.Single("m_Duration");
            if (f.Has("m_CycleOffset"))
                m_CycleOffset = f.Single("m_CycleOffset");
            if (f.Has("m_Mirror"))
                m_Mirror = f.Bool("m_Mirror");
        }
    }

    public class BlendTreeConstant
    {
        public List<BlendTreeNodeConstant> m_NodeArray;
        public ValueArrayConstant m_BlendEventArrayConstant;

        public BlendTreeConstant(ref FieldReader f)
        {
            m_NodeArray = f.OffsetPtrList("m_NodeArray", static (ref FieldReader e) => new BlendTreeNodeConstant(ref e));
            // before 4.5
            if (f.Has("m_BlendEventArrayConstant"))
                m_BlendEventArrayConstant = f.OffsetPtr("m_BlendEventArrayConstant", static (ref FieldReader s) => new ValueArrayConstant(ref s));
        }
    }

    public class StateConstant
    {
        public List<TransitionConstant> m_TransitionConstantArray;
        public int[] m_BlendTreeConstantIndexArray;
        public List<LeafInfoConstant> m_LeafInfoArray;
        public List<BlendTreeConstant> m_BlendTreeConstantArray;
        public uint m_NameID;
        public uint m_PathID;
        public uint m_FullPathID;
        public uint m_TagID;
        public uint m_SpeedParamID;
        public uint m_MirrorParamID;
        public uint m_CycleOffsetParamID;
        public uint m_TimeParamID;
        public float m_Speed;
        public float m_CycleOffset;
        public bool m_IKOnFeet;
        public bool m_WriteDefaultValues;
        public bool m_Loop;
        public bool m_Mirror;

        public StateConstant(ref FieldReader f)
        {
            m_TransitionConstantArray = f.OffsetPtrList("m_TransitionConstantArray", static (ref FieldReader e) => new TransitionConstant(ref e));
            m_BlendTreeConstantIndexArray = f.Integers("m_BlendTreeConstantIndexArray");
            if (f.Has("m_LeafInfoArray"))
                m_LeafInfoArray = f.List("m_LeafInfoArray", static (ref FieldReader e) => new LeafInfoConstant(ref e));
            m_BlendTreeConstantArray = f.OffsetPtrList("m_BlendTreeConstantArray", static (ref FieldReader e) => new BlendTreeConstant(ref e));
            m_NameID = f.UInt32("m_NameID");
            if (f.Has("m_PathID"))
                m_PathID = f.UInt32("m_PathID");
            if (f.Has("m_FullPathID"))
                m_FullPathID = f.UInt32("m_FullPathID");
            m_TagID = f.UInt32("m_TagID");
            if (f.Has("m_SpeedParamID"))
                m_SpeedParamID = f.UInt32("m_SpeedParamID");
            if (f.Has("m_MirrorParamID"))
                m_MirrorParamID = f.UInt32("m_MirrorParamID");
            if (f.Has("m_CycleOffsetParamID"))
                m_CycleOffsetParamID = f.UInt32("m_CycleOffsetParamID");
            if (f.Has("m_TimeParamID"))
                m_TimeParamID = f.UInt32("m_TimeParamID");
            m_Speed = f.Single("m_Speed");
            if (f.Has("m_CycleOffset"))
                m_CycleOffset = f.Single("m_CycleOffset");
            m_IKOnFeet = f.Bool("m_IKOnFeet");
            if (f.Has("m_WriteDefaultValues"))
                m_WriteDefaultValues = f.Bool("m_WriteDefaultValues");
            m_Loop = f.Bool("m_Loop");
            if (f.Has("m_Mirror"))
                m_Mirror = f.Bool("m_Mirror");
        }
    }

    public class SelectorTransitionConstant
    {
        public uint m_Destination;
        public List<ConditionConstant> m_ConditionConstantArray;

        public SelectorTransitionConstant(ref FieldReader f)
        {
            m_Destination = f.UInt32("m_Destination");
            m_ConditionConstantArray = f.OffsetPtrList("m_ConditionConstantArray", static (ref FieldReader e) => new ConditionConstant(ref e));
        }
    }

    public class SelectorStateConstant
    {
        public List<SelectorTransitionConstant> m_TransitionConstantArray;
        public uint m_FullPathID;
        public bool m_isEntry;

        public SelectorStateConstant(ref FieldReader f)
        {
            m_TransitionConstantArray = f.OffsetPtrList("m_TransitionConstantArray", static (ref FieldReader e) => new SelectorTransitionConstant(ref e));
            m_FullPathID = f.UInt32("m_FullPathID");
            m_isEntry = f.Bool("m_IsEntry");
        }
    }

    public class StateMachineConstant
    {
        public List<StateConstant> m_StateConstantArray;
        public List<TransitionConstant> m_AnyStateTransitionConstantArray;
        public List<SelectorStateConstant> m_SelectorStateConstantArray;
        public uint m_DefaultState;
        public uint m_MotionSetCount;

        public StateMachineConstant(ref FieldReader f)
        {
            m_StateConstantArray = f.OffsetPtrList("m_StateConstantArray", static (ref FieldReader e) => new StateConstant(ref e));
            m_AnyStateTransitionConstantArray = f.OffsetPtrList("m_AnyStateTransitionConstantArray", static (ref FieldReader e) => new TransitionConstant(ref e));
            if (f.Has("m_SelectorStateConstantArray"))
                m_SelectorStateConstantArray = f.OffsetPtrList("m_SelectorStateConstantArray", static (ref FieldReader e) => new SelectorStateConstant(ref e));
            m_DefaultState = f.UInt32("m_DefaultState");
            // renamed in 2018
            m_MotionSetCount = f.UInt32(f.Has("m_MotionSetCount") ? "m_MotionSetCount" : "m_SynchronizedLayerCount");
        }
    }

    public class ValueArray
    {
        public bool[] m_BoolValues;
        public int[] m_IntValues;
        public float[] m_FloatValues;
        public Vector4[] m_VectorValues;
        public Vector3[] m_PositionValues;
        public Vector4[] m_QuaternionValues;
        public Vector3[] m_ScaleValues;
        public int[] m_EntityIdValues;

        public ValueArray(ref FieldReader f)
        {
            // Unity moved the bools, ints and floats after the transforms in 5.5
            var version = f.Object.version;
            var scalarsFirst = version[0] < 5 || (version[0] == 5 && version[1] < 5);
            if (scalarsFirst)
            {
                m_BoolValues = f.Array<bool>("m_BoolValues");
                m_IntValues = f.Integers("m_IntValues");
                m_FloatValues = f.Array<float>("m_FloatValues");
            }
            if (f.Has("m_VectorValues"))
                m_VectorValues = f.Array<Vector4>("m_VectorValues");
            if (f.Has("m_PositionValues"))
                m_PositionValues = Vector3Array(ref f, "m_PositionValues");
            if (f.Has("m_QuaternionValues"))
                m_QuaternionValues = f.Array<Vector4>("m_QuaternionValues");
            if (f.Has("m_ScaleValues"))
                m_ScaleValues = Vector3Array(ref f, "m_ScaleValues");
            if (!scalarsFirst)
            {
                m_FloatValues = f.Array<float>("m_FloatValues");
                m_IntValues = f.Integers("m_IntValues");
                m_BoolValues = f.Array<bool>("m_BoolValues");
                // 6000.2 and up
                if (f.Has("m_EntityIdValues"))
                    m_EntityIdValues = f.Integers("m_EntityIdValues");
            }
        }

        // float4 before 5.4
        private static Vector3[] Vector3Array(ref FieldReader f, string name) => f.ElementSizeOf(name) == 16
            ? f.Array<Vector4>(name).Select(x => (Vector3)x).ToArray()
            : f.Array<Vector3>(name);
    }

    public class ControllerConstant
    {
        public List<LayerConstant> m_LayerArray;
        public List<StateMachineConstant> m_StateMachineArray;
        public ValueArrayConstant m_Values;
        public ValueArray m_DefaultValues;

        public ControllerConstant(ref FieldReader f)
        {
            m_LayerArray = f.OffsetPtrList("m_LayerArray", static (ref FieldReader e) => new LayerConstant(ref e));
            m_StateMachineArray = f.OffsetPtrList("m_StateMachineArray", static (ref FieldReader e) => new StateMachineConstant(ref e));
            m_Values = f.OffsetPtr("m_Values", static (ref FieldReader s) => new ValueArrayConstant(ref s));
            m_DefaultValues = f.OffsetPtr("m_DefaultValues", static (ref FieldReader s) => new ValueArray(ref s));
        }
    }

    public sealed class AnimatorController : RuntimeAnimatorController
    {
        public Dictionary<uint, string> m_TOS;
        public List<PPtr<AnimationClip>> m_AnimationClips;
        public ControllerConstant m_Controller;

        public AnimatorController(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            if (f.Has("m_Controller"))
                m_Controller = f.Struct("m_Controller", static (ref FieldReader s) => new ControllerConstant(ref s));
            m_TOS = new Dictionary<uint, string>();
            if (f.Has("m_TOS"))
            {
                foreach (var (key, value) in f.List("m_TOS", static (ref FieldReader e) => (e.UInt32("first"), e.String("second"))))
                    m_TOS.Add(key, value);
            }
            else if (f.Has("m_TOSData"))
            {
                // Endfield only stores the paths, keys are their CRC32
                foreach (var path in f.Strings("m_TOSData"))
                    m_TOS[SevenZip.CRC.CalculateDigestUTF8(path)] = path;
            }
            m_AnimationClips = f.PPtrList<AnimationClip>("m_AnimationClips");
        }
    }
}
