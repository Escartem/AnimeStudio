using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.FbxExport;

namespace AnimeStudio.FbxCheck
{
    public static class MatrixTest
    {
        public static void Run(IImported imported, string sdkFile)
        {
            var (records, _) = FbxBinaryReader.Read(sdkFile);
            var objects = records.First(r => r.Name == "Objects");
            var sdk = new Dictionary<string, (double[] T, double[] TL)>();
            foreach (var o in objects.Children.Where(o => o.Name == "Deformer" && (string)o.Values[2] == "Cluster"))
            {
                var name = ((string)o.Values[1]).Split('\0')[0];
                var t = (double[])o.Children.First(c => c.Name == "Transform").Values[0];
                var tl = (double[])o.Children.First(c => c.Name == "TransformLink").Values[0];
                sdk.TryAdd(name, (t, tl));
            }

            var mesh = imported.MeshList.First(m => m.Path.EndsWith("/Body"));
            {
                var bone = mesh.BoneList.First(b => sdk.ContainsKey(b.Path[(b.Path.LastIndexOf('/') + 1)..] + "Cluster"));
                var expected = sdk[bone.Path[(bone.Path.LastIndexOf('/') + 1)..] + "Cluster"];
                var b = new DMat();
                for (var r = 0; r < 4; r++)
                    for (var c = 0; c < 4; c++)
                        b.M[r, c] = bone.Matrix[r, c];
                string Fmt(double[] a) => string.Join(" ", a.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
                Console.WriteLine($"bone {bone.Path}\n  bone   {Fmt(b.ToArray())}\n  sdk TL {Fmt(expected.TL)}\n  inv    {Fmt(b.Inverse().ToArray())}\n  sdk T  {Fmt(expected.T)}");
                var tl = new DMat();
                for (var i = 0; i < 16; i++)
                    tl.M[i / 4, i % 4] = expected.TL[i];
                Console.WriteLine($"  ortho  {Fmt(OrthoInverse(b).ToArray())}");
                Console.WriteLine($"  bone*sdkTL {Fmt((b * tl).ToArray())}\n  sdkTL*bone {Fmt((tl * b).ToArray())}");
            }
            var candidates = new (string Name, Func<DMat, DMat> Inverse)[]
            {
                ("gauss-jordan", m => m.Inverse()),
                ("cofactor", Cofactor),
                ("float gauss-jordan", m => ToFloat(ToFloat(m).Inverse())),
                ("float input", m => ToFloat(m).Inverse()),
                ("rows normalized, transpose", m => Decomposed(m, rebuild: false)),
                ("euler rebuilt rotation", m => Decomposed(m, rebuild: true)),
                ("transpose / column norm^2", OrthoInverse),
            };
            foreach (var (name, inverse) in candidates)
            {
                double worstTL = 0, worstT = 0;
                foreach (var bone in mesh.BoneList)
                {
                    var boneName = bone.Path[(bone.Path.LastIndexOf('/') + 1)..] + "Cluster";
                    if (!sdk.TryGetValue(boneName, out var expected))
                        continue;
                    var b = new DMat();
                    for (var r = 0; r < 4; r++)
                        for (var c = 0; c < 4; c++)
                            b.M[r, c] = bone.Matrix[r, c];
                    var tl = inverse(b);
                    var t = inverse(tl);
                    worstTL = Math.Max(worstTL, MaxDiff(tl.ToArray(), expected.TL));
                    worstT = Math.Max(worstT, MaxDiff(t.ToArray(), expected.T));
                }
                Console.WriteLine($"{name}: TransformLink max diff {worstTL:G3}, Transform max diff {worstT:G3}");
            }
        }

        private static double MaxDiff(double[] a, double[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Max();

        private static DMat ToFloat(DMat m)
        {
            var r = new DMat();
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                    r.M[i, j] = (float)m.M[i, j];
            return r;
        }

        // Trans(-T) * R^T * Scale(1/S)
        private static DMat Decomposed(DMat m, bool rebuild)
        {
            var s = new double[3];
            var rot = DMat.Identity();
            for (var r = 0; r < 3; r++)
            {
                s[r] = Math.Sqrt(m.M[r, 0] * m.M[r, 0] + m.M[r, 1] * m.M[r, 1] + m.M[r, 2] * m.M[r, 2]);
                for (var c = 0; c < 3; c++)
                    rot.M[r, c] = m.M[r, c] / s[r];
            }
            if (rebuild)
                rot = DMat.Rotation(rot.GetEuler());
            var rt = DMat.Identity();
            for (var r = 0; r < 3; r++)
                for (var c = 0; c < 3; c++)
                    rt.M[r, c] = rot.M[c, r];
            var t = m.GetTranslation();
            return DMat.Translation(new DVec3(-t.X, -t.Y, -t.Z)) * rt * DMat.Scaling(new DVec3(1 / s[0], 1 / s[1], 1 / s[2]));
        }

        // transpose, each row divided by the squared length of the matching column
        private static DMat OrthoInverse(DMat m)
        {
            var r = DMat.Identity();
            for (var i = 0; i < 3; i++)
            {
                var n = m.M[0, i] * m.M[0, i] + m.M[1, i] * m.M[1, i] + m.M[2, i] * m.M[2, i];
                for (var j = 0; j < 3; j++)
                    r.M[i, j] = m.M[j, i] / n;
            }
            for (var c = 0; c < 3; c++)
                r.M[3, c] = -(m.M[3, 0] * r.M[0, c] + m.M[3, 1] * r.M[1, c] + m.M[3, 2] * r.M[2, c]);
            return r;
        }

        private static DMat Cofactor(DMat m)
        {
            var a = m.M;
            double det3 = a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
            var r = DMat.Identity();
            r.M[0, 0] = (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) / det3;
            r.M[0, 1] = (a[0, 2] * a[2, 1] - a[0, 1] * a[2, 2]) / det3;
            r.M[0, 2] = (a[0, 1] * a[1, 2] - a[0, 2] * a[1, 1]) / det3;
            r.M[1, 0] = (a[1, 2] * a[2, 0] - a[1, 0] * a[2, 2]) / det3;
            r.M[1, 1] = (a[0, 0] * a[2, 2] - a[0, 2] * a[2, 0]) / det3;
            r.M[1, 2] = (a[0, 2] * a[1, 0] - a[0, 0] * a[1, 2]) / det3;
            r.M[2, 0] = (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]) / det3;
            r.M[2, 1] = (a[0, 1] * a[2, 0] - a[0, 0] * a[2, 1]) / det3;
            r.M[2, 2] = (a[0, 0] * a[1, 1] - a[0, 1] * a[1, 0]) / det3;
            for (var c = 0; c < 3; c++)
                r.M[3, c] = -(a[3, 0] * r.M[0, c] + a[3, 1] * r.M[1, c] + a[3, 2] * r.M[2, c]);
            return r;
        }
    }
}
