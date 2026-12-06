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
        public static IEnumerable<GameObject> FindRoots(this AnimationClip clip)
        {
            foreach (var asset in clip.assetsFile.assetsManager.assetsFileList.SelectMany(x => x.EnumerateObjects(ClassIDType.Animator, ClassIDType.Animation)))
            {
                switch (asset.type)
                {
                    case ClassIDType.Animator:
                        Animator animator = (Animator)asset;
                        if (clip.IsAnimatorContainsClip(animator))
                        {
                            if (animator.m_GameObject.TryGet(out var go))
                            {
                                yield return go;
                            }
                        }
                        break;

                    case ClassIDType.Animation:
                        Animation animation = (Animation)asset;
                        if (clip.IsAnimationContainsClip(animation))
                        {
                            if (animation.m_GameObject.TryGet(out var go))
                            {
                                yield return go;
                            }
                        }
                        break;
                }
            }

            yield break;
        }
        public static Dictionary<uint, string> FindTOS(this AnimationClip clip, AnimationClipBindingConstant bindings)
        {
            var tos = new Dictionary<uint, string>() { { 0, string.Empty } };
            foreach (var asset in clip.assetsFile.assetsManager.assetsFileList.SelectMany(x => x.EnumerateObjects(ClassIDType.Avatar, ClassIDType.Animator, ClassIDType.Animation)).OrderBy(x => x.type).ToArray())
            {
                switch (asset.type)
                {
                    case ClassIDType.Avatar:
                        var avatar = asset as Avatar;
                        if (AddAvatarTOS(avatar, bindings, tos))
                        {
                            return tos;
                        }
                        break;
                    case ClassIDType.Animator:
                        var animator = asset as Animator;
                        if (clip.IsAnimatorContainsClip(animator))
                        {
                            if (AddAnimatorTOS(animator, bindings, tos))
                            {
                                return tos;
                            }
                        }
                        break;
                    case ClassIDType.Animation:
                        var animation = asset as Animation;
                        if (clip.IsAnimationContainsClip(animation))
                        {
                            if (AddAnimationTOS(animation, bindings, tos))
                            {
                                return tos;
                            }
                        }
                        break;
                }
            }
            return tos;
        }
        private static bool AddAvatarTOS(Avatar avatar, AnimationClipBindingConstant bindings, Dictionary<uint, string> tos)
        {
            return AddTOS(bindings, avatar.m_TOS, tos);
        }
        private static bool AddAnimatorTOS(Animator animator, AnimationClipBindingConstant bindings, Dictionary<uint, string> tos)
        {
            if (animator.m_Avatar.TryGet(out var avatar))
            {
                if (AddAvatarTOS(avatar, bindings, tos))
                {
                    return true;
                }
            }

            Dictionary<uint, string> animatorTOS = animator.BuildTOS();
            return animatorTOS != null && AddTOS(bindings, animatorTOS, tos);
        }
        private static bool AddAnimationTOS(Animation animation, AnimationClipBindingConstant bindings, Dictionary<uint, string> tos)
        {
            if (animation.m_GameObject.TryGet(out var go))
            {
                Dictionary<uint, string> animationTOS = go.BuildTOS();
                return AddTOS(bindings, animationTOS, tos);
            }
            return false;
        }
        private static bool AddTOS(AnimationClipBindingConstant bindings, Dictionary<uint, string> src, Dictionary<uint, string> dest)
        {
            int tosCount = bindings.genericBindings.Count;
            for (int i = 0; i < tosCount; i++)
            {
                var binding = bindings.genericBindings[i];
                if (src.TryGetValue(binding.path, out string path))
                {
                    dest[binding.path] = path;
                    if (dest.Count == tosCount)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        private static bool IsAnimationContainsClip(this AnimationClip clip, Animation animation)
        {
            return animation.IsContainsAnimationClip(clip);
        }
        private static bool IsAnimatorContainsClip(this AnimationClip clip, Animator animator)
        {
            if (animator.m_Controller.TryGet(out var runtime))
            {
                return runtime.IsContainsAnimationClip(clip);
            }
            else
            {
                return false;
            }
        }
        public static string Convert(this AnimationClip clip)
        {
            using var output = new StringWriter();
            clip.WriteText(output);
            return output.ToString();
        }

        // maxLength is only for a StringWriter
        public static void WriteText(this AnimationClip clip, TextWriter output, int maxLength = int.MaxValue)
        {
            var document = new YAMLDocument();
            var root = document.CreateMappingRoot();
            root.Tag = ((int)ClassIDType.AnimationClip).ToString();
            root.Anchor = ((int)ClassIDType.AnimationClip * 100000).ToString();
            root.Add(ClassIDType.AnimationClip.ToString(), clip.ExportYAML(clip.version));
            var writer = new YAMLWriter { MaxLength = maxLength };
            writer.AddDocument(document);
            writer.Write(output);
        }

        public static YAMLMappingNode ExportYAML(this AnimationClip clip, int[] version)
        {
            var converted = !clip.m_Legacy || clip.m_MuscleClip != null ? AnimationClipConverter.Process(clip) : null;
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
        private static bool IsContainsAnimationClip(this Animation animation, AnimationClip clip)
        {
            foreach (PPtr<AnimationClip> ptr in animation.m_Animations)
            {
                if (ptr.TryGet(out var animationClip) && animationClip.Equals(clip))
                {
                    return true;
                }
            }
            return false;
        }
        
        private static Dictionary<uint, string> BuildTOS(this Animator animator)
        {
            if (animator.version[0] > 4 || (animator.version[0] == 4 && animator.version[1] >= 3))
            {
                if (animator.m_HasTransformHierarchy)
                {
                    if (animator.m_GameObject.TryGet(out var go))
                    {
                        return go.BuildTOS();
                    }
                }
                else
                {
                    return new Dictionary<uint, string>() { { 0, string.Empty } };
                }
            }
            else
            {
                if (animator.m_GameObject.TryGet(out var go))
                {
                    return go.BuildTOS();
                }
            }
            return null;
        }
        private static Dictionary<uint, string> BuildTOS(this GameObject gameObject)
        {
            Dictionary<uint, string> tos = new Dictionary<uint, string>() { { 0, string.Empty } };
            gameObject.BuildTOS(string.Empty, tos);
            return tos;
        }
        private static void BuildTOS(this GameObject parent, string parentPath, Dictionary<uint, string> tos)
        {
            Transform transform = parent.m_Transform;
            foreach (PPtr<Transform> childPtr in transform.m_Children)
            {
                if (childPtr.TryGet(out var childTransform))
                {
                    if (childTransform.m_GameObject.TryGet(out var child))
                    {
                        string path = parentPath != string.Empty ? parentPath + '/' + child.m_Name : child.m_Name;
                        var pathHash = CRC.CalculateDigestUTF8(path);
                        tos[pathHash] = path;
                        BuildTOS(child, path, tos);
                    }
                }
            }
        }

        
        private static bool IsContainsAnimationClip(this RuntimeAnimatorController runtimeAnimatorController, AnimationClip clip)
        {
            if (runtimeAnimatorController is AnimatorController animatorController)
            {
                foreach (PPtr<AnimationClip> ptr in animatorController.m_AnimationClips)
                {
                    if (ptr.TryGet(out var animationClip) && animationClip.Equals(clip))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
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
