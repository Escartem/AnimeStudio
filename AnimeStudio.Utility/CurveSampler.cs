using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AnimeStudio
{
    // values at each frame like the game plays them, the tangents don't survive in a model
    internal static class CurveSampler
    {
        public delegate void AddKey(float time, ReadOnlySpan<float> values);

        private const double SameTime = 1e-4;

        public static void Sample(StreamedClip clip, float rate, float stop, Action<float, float[]> add)
        {
            var frames = clip.ReadFrames();
            if (frames.Count < 3)
                return;
            var values = new float[clip.curveCount];
            var keys = new (float Time, float[] Coefficients)[clip.curveCount];
            void SetKeys(int frame, float time)
            {
                foreach (var key in frames[frame].keyList)
                {
                    if (key.index >= 0 && key.index < keys.Length)
                        keys[key.index] = (time, key.coeff);
                }
            }

            SetKeys(0, float.NegativeInfinity);
            var next = 1;
            foreach (var time in Times(frames[1].time, Math.Max(stop, frames[^2].time), rate))
            {
                for (; next < frames.Count - 1 && frames[next].time <= time + SameTime; next++)
                    SetKeys(next, frames[next].time);
                for (var i = 0; i < values.Length; i++)
                {
                    var (start, c) = keys[i];
                    if (c == null)
                        continue;
                    var t = float.IsInfinity(start) ? 0 : Math.Max(0, time - start);
                    values[i] = ((c[0] * t + c[1]) * t + c[2]) * t + c[3];
                }
                add(time, values);
            }
        }

        public static void Sample<T>(List<Keyframe<T>> keys, float rate, AddKey add) where T : unmanaged, IYAMLExportable
        {
            if (keys.Count == 0)
                return;
            var values = new float[Marshal.SizeOf<T>() / sizeof(float)];
            var index = 0;
            foreach (var time in Times(keys[0].time, keys[^1].time, rate))
            {
                while (index + 1 < keys.Count && keys[index + 1].time <= time + SameTime)
                    index++;
                var a = keys[index];
                var b = keys[Math.Min(index + 1, keys.Count - 1)];
                for (var i = 0; i < values.Length; i++)
                    values[i] = Evaluate(a, b, i, time);
                add(time, values);
            }
        }

        private static float Evaluate<T>(Keyframe<T> a, Keyframe<T> b, int i, float time) where T : unmanaged, IYAMLExportable
        {
            var (from, to, leave, arrive) = (Get(a.value, i), Get(b.value, i), Get(a.outSlope, i), Get(b.inSlope, i));
            var length = b.time - a.time;
            var x = length > 0 ? Math.Clamp((time - a.time) / (double)length, 0, 1) : 0;
            // infinite slopes are steps
            if (x == 0 || !float.IsFinite(leave) || !float.IsFinite(arrive))
                return x == 1 ? to : from;

            var leaveWeight = (a.weightedMode & 2) != 0 ? Get(a.outWeight, i) : 1 / 3.0;
            var arriveWeight = (b.weightedMode & 1) != 0 ? Get(b.inWeight, i) : 1 / 3.0;
            var t = x;
            if ((a.weightedMode & 2) != 0 || (b.weightedMode & 1) != 0)
            {
                double low = 0, high = 1;
                for (var step = 0; step < 24; step++)
                {
                    t = (low + high) / 2;
                    if (Bezier(0, leaveWeight, 1 - arriveWeight, 1, t) < x)
                        low = t;
                    else
                        high = t;
                }
            }
            return (float)Bezier(from, from + leave * leaveWeight * length, to - arrive * arriveWeight * length, to, t);
        }

        private static double Bezier(double a, double b, double c, double d, double t)
        {
            var u = 1 - t;
            return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
        }

        private static float Get<T>(T value, int index) where T : unmanaged =>
            MemoryMarshal.Cast<T, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1))[index];

        private static IEnumerable<float> Times(float first, float last, float rate)
        {
            yield return first;
            if (!(last > first) || !float.IsFinite(last))
                yield break;
            if (!(rate > 0))
                rate = 60;
            for (var i = 1; first + i / (double)rate < last - SameTime; i++)
                yield return (float)(first + i / (double)rate);
            yield return last;
        }
    }
}
