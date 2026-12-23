using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AnimeStudio.FbxCheck
{
    // float curves are skipped, ModelConverter only uses them for blendshapes
    public static partial class YamlClip
    {
        [GeneratedRegex(@"^  m_(\w+):")]
        private static partial Regex Section();

        [GeneratedRegex(@"\{x: ([^,]+), y: ([^,]+), z: ([^,}]+)(?:, w: ([^}]+))?\}")]
        private static partial Regex Vector();

        public static AnimationClip Load(string file)
        {
            var clip = (AnimationClip)RuntimeHelpers.GetUninitializedObject(typeof(AnimationClip));
            clip.m_Legacy = true;
            clip.m_RotationCurves = new List<QuaternionCurve>();
            clip.m_CompressedRotationCurves = new List<CompressedAnimationCurve>();
            clip.m_EulerCurves = new List<Vector3Curve>();
            clip.m_PositionCurves = new List<Vector3Curve>();
            clip.m_ScaleCurves = new List<Vector3Curve>();
            clip.m_FloatCurves = new List<FloatCurve>();
            clip.m_Name = Path.GetFileNameWithoutExtension(file);

            string section = null;
            float time = 0;
            var quats = new List<(float, Quaternion)>();
            var vecs = new List<(float, Vector3)>();

            foreach (var line in File.ReadLines(file))
            {
                var m = Section().Match(line);
                if (m.Success)
                {
                    section = m.Groups[1].Value;
                    if (section == "Name")
                        clip.m_Name = line[(line.IndexOf(':') + 1)..].Trim();
                    else if (section == "SampleRate")
                        clip.m_SampleRate = F(line[(line.IndexOf(':') + 1)..]);
                    quats.Clear();
                    vecs.Clear();
                    continue;
                }
                if (section is not ("RotationCurves" or "EulerCurves" or "PositionCurves" or "ScaleCurves"))
                    continue;

                var trimmed = line.TrimStart();
                var indent = line.Length - trimmed.Length;
                if (indent == 8 && trimmed.StartsWith("time: "))
                {
                    time = F(trimmed[6..]);
                }
                else if (indent == 8 && trimmed.StartsWith("value: "))
                {
                    var v = Vector().Match(trimmed);
                    if (section == "RotationCurves")
                        quats.Add((time, new Quaternion(F(v.Groups[1].Value), F(v.Groups[2].Value), F(v.Groups[3].Value), F(v.Groups[4].Value))));
                    else
                        vecs.Add((time, new Vector3(F(v.Groups[1].Value), F(v.Groups[2].Value), F(v.Groups[3].Value))));
                }
                else if (indent == 4 && trimmed.StartsWith("path:"))
                {
                    var path = trimmed[5..].Trim();
                    if (section == "RotationCurves")
                    {
                        var curve = new QuaternionCurve(path);
                        foreach (var (t, q) in quats)
                            curve.curve.m_Curve.Add(new Keyframe<Quaternion>(t, q, default, default, default));
                        clip.m_RotationCurves.Add(curve);
                    }
                    else
                    {
                        var curve = new Vector3Curve(path);
                        foreach (var (t, v) in vecs)
                            curve.curve.m_Curve.Add(new Keyframe<Vector3>(t, v, default, default, default));
                        (section switch
                        {
                            "EulerCurves" => clip.m_EulerCurves,
                            "PositionCurves" => clip.m_PositionCurves,
                            _ => clip.m_ScaleCurves,
                        }).Add(curve);
                    }
                    quats.Clear();
                    vecs.Clear();
                }
            }
            return clip;
        }

        private static float F(string s) => float.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
    }
}
