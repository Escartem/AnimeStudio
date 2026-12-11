using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using SevenZip;
using System;

namespace AnimeStudio
{
    public static class AnimationClipExtensions
    {
        public static float DefaultFloatWeight => 1.0f / 3.0f;
        public static Vector3 DefaultVector3Weight => new Vector3(1.0f / 3.0f, 1.0f / 3.0f, 1.0f / 3.0f);
        public static Quaternion DefaultQuaternionWeight => new Quaternion(1.0f / 3.0f, 1.0f / 3.0f, 1.0f / 3.0f, 1.0f / 3.0f);

        #region AnimationClip
        public static string Convert(this AnimationClip clip, AssemblyLoader assemblies = null)
        {
            using var output = new StringWriter();
            clip.WriteText(output, assemblies: assemblies);
            return output.ToString();
        }

        // maxLength is only for a StringWriter, the assemblies have the names of the script fields it animates
        public static void WriteText(this AnimationClip clip, TextWriter output, int maxLength = int.MaxValue, AssemblyLoader assemblies = null)
        {
            var document = new YAMLDocument();
            var root = document.CreateMappingRoot();
            root.Tag = ((int)ClassIDType.AnimationClip).ToString();
            root.Anchor = ((int)ClassIDType.AnimationClip * 100000).ToString();
            root.Add(ClassIDType.AnimationClip.ToString(), clip.ExportYAML(clip.version, assemblies));
            var writer = new YAMLWriter { MaxLength = maxLength };
            writer.AddDocument(document);
            writer.Write(output);
        }

        public static YAMLMappingNode ExportYAML(this AnimationClip clip, int[] version, AssemblyLoader assemblies = null)
        {
            var converted = !clip.m_Legacy || clip.m_MuscleClip != null ? AnimationClipConverter.Process(clip, assemblies) : null;
            YAMLNode Curves<T>(List<T> curves, List<T> fromMuscles) where T : IYAMLExportable =>
                (fromMuscles ?? new List<T>()).Union(curves ?? new List<T>()).ToList().ExportYAML(version);

            var node = new YAMLMappingNode();
            node.Add(nameof(clip.m_Name), clip.m_Name);
            node.AddSerializedVersion(ToSerializedVersion(version));
            node.Add(nameof(clip.m_Legacy), clip.m_Legacy);
            node.Add(nameof(clip.m_Compressed), clip.m_Compressed && converted?.HasAcl != true);
            node.Add(nameof(clip.m_UseHighQualityCurve), clip.m_UseHighQualityCurve);
            node.Add(nameof(clip.m_RotationCurves), Curves(clip.m_RotationCurves, converted?.Rotations));
            node.Add(nameof(clip.m_CompressedRotationCurves), clip.m_CompressedRotationCurves.ExportYAML(version));
            node.Add(nameof(clip.m_EulerCurves), Curves(clip.m_EulerCurves, converted?.Eulers));
            node.Add(nameof(clip.m_PositionCurves), Curves(clip.m_PositionCurves, converted?.Translations));
            node.Add(nameof(clip.m_ScaleCurves), Curves(clip.m_ScaleCurves, converted?.Scales));
            node.Add(nameof(clip.m_FloatCurves), Curves(clip.m_FloatCurves, converted?.Floats));
            node.Add(nameof(clip.m_PPtrCurves), Curves(clip.m_PPtrCurves, converted?.PPtrs));
            node.Add(nameof(clip.m_SampleRate), clip.m_SampleRate);
            node.Add(nameof(clip.m_WrapMode), clip.m_WrapMode);
            node.Add(nameof(clip.m_Bounds), clip.m_Bounds?.ExportYAML(version) ?? new YAMLMappingNode());
            node.Add(nameof(clip.m_ClipBindingConstant), clip.m_ClipBindingConstant?.ExportYAML(version) ?? new YAMLMappingNode());
            node.Add("m_AnimationClipSettings", clip.m_MuscleClip?.ExportYAML(version) ?? new YAMLMappingNode());
            node.Add(nameof(clip.m_Events), clip.m_Events.ExportYAML(version));
            return node;
        }

        public static int ToSerializedVersion(int[] version)
        {
            if (version[0] >= 5)
            {
                return 6;
            }
            if (version[0] > 4 || (version[0] == 4 && version[1] >= 3))
            {
                return 4;
            }
            if (version[0] > 2 || (version[0] == 2 && version[1] >= 6))
            {
                return 3;
            }
            return 2;
        }
        #endregion

        #region Others
        public static int GetDimension(this GenericBinding binding)
        {
            return binding.attribute == 2 ? 4 : 3;
        }

        public static HumanoidMuscleType GetHumanoidMuscle(this GenericBinding binding)
        {
            return ((HumanoidMuscleType)binding.attribute).Update(binding.version);
        }
        #endregion
    }

    public enum BindingCustomType : byte
    {
        None = 0,
        Transform = 4,
        AnimatorMuscle = 8,

        BlendShape = 20,
        Renderer = 21,
        RendererMaterial = 22,
        SpriteRenderer = 23,
        MonoBehaviour = 24,
        Light = 25,
        RendererShadows = 26,
        ParticleSystem = 27,
        RectTransform = 28,
        LineRenderer = 29,
        TrailRenderer = 30,
        PositionConstraint = 31,
        RotationConstraint = 32,
        ScaleConstraint = 33,
        AimConstraint = 34,
        ParentConstraint = 35,
        LookAtConstraint = 36,
        Camera = 37,
    }
}
