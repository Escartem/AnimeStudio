using System.Collections.Generic;

namespace AnimeStudio
{
    public class Node
    {
        public int m_ParentId;
        public int m_AxesId;

        public Node(ref FieldReader f)
        {
            m_ParentId = f.Int32("m_ParentId");
            m_AxesId = f.Int32("m_AxesId");
        }
    }

    public class Limit
    {
        public object m_Min;
        public object m_Max;

        // float4 before 5.4
        public Limit(ref FieldReader f)
        {
            m_Min = f.SizeOf("m_Min") == 12 ? f.Vector3("m_Min") : f.Vector4("m_Min");
            m_Max = f.SizeOf("m_Max") == 12 ? f.Vector3("m_Max") : f.Vector4("m_Max");
        }
    }

    public class Axes
    {
        public Vector4 m_PreQ;
        public Vector4 m_PostQ;
        public object m_Sgn;
        public Limit m_Limit;
        public float m_Length;
        public uint m_Type;

        public Axes(ref FieldReader f)
        {
            m_PreQ = f.Vector4("m_PreQ");
            m_PostQ = f.Vector4("m_PostQ");
            m_Sgn = f.SizeOf("m_Sgn") == 12 ? f.Vector3("m_Sgn") : f.Vector4("m_Sgn");
            m_Limit = f.Struct("m_Limit", static (ref FieldReader l) => new Limit(ref l));
            m_Length = f.Single("m_Length");
            m_Type = f.UInt32("m_Type");
        }
    }

    public class Skeleton
    {
        public List<Node> m_Node;
        public uint[] m_ID;
        public List<Axes> m_AxesArray;

        public Skeleton(ref FieldReader f)
        {
            m_Node = f.List("m_Node", static (ref FieldReader n) => new Node(ref n));
            m_ID = f.Array<uint>("m_ID");
            m_AxesArray = f.List("m_AxesArray", static (ref FieldReader a) => new Axes(ref a));
        }
    }

    public class SkeletonPose
    {
        public XForm[] m_X;

        public SkeletonPose(ref FieldReader f)
        {
            m_X = f.Array("m_X", static (ref FieldReader x) => XFormFields.Read(ref x));
        }
    }

    public class Hand
    {
        public int[] m_HandBoneIndex;

        public Hand(ref FieldReader f)
        {
            m_HandBoneIndex = f.Integers("m_HandBoneIndex");
        }
    }

    public class Handle
    {
        public XForm m_X;
        public uint m_ParentHumanIndex;
        public uint m_ID;

        public Handle(ref FieldReader f)
        {
            m_X = f.Struct("m_X", static (ref FieldReader x) => XFormFields.Read(ref x));
            m_ParentHumanIndex = f.UInt32("m_ParentHumanIndex");
            m_ID = f.UInt32("m_ID");
        }
    }

    public class Collider
    {
        public XForm m_X;
        public uint m_Type;
        public uint m_XMotionType;
        public uint m_YMotionType;
        public uint m_ZMotionType;
        public float m_MinLimitX;
        public float m_MaxLimitX;
        public float m_MaxLimitY;
        public float m_MaxLimitZ;

        public Collider(ref FieldReader f)
        {
            m_X = f.Struct("m_X", static (ref FieldReader x) => XFormFields.Read(ref x));
            m_Type = f.UInt32("m_Type");
            m_XMotionType = f.UInt32("m_XMotionType");
            m_YMotionType = f.UInt32("m_YMotionType");
            m_ZMotionType = f.UInt32("m_ZMotionType");
            m_MinLimitX = f.Single("m_MinLimitX");
            m_MaxLimitX = f.Single("m_MaxLimitX");
            m_MaxLimitY = f.Single("m_MaxLimitY");
            m_MaxLimitZ = f.Single("m_MaxLimitZ");
        }
    }

    public class Human
    {
        public XForm m_RootX;
        public Skeleton m_Skeleton;
        public SkeletonPose m_SkeletonPose;
        public Hand m_LeftHand;
        public Hand m_RightHand;
        public List<Handle> m_Handles;
        public List<Collider> m_ColliderArray;
        public int[] m_HumanBoneIndex;
        public float[] m_HumanBoneMass;
        public int[] m_ColliderIndex;
        public float m_Scale;
        public float m_ArmTwist;
        public float m_ForeArmTwist;
        public float m_UpperLegTwist;
        public float m_LegTwist;
        public float m_ArmStretch;
        public float m_LegStretch;
        public float m_FeetSpacing;
        public bool m_HasLeftHand;
        public bool m_HasRightHand;
        public bool m_HasTDoF;

        // ZZZ-specific fields
        public float m_GlobalScale;
        public string[] m_RootMotionBoneName;
        public bool m_HasTranslationDoF;
        public bool m_HasExtraRoot;
        public bool m_SkeletonHasParents;

        public Human(ref FieldReader f)
        {
            m_RootX = f.Struct("m_RootX", static (ref FieldReader x) => XFormFields.Read(ref x));
            m_Skeleton = f.OffsetPtr("m_Skeleton", static (ref FieldReader s) => new Skeleton(ref s));
            m_SkeletonPose = f.OffsetPtr("m_SkeletonPose", static (ref FieldReader s) => new SkeletonPose(ref s));
            m_LeftHand = f.OffsetPtr("m_LeftHand", static (ref FieldReader h) => new Hand(ref h));
            m_RightHand = f.OffsetPtr("m_RightHand", static (ref FieldReader h) => new Hand(ref h));
            if (f.Has("m_Handles"))
                m_Handles = f.List("m_Handles", static (ref FieldReader h) => new Handle(ref h));
            if (f.Has("m_ColliderArray"))
                m_ColliderArray = f.List("m_ColliderArray", static (ref FieldReader c) => new Collider(ref c));
            m_HumanBoneIndex = f.Integers("m_HumanBoneIndex");
            m_HumanBoneMass = f.Array<float>("m_HumanBoneMass");
            if (f.Has("m_ColliderIndex"))
                m_ColliderIndex = f.Integers("m_ColliderIndex");
            m_Scale = f.Single("m_Scale");
            m_ArmTwist = f.Single("m_ArmTwist");
            m_ForeArmTwist = f.Single("m_ForeArmTwist");
            m_UpperLegTwist = f.Single("m_UpperLegTwist");
            m_LegTwist = f.Single("m_LegTwist");
            m_ArmStretch = f.Single("m_ArmStretch");
            m_LegStretch = f.Single("m_LegStretch");
            m_FeetSpacing = f.Single("m_FeetSpacing");
            m_HasLeftHand = f.Bool("m_HasLeftHand");
            m_HasRightHand = f.Bool("m_HasRightHand");
            if (f.Has("m_HasTDoF"))
                m_HasTDoF = f.Bool("m_HasTDoF");
        }
    }

    public class AvatarConstant
    {
        public Skeleton m_AvatarSkeleton;
        public SkeletonPose m_AvatarSkeletonPose;
        public SkeletonPose m_DefaultPose;
        public uint[] m_SkeletonNameIDArray;
        public Human m_Human;
        public int[] m_HumanSkeletonIndexArray;
        public int[] m_HumanSkeletonReverseIndexArray;
        public int m_RootMotionBoneIndex;
        public XForm m_RootMotionBoneX;
        public Skeleton m_RootMotionSkeleton;
        public SkeletonPose m_RootMotionSkeletonPose;
        public int[] m_RootMotionSkeletonIndexArray;
        public bool m_UseNextLevelForRootMotionSkeleton;

        public AvatarConstant(ref FieldReader f)
        {
            m_AvatarSkeleton = f.OffsetPtr("m_AvatarSkeleton", static (ref FieldReader s) => new Skeleton(ref s));
            m_AvatarSkeletonPose = f.OffsetPtr("m_AvatarSkeletonPose", static (ref FieldReader s) => new SkeletonPose(ref s));
            if (f.Has("m_DefaultPose"))
                m_DefaultPose = f.OffsetPtr("m_DefaultPose", static (ref FieldReader s) => new SkeletonPose(ref s));
            if (f.Has("m_SkeletonNameIDArray"))
                m_SkeletonNameIDArray = f.Array<uint>("m_SkeletonNameIDArray");
            m_Human = f.OffsetPtr("m_Human", static (ref FieldReader h) => new Human(ref h));
            m_HumanSkeletonIndexArray = f.Integers("m_HumanSkeletonIndexArray");
            if (f.Has("m_HumanSkeletonReverseIndexArray"))
                m_HumanSkeletonReverseIndexArray = f.Integers("m_HumanSkeletonReverseIndexArray");
            m_RootMotionBoneIndex = f.Int32("m_RootMotionBoneIndex");
            m_RootMotionBoneX = f.Struct("m_RootMotionBoneX", static (ref FieldReader x) => XFormFields.Read(ref x));
            if (f.Has("m_RootMotionSkeleton"))
            {
                m_RootMotionSkeleton = f.OffsetPtr("m_RootMotionSkeleton", static (ref FieldReader s) => new Skeleton(ref s));
                m_RootMotionSkeletonPose = f.OffsetPtr("m_RootMotionSkeletonPose", static (ref FieldReader s) => new SkeletonPose(ref s));
                m_RootMotionSkeletonIndexArray = f.Integers("m_RootMotionSkeletonIndexArray");
            }
            if (f.Has("m_UseNextLevelForRootMotionSkeleton"))
                m_UseNextLevelForRootMotionSkeleton = f.Bool("m_UseNextLevelForRootMotionSkeleton");
        }
    }

    public class SkeletonBoneLimit
    {
        public Vector3 m_Min;
        public Vector3 m_Max;
        public Vector3 m_Value;
        public float m_Length;
        public bool m_Modified;

        public SkeletonBoneLimit(ref FieldReader f)
        {
            m_Min = f.Vector3("m_Min");
            m_Max = f.Vector3("m_Max");
            m_Value = f.Vector3("m_Value");
            m_Length = f.Single("m_Length");
            m_Modified = f.Bool("m_Modified");
        }
    }

    public class HumanBone
    {
        public string m_BoneName;
        public string m_HumanName;
        public SkeletonBoneLimit m_Limit;
        public HumanBone(ref FieldReader f)
        {
            m_BoneName = f.String("m_BoneName");
            m_HumanName = f.String("m_HumanName");
            m_Limit = f.Struct("m_Limit", static (ref FieldReader l) => new SkeletonBoneLimit(ref l));
        }
    }

    public class SkeletonBone
    {
        public string m_Name;
        public string m_ParentName;
        public Vector3 m_Position;
        public Quaternion m_Rotation;
        public Vector3 m_Scale;

        public SkeletonBone(ref FieldReader f)
        {
            m_Name = f.String("m_Name");
            m_ParentName = f.String("m_ParentName");
            m_Position = f.Vector3("m_Position");
            m_Rotation = f.Quaternion("m_Rotation");
            m_Scale = f.Vector3("m_Scale");
        }
    }

    public class HumanDescription
    {
        public List<HumanBone> m_Human;
        public List<SkeletonBone> m_Skeleton;
        public float m_ArmTwist;
        public float m_ForeArmTwist;
        public float m_UpperLegTwist;
        public float m_LegTwist;
        public float m_ArmStretch;
        public float m_LegStretch;
        public float m_FeetSpacing;
        public float m_GlobalScale;
        public string m_RootMotionBoneName;
        public bool m_HasTranslationDoF;
        public bool m_HasExtraRoot;
        public bool m_SkeletonHasParents;
        public HumanDescription(ref FieldReader f)
        {
            m_Human = f.List("m_Human", static (ref FieldReader h) => new HumanBone(ref h));
            m_Skeleton = f.List("m_Skeleton", static (ref FieldReader s) => new SkeletonBone(ref s));
            m_ArmTwist = f.Single("m_ArmTwist");
            m_ForeArmTwist = f.Single("m_ForeArmTwist");
            m_UpperLegTwist = f.Single("m_UpperLegTwist");
            m_LegTwist = f.Single("m_LegTwist");
            m_ArmStretch = f.Single("m_ArmStretch");
            m_LegStretch = f.Single("m_LegStretch");
            m_FeetSpacing = f.Single("m_FeetSpacing");
            m_GlobalScale = f.Single("m_GlobalScale");
            m_RootMotionBoneName = f.String("m_RootMotionBoneName");
            m_HasTranslationDoF = f.Bool("m_HasTranslationDoF");
            m_HasExtraRoot = f.Bool("m_HasExtraRoot");
            m_SkeletonHasParents = f.Bool("m_SkeletonHasParents");
        }
    }

    public sealed class Avatar : NamedObject
    {
        public uint m_AvatarSize;
        public AvatarConstant m_Avatar;
        public Dictionary<uint, string> m_TOS;

        public HumanDescription m_HumanDescription;

        public Avatar(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_AvatarSize = f.UInt32("m_AvatarSize");
            m_Avatar = f.Struct("m_Avatar", static (ref FieldReader a) => new AvatarConstant(ref a));
            m_TOS = new Dictionary<uint, string>();
            foreach (var (key, value) in f.List("m_TOS", static (ref FieldReader e) => (e.UInt32("first"), e.String("second"))))
                m_TOS.Add(key, value);
            if (f.Has("m_HumanDescription"))
                m_HumanDescription = f.Struct("m_HumanDescription", static (ref FieldReader h) => new HumanDescription(ref h));
        }

        public string FindBonePath(uint hash)
        {
            m_TOS.TryGetValue(hash, out string path);
            return path;
        }
    }
}
