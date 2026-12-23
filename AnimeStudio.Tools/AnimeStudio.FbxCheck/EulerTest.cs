using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.FbxCheck
{
    public static class EulerTest
    {
        private delegate (double X, double Y, double Z) Variant(double x, double y, double z, double w);

        public static void Run()
        {
            var rng = new Random(1234);
            var quats = new List<Quaternion>();
            for (var i = 0; i < 20000; i++)
            {
                var q = new Quaternion((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1));
                var n = MathF.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
                quats.Add(new Quaternion(q.X / n, q.Y / n, q.Z / n, q.W / n));
            }
            foreach (var deg in new[] { 90f, -90f, 89.999f, -89.999f, 0f, 180f })
                for (var i = 0; i < 200; i++)
                {
                    var e = new Vector3((float)(rng.NextDouble() * 360 - 180), deg, (float)(rng.NextDouble() * 360 - 180));
                    quats.Add(Fbx.EulerToQuaternion(e));
                }
            quats.Add(new Quaternion(0, 0, 0, 1));
            quats.Add(new Quaternion(1, 0, 0, 0));
            quats.Add(new Quaternion(0, 1, 0, 0));
            quats.Add(new Quaternion(0, 0, 1, 0));

            var expected = quats.Select(Fbx.QuaternionToEuler).ToList();

            var variants = new (string Name, Variant F)[]
            {
                ("plain", (x, y, z, w) => Euler(Plain(x, y, z, w))),
                ("x2 form", (x, y, z, w) => Euler(X2(x, y, z, w, 1))),
                ("x2 form normalized s=2/n", (x, y, z, w) => Euler(X2(x, y, z, w, 2.0 / (x * x + y * y + z * z + w * w) / 2))),
                ("x2 form, rows normalized", (x, y, z, w) => Euler(NormalizeRows(X2(x, y, z, w, 1)))),
                ("plain, rows normalized", (x, y, z, w) => Euler(NormalizeRows(Plain(x, y, z, w)))),
                ("x2 form, quat normalized", (x, y, z, w) => { var n = Math.Sqrt(x * x + y * y + z * z + w * w); return Euler(X2(x / n, y / n, z / n, w / n, 1)); }),
            };

            foreach (var (name, f) in variants)
            {
                int bad = 0, shown = 0;
                for (var i = 0; i < quats.Count; i++)
                {
                    var q = quats[i];
                    var (ex, ey, ez) = f(q.X, q.Y, q.Z, q.W);
                    var got = new Vector3((float)ex, (float)ey, (float)ez);
                    var want = expected[i];
                    if (got.X.Equals(want.X) && got.Y.Equals(want.Y) && got.Z.Equals(want.Z))
                        continue;
                    bad++;
                    if (shown++ < 3)
                        Console.WriteLine($"    q=({q.X:R},{q.Y:R},{q.Z:R},{q.W:R}) sdk=({want.X:R},{want.Y:R},{want.Z:R}) got=({got.X:R},{got.Y:R},{got.Z:R})");
                }
                Console.WriteLine($"{name}: {bad} / {quats.Count} differ");
            }
        }

        private static double[,] Plain(double x, double y, double z, double w)
        {
            var m = new double[3, 3];
            m[0, 0] = 1 - 2 * (y * y + z * z);
            m[0, 1] = 2 * (x * y + w * z);
            m[0, 2] = 2 * (x * z - w * y);
            m[1, 0] = 2 * (x * y - w * z);
            m[1, 1] = 1 - 2 * (x * x + z * z);
            m[1, 2] = 2 * (y * z + w * x);
            m[2, 0] = 2 * (x * z + w * y);
            m[2, 1] = 2 * (y * z - w * x);
            m[2, 2] = 1 - 2 * (x * x + y * y);
            return m;
        }

        private static double[,] X2(double x, double y, double z, double w, double s)
        {
            double x2 = (x + x) * s, y2 = (y + y) * s, z2 = (z + z) * s;
            double xx = x * x2, xy = x * y2, xz = x * z2;
            double yy = y * y2, yz = y * z2, zz = z * z2;
            double wx = w * x2, wy = w * y2, wz = w * z2;
            var m = new double[3, 3];
            m[0, 0] = 1.0 - (yy + zz);
            m[0, 1] = xy + wz;
            m[0, 2] = xz - wy;
            m[1, 0] = xy - wz;
            m[1, 1] = 1.0 - (xx + zz);
            m[1, 2] = yz + wx;
            m[2, 0] = xz + wy;
            m[2, 1] = yz - wx;
            m[2, 2] = 1.0 - (xx + yy);
            return m;
        }

        private static double[,] NormalizeRows(double[,] m)
        {
            for (var r = 0; r < 3; r++)
            {
                var n = Math.Sqrt(m[r, 0] * m[r, 0] + m[r, 1] * m[r, 1] + m[r, 2] * m[r, 2]);
                for (var c = 0; c < 3; c++)
                    m[r, c] /= n;
            }
            return m;
        }

        private static (double, double, double) Euler(double[,] m)
        {
            const double toDeg = 180.0 / Math.PI;
            var sy = -m[0, 2];
            double x, y, z;
            if (sy >= 1.0 - 1e-12 || sy <= -1.0 + 1e-12)
            {
                y = sy > 0 ? Math.PI / 2 : -Math.PI / 2;
                z = 0;
                x = Math.Atan2(sy > 0 ? m[1, 0] : -m[1, 0], m[1, 1]);
            }
            else
            {
                y = Math.Asin(sy);
                x = Math.Atan2(m[1, 2], m[2, 2]);
                z = Math.Atan2(m[0, 1], m[0, 0]);
            }
            return (x * toDeg, y * toDeg, z * toDeg);
        }
    }
}
