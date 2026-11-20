using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio
{
    // ParseGI is for GI 4.0 and up, structs with offsets instead of arrays
    public class HandPose
    {
        public XForm m_GrabX;
        public float[] m_DoFArray;
        public float m_Override;
        public float m_CloseOpen;
        public float m_InOut;
        public float m_Grab;
        public HandPose() { }

        public HandPose(ref FieldReader f)
        {
            m_GrabX = f.Struct("m_GrabX", XFormFields.Read);
            m_DoFArray = f.Array<float>("m_DoFArray");
            m_Override = f.Single("m_Override");
            m_CloseOpen = f.Single("m_CloseOpen");
            m_InOut = f.Single("m_InOut");
            m_Grab = f.Single("m_Grab");
        }

        public static HandPose ParseGI(ObjectReader reader)
        {
            var handPose = new HandPose();

            handPose.m_GrabX = reader.ReadXForm4();
            handPose.m_DoFArray = reader.ReadSingleArray(20);
            handPose.m_Override = reader.ReadSingle();
            handPose.m_CloseOpen = reader.ReadSingle();
            handPose.m_InOut = reader.ReadSingle();
            handPose.m_Grab = reader.ReadSingle();

            return handPose;
        }
    }

    public class HumanGoal
    {
        public XForm m_X;
        public float m_WeightT;
        public float m_WeightR;
        public Vector3 m_HintT;
        public float m_HintWeightT;
        public HumanGoal() { }

        public HumanGoal(ref FieldReader f)
        {
            m_X = f.Struct("m_X", XFormFields.Read);
            m_WeightT = f.Single("m_WeightT");
            m_WeightR = f.Single("m_WeightR");
            if (f.Has("m_HintT"))
            {
                m_HintT = f.Vector3("m_HintT");
                m_HintWeightT = f.Single("m_HintWeightT");
            }
        }

        public static HumanGoal ParseGI(ObjectReader reader)
        {
            var humanGoal = new HumanGoal();

            humanGoal.m_X = reader.ReadXForm4();
            humanGoal.m_WeightT = reader.ReadSingle();
            humanGoal.m_WeightR = reader.ReadSingle();

            humanGoal.m_HintT = (Vector3)reader.ReadVector4();
            humanGoal.m_HintWeightT = reader.ReadSingle();

            var m_HintR = (Vector3)reader.ReadVector4();
            var m_HintWeightR = reader.ReadSingle();

            return humanGoal;
        }
    }

    public class HumanPose
    {
        public XForm m_RootX;
        public Vector3 m_LookAtPosition;
        public Vector4 m_LookAtWeight;
        public List<HumanGoal> m_GoalArray;
        public HandPose m_LeftHandPose;
        public HandPose m_RightHandPose;
        public float[] m_DoFArray;
        public Vector3[] m_TDoFArray;
        public HumanPose() { }

        public HumanPose(ref FieldReader f)
        {
            m_RootX = f.Struct("m_RootX", XFormFields.Read);
            m_LookAtPosition = f.Vector3("m_LookAtPosition");
            m_LookAtWeight = f.Vector4("m_LookAtWeight");
            m_GoalArray = f.List("m_GoalArray", static (ref FieldReader e) => new HumanGoal(ref e));
            m_LeftHandPose = f.Struct("m_LeftHandPose", static (ref FieldReader s) => new HandPose(ref s));
            m_RightHandPose = f.Struct("m_RightHandPose", static (ref FieldReader s) => new HandPose(ref s));
            m_DoFArray = f.Array<float>("m_DoFArray");
            // float4 before 5.4
            if (f.Has("m_TDoFArray"))
                m_TDoFArray = f.ElementSizeOf("m_TDoFArray") == 16
                    ? f.Array<Vector4>("m_TDoFArray").Select(x => (Vector3)x).ToArray()
                    : f.Array<Vector3>("m_TDoFArray");
        }

        public static HumanPose ParseGI(ObjectReader reader)
        {
            var version = reader.version;
            var humanPose = new HumanPose();

            humanPose.m_RootX = reader.ReadXForm4();
            humanPose.m_LookAtPosition = (Vector3)reader.ReadVector4();
            humanPose.m_LookAtWeight = reader.ReadVector4();

            humanPose.m_GoalArray = new List<HumanGoal>();
            for (int i = 0; i < 4; i++)
            {
                humanPose.m_GoalArray.Add(HumanGoal.ParseGI(reader));
            }

            humanPose.m_LeftHandPose = HandPose.ParseGI(reader);
            humanPose.m_RightHandPose = HandPose.ParseGI(reader);

            humanPose.m_DoFArray = reader.ReadSingleArray(0x37);

            humanPose.m_TDoFArray = reader.ReadVector4Array(0x15).Select(x => (Vector3)x).ToArray();

            reader.Position += 4;

            return humanPose;
        }
    }
}
