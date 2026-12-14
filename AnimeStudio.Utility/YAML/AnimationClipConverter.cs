using System;
using System.Linq;
using System.Collections.Generic;

namespace AnimeStudio
{
    public class AnimationClipConverter
    {
        private const string UnknownPathPrefix = "path_";

        private readonly Game game;
        private readonly AnimationClip animationClip;
        private readonly ClipNames m_names;
        private readonly CustomCurveResolver m_customCurveResolver;

        private readonly Dictionary<string, Vector3Curve> m_translations = new Dictionary<string, Vector3Curve>();
        private readonly Dictionary<string, QuaternionCurve> m_rotations = new Dictionary<string, QuaternionCurve>();
        private readonly Dictionary<string, Vector3Curve> m_scales = new Dictionary<string, Vector3Curve>();
        private readonly Dictionary<string, Vector3Curve> m_eulers = new Dictionary<string, Vector3Curve>();
        private readonly Dictionary<FloatCurve, FloatCurve> m_floats = new Dictionary<FloatCurve, FloatCurve>();
        private readonly Dictionary<PPtrCurve, PPtrCurve> m_pptrs = new Dictionary<PPtrCurve, PPtrCurve>();

        private readonly Dictionary<int, (GenericBinding Binding, string Path)> m_bindings = new Dictionary<int, (GenericBinding, string)>();
        private readonly Dictionary<GenericBinding, FloatCurve> m_floatsOf = new Dictionary<GenericBinding, FloatCurve>();
        private readonly Dictionary<GenericBinding, PPtrCurve> m_pptrsOf = new Dictionary<GenericBinding, PPtrCurve>();

        public List<Vector3Curve> Translations { get; private set; }
        public List<QuaternionCurve> Rotations { get; private set; }
        public List<Vector3Curve> Scales { get; private set; }
        public List<Vector3Curve> Eulers { get; private set; }
        public List<FloatCurve> Floats { get; private set; }
        public List<PPtrCurve> PPtrs { get; private set; }
        public bool HasAcl => animationClip.m_MuscleClip.m_Clip.m_ACLClip.IsSet;

        public AnimationClipConverter(AnimationClip clip, AssemblyLoader assemblies = null)
        {
            game = clip.assetsFile.game;
            animationClip = clip;
            m_names = ClipNames.For(clip);
            m_customCurveResolver = new CustomCurveResolver(clip, m_names, assemblies);
        }

        public static AnimationClipConverter Process(AnimationClip clip, AssemblyLoader assemblies = null)
        {
            var converter = new AnimationClipConverter(clip, assemblies);
            converter.ProcessInner();
            return converter;
        }

        private void ProcessInner()
        {
            var m_Clip = animationClip.m_MuscleClip.m_Clip;
            var bindings = animationClip.m_ClipBindingConstant ?? m_Clip.ConvertValueArrayToGenericBinding();

            var streamedFrames = m_Clip.m_StreamedClip.ReadFrames();
            var lastDenseFrame = m_Clip.m_DenseClip.m_FrameCount > 0 ? m_Clip.m_DenseClip.m_FrameCount / m_Clip.m_DenseClip.m_SampleRate : 0;
            var lastSampleFrame = streamedFrames.Count > 1 ? streamedFrames[streamedFrames.Count - 2].time : 0.0f;
            var lastFrame = Math.Max(lastDenseFrame, lastSampleFrame);

            if (m_Clip.m_ACLClip.IsSet && game.Hooks.AclFormat != AclFormat.StarRail)
            {
                var lastACLFrame = ProcessACLClip(m_Clip, bindings);
                lastFrame = Math.Max(lastFrame, lastACLFrame);
            }
            ProcessStreams(streamedFrames, bindings);
            ProcessDenses(m_Clip, bindings);
            if (m_Clip.m_ACLClip.IsSet && game.Hooks.AclFormat == AclFormat.StarRail)
            {
                var lastACLFrame = ProcessACLClip(m_Clip, bindings);
                lastFrame = Math.Max(lastFrame, lastACLFrame);
            }
            if (m_Clip.m_ConstantClip != null)
            {
                ProcessConstant(m_Clip, bindings, lastFrame);
            }
            CreateCurves();
        }

        private void CreateCurves()
        {
            Translations = m_translations.Values.ToList();
            Rotations = m_rotations.Values.ToList();
            Scales = m_scales.Values.ToList();
            Eulers = m_eulers.Values.ToList();
            Floats = m_floats.Values.ToList();
            PPtrs = m_pptrs.Values.ToList();
        }

        private void ProcessStreams(List<StreamedClip.StreamedFrame> streamFrames, AnimationClipBindingConstant bindings)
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
                    var (binding, path) = FindBinding(bindings, index);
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
                    else
                    {
                        // objects are only stored when they change, the first frame has the one the clip starts with
                        if (binding.isPPtrCurve == 1 && frame.time > 0 && lastKeys.TryGetValue(curve.index, out var first) && first.Frame == 0)
                            AddCurveKey(bindings, binding, path, 0, streamFrames[0].keyList[first.Curve].value);
                        AddCurveKey(bindings, binding, path, frame.time, curve.value);
                        curveIndex = GetNextCurve(frame, curveIndex);
                    }
                }
                RememberKeys(frameIndex);
            }
        }

        private void ProcessDenses(Clip clip, AnimationClipBindingConstant bindings)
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
                    var (binding, path) = FindBinding(bindings, index);
                    var framePosition = frameOffset + curveIndex;
                    if (binding.typeID == ClassIDType.Transform)
                    {
                        AddTransformCurve(time, binding.attribute, dense.m_SampleArray, slopeValues, slopeValues, framePosition, path);
                        curveIndex += binding.GetDimension();
                    }
                    else
                    {
                        AddCurveKey(bindings, binding, path, time, dense.m_SampleArray[framePosition]);
                        curveIndex++;
                    }
                }
            }
        }
        private float ProcessACLClip(Clip clip, AnimationClipBindingConstant bindings)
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
                    var (binding, path) = FindBinding(bindings, index);
                    int framePosition = frameOffset + curveIndex;
                    if (binding.typeID == ClassIDType.Transform)
                    {
                        AddTransformCurve(time, binding.attribute, values, slopeValues, slopeValues, framePosition, path);
                        curveIndex += binding.GetDimension();
                    }
                    else
                    {
                        AddCurveKey(bindings, binding, path, time, values[framePosition]);
                        curveIndex++;
                    }
                }
            }

            return frameCount > 0 ? times[frameCount - 1] : 0;
        }
        private void ProcessConstant(Clip clip, AnimationClipBindingConstant bindings, float lastFrame)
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
                    var (binding, path) = FindBinding(bindings, index);
                    if (binding.typeID == ClassIDType.Transform)
                    {
                        AddTransformCurve(time, binding.attribute, constant.data, slopeValues, slopeValues, curveIndex, path);
                        curveIndex += binding.GetDimension();
                    }
                    else
                    {
                        AddCurveKey(bindings, binding, path, time, constant.data[curveIndex]);
                        curveIndex++;
                    }
                }
            }
        }

        private void AddCurveKey(AnimationClipBindingConstant bindings, GenericBinding binding, string path, float time, float value)
        {
            if (binding.isPPtrCurve == 1)
            {
                if (!m_pptrsOf.TryGetValue(binding, out var objects))
                {
                    var added = new PPtrCurve(path, NameOf(binding, path), binding.typeID, binding.script.Cast<MonoScript>());
                    if (!m_pptrs.TryGetValue(added, out objects))
                        m_pptrs.Add(added, objects = added);
                    m_pptrsOf.Add(binding, objects);
                }
                var index = (int)value;
                var mapping = bindings.pptrCurveMapping;
                objects.curve.Add(new PPtrKeyframe(time, index >= 0 && index < mapping.Count ? mapping[index] : new PPtr<Object>(0, 0, null)));
                return;
            }

            if (!m_floatsOf.TryGetValue(binding, out var floats))
            {
                var isMuscle = (BindingCustomType)binding.customType == BindingCustomType.AnimatorMuscle;
                var added = isMuscle
                    ? new FloatCurve(string.Empty, binding.GetHumanoidMuscle().ToAttributeString(), ClassIDType.Animator, new PPtr<MonoScript>(0, 0, null))
                    : new FloatCurve(path, NameOf(binding, path), binding.typeID, binding.script.Cast<MonoScript>());
                if (!m_floats.TryGetValue(added, out floats))
                    m_floats.Add(added, floats = added);
                m_floatsOf.Add(binding, floats);
            }
            floats.curve.m_Curve.Add(new Keyframe<Float>(time, value, default, default, AnimationClipExtensions.DefaultFloatWeight));
        }

        private string NameOf(GenericBinding binding, string path) =>
            m_customCurveResolver.ToAttributeName(binding, path.StartsWith(UnknownPathPrefix, StringComparison.Ordinal) ? null : path);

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

        private (GenericBinding, string) FindBinding(AnimationClipBindingConstant bindings, int index)
        {
            if (!m_bindings.TryGetValue(index, out var found))
            {
                var binding = bindings.FindBinding(index);
                m_bindings.Add(index, found = (binding, m_names.PathOf(binding.path) ?? UnknownPathPrefix + binding.path));
            }
            return found;
        }
    }
}
