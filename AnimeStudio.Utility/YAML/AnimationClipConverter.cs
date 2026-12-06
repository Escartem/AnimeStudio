using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using SevenZip;

namespace AnimeStudio
{
    public class AnimationClipConverter
    {
        public static readonly Regex UnknownPathRegex = new Regex($@"^{UnknownPathPrefix}[0-9]{{1,10}}$", RegexOptions.Compiled);

        private const string UnknownPathPrefix = "path_";
        private const string MissedPropertyPrefix = "missed_";
        private const string ScriptPropertyPrefix = "script_";
        private const string TypeTreePropertyPrefix = "typetree_";

        // the names come from game objects, several threads can't read them
        private static readonly object gate = new object();

        private readonly Game game;
        private readonly AnimationClip animationClip;
        private readonly CustomCurveResolver m_customCurveResolver;

        private readonly Dictionary<string, Vector3Curve> m_translations = new Dictionary<string, Vector3Curve>();
        private readonly Dictionary<string, QuaternionCurve> m_rotations = new Dictionary<string, QuaternionCurve>();
        private readonly Dictionary<string, Vector3Curve> m_scales = new Dictionary<string, Vector3Curve>();
        private readonly Dictionary<string, Vector3Curve> m_eulers = new Dictionary<string, Vector3Curve>();
        private readonly Dictionary<FloatCurve, List<Keyframe<Float>>> m_floats = new Dictionary<FloatCurve, List<Keyframe<Float>>>();
        private readonly Dictionary<PPtrCurve, List<PPtrKeyframe>> m_pptrs = new Dictionary<PPtrCurve, List<PPtrKeyframe>>();

        private readonly Dictionary<int, (GenericBinding Binding, string Path)> m_bindings = new Dictionary<int, (GenericBinding, string)>();
        private readonly Dictionary<GenericBinding, string> m_attributes = new Dictionary<GenericBinding, string>();

        public List<Vector3Curve> Translations { get; private set; }
        public List<QuaternionCurve> Rotations { get; private set; }
        public List<Vector3Curve> Scales { get; private set; }
        public List<Vector3Curve> Eulers { get; private set; }
        public List<FloatCurve> Floats { get; private set; }
        public List<PPtrCurve> PPtrs { get; private set; }
        public bool HasAcl => animationClip.m_MuscleClip.m_Clip.m_ACLClip.IsSet;

        public AnimationClipConverter(AnimationClip clip)
        {
            game = clip.assetsFile.game;
            animationClip = clip;
            m_customCurveResolver = new CustomCurveResolver(animationClip);
        }

        public static AnimationClipConverter Process(AnimationClip clip)
        {
            var converter = new AnimationClipConverter(clip);
            converter.ProcessInner();
            return converter;
        }

        private void ProcessInner()
        {
            var m_Clip = animationClip.m_MuscleClip.m_Clip;
            var bindings = animationClip.m_ClipBindingConstant ?? m_Clip.ConvertValueArrayToGenericBinding();
            Dictionary<uint, string> tos;
            lock (gate)
                tos = animationClip.FindTOS(bindings);

            var streamedFrames = m_Clip.m_StreamedClip.ReadFrames();
            var lastDenseFrame = m_Clip.m_DenseClip.m_FrameCount > 0 ? m_Clip.m_DenseClip.m_FrameCount / m_Clip.m_DenseClip.m_SampleRate : 0;
            var lastSampleFrame = streamedFrames.Count > 1 ? streamedFrames[streamedFrames.Count - 2].time : 0.0f;
            var lastFrame = Math.Max(lastDenseFrame, lastSampleFrame);

            if (m_Clip.m_ACLClip.IsSet && game.Hooks.AclFormat != AclFormat.StarRail)
            {
                var lastACLFrame = ProcessACLClip(m_Clip, bindings, tos);
                lastFrame = Math.Max(lastFrame, lastACLFrame);
            }
            ProcessStreams(streamedFrames, bindings, tos);
            ProcessDenses(m_Clip, bindings, tos);
            if (m_Clip.m_ACLClip.IsSet && game.Hooks.AclFormat == AclFormat.StarRail)
            {
                var lastACLFrame = ProcessACLClip(m_Clip, bindings, tos);
                lastFrame = Math.Max(lastFrame, lastACLFrame);
            }
            if (m_Clip.m_ConstantClip != null)
            {
                ProcessConstant(m_Clip, bindings, tos, lastFrame);
            }
            CreateCurves();
        }

        private void CreateCurves()
        {
            Translations = m_translations.Values.ToList();
            Rotations = m_rotations.Values.ToList();
            Scales = m_scales.Values.ToList();
            Eulers = m_eulers.Values.ToList();
            m_floats.AsEnumerable().ToList().ForEach(x => x.Key.curve.m_Curve.AddRange(x.Value));
            Floats = m_floats.Keys.ToList();
            m_pptrs.AsEnumerable().ToList().ForEach(x => x.Key.curve.AddRange(x.Value));
            PPtrs = m_pptrs.Keys.ToList();
        }

        private void ProcessStreams(List<StreamedClip.StreamedFrame> streamFrames, AnimationClipBindingConstant bindings, Dictionary<uint, string> tos)
        {
            var curveValues = new float[4];
            var inSlopeValues = new float[4];
            var outSlopeValues = new float[4];
            var lastKeys = new Dictionary<int, (int Frame, int Curve)>();
            void RememberKeys(int frame)
            {
                var keys = streamFrames[frame].keyList;
                for (var i = keys.Count - 1; i >= 0; i--)
                    lastKeys[keys[i].index] = (frame, i);
            }

            if (streamFrames.Count > 0)
                RememberKeys(0);
            // first (index [0]) stream frame is for slope calculation for the first real frame (index [1])
            // last one (index [count - 1]) is +Infinity
            // it is made for slope processing, but we don't need them
            for (var frameIndex = 1; frameIndex < streamFrames.Count - 1; frameIndex++)
            {
                var frame = streamFrames[frameIndex];
                for (var curveIndex = 0; curveIndex < frame.keyList.Count;)
                {
                    var curve = frame.keyList[curveIndex];
                    var index = curve.index;
                    if (game.Hooks.AclFormat != AclFormat.StarRail)
                        index += (int)animationClip.m_MuscleClip.m_Clip.m_ACLClip.CurveCount;
                    var (binding, path) = FindBinding(bindings, tos, index);
                    if (binding.typeID == ClassIDType.Transform)
                    {
                        if (!lastKeys.TryGetValue(curve.index, out var last))
                            throw new Exception($"There is no curve with index {curve.index} in any of previous frames");
                        var (prevFrameIndex, prevCurveIndex) = last;
                        var dimension = binding.GetDimension();
                        for (int key = 0; key < dimension; key++)
                        {
                            var keyCurve = frame.keyList[curveIndex];
                            var prevFrame = streamFrames[prevFrameIndex];
                            var prevKeyCurve = prevFrame.keyList[prevCurveIndex + key];
                            var deltaTime = frame.time - prevFrame.time;
                            curveValues[key] = keyCurve.value;
                            inSlopeValues[key] = prevKeyCurve.CalculateNextInSlope(deltaTime, keyCurve);
                            outSlopeValues[key] = keyCurve.outSlope;
                            curveIndex = GetNextCurve(frame, curveIndex);
                        }

                        AddTransformCurve(frame.time, binding.attribute, curveValues, inSlopeValues, outSlopeValues, 0, path);
                    }
                    else if ((BindingCustomType)binding.customType == BindingCustomType.None)
                    {
                        AddDefaultCurve(binding, path, frame.time, frame.keyList[curveIndex].value);
                        curveIndex = GetNextCurve(frame, curveIndex);
                    }
                    else
                    {
                        AddCustomCurve(bindings, binding, path, frame.time, frame.keyList[curveIndex].value);
                        curveIndex = GetNextCurve(frame, curveIndex);
                    }
                }
                RememberKeys(frameIndex);
            }
        }

        private void ProcessDenses(Clip clip, AnimationClipBindingConstant bindings, Dictionary<uint, string> tos)
        {
            var dense = clip.m_DenseClip;
            var streamCount = clip.m_StreamedClip.curveCount;
            var slopeValues = new float[4]; // no slopes - 0 values
            for (var frameIndex = 0; frameIndex < dense.m_FrameCount; frameIndex++)
            {
                var time = frameIndex / dense.m_SampleRate;
                var frameOffset = frameIndex * (int)dense.m_CurveCount;
                for (var curveIndex = 0; curveIndex < dense.m_CurveCount;)
                {
                    var index = (int)streamCount + curveIndex;
                    if (game.Hooks.AclFormat != AclFormat.StarRail)
                        index += (int)clip.m_ACLClip.CurveCount;
                    var (binding, path) = FindBinding(bindings, tos, index);
                    var framePosition = frameOffset + curveIndex;
                    if (binding.typeID == ClassIDType.Transform)
                    {
                        AddTransformCurve(time, binding.attribute, dense.m_SampleArray, slopeValues, slopeValues, framePosition, path);
                        curveIndex += binding.GetDimension();
                    }
                    else if ((BindingCustomType)binding.customType == BindingCustomType.None)
                    {
                        AddDefaultCurve(binding, path, time, dense.m_SampleArray[framePosition]);
                        curveIndex++;
                    }
                    else
                    {
                        AddCustomCurve(bindings, binding, path, time, dense.m_SampleArray[framePosition]);
                        curveIndex++;
                    }
                }
            }
        }
        private float ProcessACLClip(Clip clip, AnimationClipBindingConstant bindings, Dictionary<uint, string> tos)
        {
            var acl = clip.m_ACLClip;
            acl.Process(game, out var values, out var times);
            float[] slopeValues = new float[4]; // no slopes - 0 values

            int frameCount = times.Length;
            for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
            {
                float time = times[frameIndex];
                int frameOffset = frameIndex * (int)acl.CurveCount;
                for (int curveIndex = 0; curveIndex < acl.CurveCount;)
                {
                    var index = curveIndex;
                    if (game.Hooks.AclFormat == AclFormat.StarRail)
                        index += (int)(clip.m_DenseClip.m_CurveCount + clip.m_StreamedClip.curveCount);
                    var (binding, path) = FindBinding(bindings, tos, index);
                    int framePosition = frameOffset + curveIndex;
                    if (binding.typeID == ClassIDType.Transform)
                    {
                        AddTransformCurve(time, binding.attribute, values, slopeValues, slopeValues, framePosition, path);
                        curveIndex += binding.GetDimension();
                    }
                    else if ((BindingCustomType)binding.customType == BindingCustomType.None)
                    {
                        AddDefaultCurve(binding, path, time, values[framePosition]);
                        curveIndex++;
                    }
                    else
                    {
                        AddCustomCurve(bindings, binding, path, time, values[framePosition]);
                        curveIndex++;
                    }
                }
            }

            return times[frameCount - 1];
        }
        private void ProcessConstant(Clip clip, AnimationClipBindingConstant bindings, Dictionary<uint, string> tos, float lastFrame)
        {
            var constant = clip.m_ConstantClip;
            var streamCount = clip.m_StreamedClip.curveCount;
            var denseCount = clip.m_DenseClip.m_CurveCount;
            var slopeValues = new float[4]; // no slopes - 0 values

            // only first and last frames
            var time = 0.0f;
            for (var i = 0; i < 2; i++, time += lastFrame)
            {
                for (var curveIndex = 0; curveIndex < constant.data.Length;)
                {
                    var index = (int)(streamCount + denseCount + curveIndex);
                    if (clip.m_ACLClip.IsSet)
                        index += (int)clip.m_ACLClip.CurveCount;
                    var (binding, path) = FindBinding(bindings, tos, index);
                    if (binding.typeID == ClassIDType.Transform)
                    {
                        AddTransformCurve(time, binding.attribute, constant.data, slopeValues, slopeValues, curveIndex, path);
                        curveIndex += binding.GetDimension();
                    }
                    else if ((BindingCustomType)binding.customType == BindingCustomType.None)
                    {
                        AddDefaultCurve(binding, path, time, constant.data[curveIndex]);
                        curveIndex++;
                    }
                    else
                    {
                        AddCustomCurve(bindings, binding, path, time, constant.data[curveIndex]);
                        curveIndex++;
                    }
                }
            }
        }

        private void AddCustomCurve(AnimationClipBindingConstant bindings, GenericBinding binding, string path, float time, float value)
        {
            switch ((BindingCustomType)binding.customType)
            {
                case BindingCustomType.AnimatorMuscle:
                    AddAnimatorMuscleCurve(binding, time, value);
                    break;
                default:
                    if (!m_attributes.TryGetValue(binding, out var attribute))
                    {
                        lock (gate)
                            attribute = m_customCurveResolver.ToAttributeName((BindingCustomType)binding.customType, binding.attribute, path);
                        m_attributes.Add(binding, attribute);
                    }
                    if (binding.isPPtrCurve == 0x01)
                    {
                        PPtrCurve curve = new PPtrCurve(path, attribute, binding.typeID, binding.script.Cast<MonoScript>());
                        AddPPtrKeyframe(curve, bindings, time, (int)value);
                    }
                    else
                    {
                        FloatCurve curve = new FloatCurve(path, attribute, binding.typeID, binding.script.Cast<MonoScript>());
                        AddFloatKeyframe(curve, time, value);
                    }
                    break;
            }
        }

        private void AddTransformCurve(float time, uint transType, float[] curveValues,
            float[] inSlopeValues, float[] outSlopeValues, int offset, string path)
        {
            Vector3 ToVector3(float[] values, int start) => new Vector3(values[start], values[start + 1], values[start + 2]);
            Quaternion ToQuaternion(float[] values, int start) => new Quaternion(values[start], values[start + 1], values[start + 2], values[start + 3]);

            if (transType == 2)
            {
                if (!m_rotations.TryGetValue(path, out var rotation))
                    m_rotations.Add(path, rotation = new QuaternionCurve(path));
                rotation.curve.m_Curve.Add(new Keyframe<Quaternion>(time, ToQuaternion(curveValues, offset), ToQuaternion(inSlopeValues, 0), ToQuaternion(outSlopeValues, 0), AnimationClipExtensions.DefaultQuaternionWeight));
                return;
            }

            var curves = transType switch
            {
                1 => m_translations,
                3 => m_scales,
                4 => m_eulers,
                _ => throw new NotImplementedException(transType.ToString()),
            };
            if (!curves.TryGetValue(path, out var curve))
                curves.Add(path, curve = new Vector3Curve(path));
            curve.curve.m_Curve.Add(new Keyframe<Vector3>(time, ToVector3(curveValues, offset), ToVector3(inSlopeValues, 0), ToVector3(outSlopeValues, 0), AnimationClipExtensions.DefaultVector3Weight));
        }

        private void AddDefaultCurve(GenericBinding binding, string path, float time, float value)
        {
            switch (binding.typeID)
            {
                case ClassIDType.GameObject:
                    {
                        AddGameObjectCurve(binding, path, time, value);
                    }
                    break;

                case ClassIDType.MonoBehaviour:
                    {
                        AddScriptCurve(binding, path, time, value);
                    }
                    break;

                default:
                    AddEngineCurve(binding, path, time, value);
                    break;
            }
        }

        private void AddGameObjectCurve(GenericBinding binding, string path, float time, float value)
        {
            if (binding.attribute == CRC.CalculateDigestAscii("m_IsActive"))
            {
                FloatCurve curve = new FloatCurve(path, "m_IsActive", ClassIDType.GameObject, new PPtr<MonoScript>(0, 0, null));
                AddFloatKeyframe(curve, time, value);
                return;
            }
            else
            {
                // that means that dev exported animation clip with missing component
                FloatCurve curve = new FloatCurve(path, MissedPropertyPrefix + binding.attribute, ClassIDType.GameObject, new PPtr<MonoScript>(0, 0, null));
                AddFloatKeyframe(curve, time, value);
            }
        }

        private void AddScriptCurve(GenericBinding binding, string path, float time, float value)
        {
#warning TODO:
            FloatCurve curve = new FloatCurve(path, ScriptPropertyPrefix + binding.attribute, ClassIDType.MonoBehaviour, binding.script.Cast<MonoScript>());
            AddFloatKeyframe(curve, time, value);
        }

        private void AddEngineCurve(GenericBinding binding, string path, float time, float value)
        {
#warning TODO:
            FloatCurve curve = new FloatCurve(path, TypeTreePropertyPrefix + binding.attribute, binding.typeID, new PPtr<MonoScript>(0, 0, null));
            AddFloatKeyframe(curve, time, value);
        }

        private void AddAnimatorMuscleCurve(GenericBinding binding, float time, float value)
        {
            FloatCurve curve = new FloatCurve(string.Empty, binding.GetHumanoidMuscle().ToAttributeString(), ClassIDType.Animator, new PPtr<MonoScript>(0, 0, null));
            AddFloatKeyframe(curve, time, value);
        }

        private void AddFloatKeyframe(FloatCurve curve, float time, float value)
        {
            if (!m_floats.TryGetValue(curve, out List<Keyframe<Float>> floatCurve))
            {
                floatCurve = new List<Keyframe<Float>>();
                m_floats.Add(curve, floatCurve);
            }

            Keyframe<Float> floatKey = new Keyframe<Float>(time, value, default, default, AnimationClipExtensions.DefaultFloatWeight);
            floatCurve.Add(floatKey);
        }

        private void AddPPtrKeyframe(PPtrCurve curve, AnimationClipBindingConstant bindings, float time, int index)
        {
            if (!m_pptrs.TryGetValue(curve, out List<PPtrKeyframe> pptrCurve))
            {
                pptrCurve = new List<PPtrKeyframe>();
                m_pptrs.Add(curve, pptrCurve);
                AddPPtrKeyframe(curve, bindings, 0.0f, index - 1);
            }

            PPtr<Object> value = bindings.pptrCurveMapping[index];
            PPtrKeyframe pptrKey = new PPtrKeyframe(time, value);
            pptrCurve.Add(pptrKey);
        }

        private int GetNextCurve(StreamedClip.StreamedFrame frame, int currentCurve)
        {
            var curve = frame.keyList[currentCurve];
            int i = currentCurve + 1;
            for (; i < frame.keyList.Count; i++)
            {
                if (frame.keyList[i].index != curve.index)
                {
                    return i;
                }
            }
            return i;
        }

        private (GenericBinding, string) FindBinding(AnimationClipBindingConstant bindings, Dictionary<uint, string> tos, int index)
        {
            if (!m_bindings.TryGetValue(index, out var found))
            {
                var binding = bindings.FindBinding(index);
                m_bindings.Add(index, found = (binding, GetCurvePath(tos, binding.path)));
            }
            return found;
        }

        private static string GetCurvePath(Dictionary<uint, string> tos, uint hash)
        {
            if (tos.TryGetValue(hash, out string path))
            {
                return path;
            }
            else
            {
                return UnknownPathPrefix + hash;
            }
        }
        
    }
}