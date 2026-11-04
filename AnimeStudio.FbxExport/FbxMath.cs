using System;

namespace AnimeStudio.FbxExport
{
    public readonly record struct DVec3(double X, double Y, double Z)
    {
        public static readonly DVec3 Zero = new(0, 0, 0);
        public static readonly DVec3 One = new(1, 1, 1);
    }

    // like FbxAMatrix, translation in row 3, points are row vectors (p' = p * M)
    public sealed class DMat
    {
        public readonly double[,] M = new double[4, 4];

        public static DMat Identity()
        {
            var m = new DMat();
            for (var i = 0; i < 4; i++)
                m.M[i, i] = 1;
            return m;
        }

        public static DMat operator *(DMat a, DMat b)
        {
            var r = new DMat();
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                {
                    double s = 0;
                    for (var k = 0; k < 4; k++)
                        s += a.M[i, k] * b.M[k, j];
                    r.M[i, j] = s;
                }
            return r;
        }

        public double[] ToArray()
        {
            var a = new double[16];
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                    a[i * 4 + j] = M[i, j];
            return a;
        }

        public static DMat FromArray(float[] values)
        {
            var m = new DMat();
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                    m.M[i, j] = values[i * 4 + j];
            return m;
        }

        public static DMat Translation(DVec3 t)
        {
            var m = Identity();
            m.M[3, 0] = t.X;
            m.M[3, 1] = t.Y;
            m.M[3, 2] = t.Z;
            return m;
        }

        public static DMat Scaling(DVec3 s)
        {
            var m = Identity();
            m.M[0, 0] = s.X;
            m.M[1, 1] = s.Y;
            m.M[2, 2] = s.Z;
            return m;
        }

        // degrees, X first, then Y, then Z
        public static DMat Rotation(DVec3 euler)
        {
            const double toRad = Math.PI / 180.0;
            double cx = Math.Cos(euler.X * toRad), sx = Math.Sin(euler.X * toRad);
            double cy = Math.Cos(euler.Y * toRad), sy = Math.Sin(euler.Y * toRad);
            double cz = Math.Cos(euler.Z * toRad), sz = Math.Sin(euler.Z * toRad);
            var m = Identity();
            m.M[0, 0] = cy * cz;
            m.M[0, 1] = cy * sz;
            m.M[0, 2] = -sy;
            m.M[1, 0] = sx * sy * cz - cx * sz;
            m.M[1, 1] = sx * sy * sz + cx * cz;
            m.M[1, 2] = sx * cy;
            m.M[2, 0] = cx * sy * cz + sx * sz;
            m.M[2, 1] = cx * sy * sz - sx * cz;
            m.M[2, 2] = cx * cy;
            return m;
        }

        public static DMat TRS(DVec3 t, DVec3 r, DVec3 s) => Scaling(s) * Rotation(r) * Translation(t);

        // same arithmetic as FbxAMatrix::SetQ, the angles match the SDK bit for bit
        public static DMat FromQuaternion(double x, double y, double z, double w)
        {
            var s = 2.0 / (x * x + y * y + z * z + w * w) / 2;
            double x2 = (x + x) * s, y2 = (y + y) * s, z2 = (z + z) * s;
            double xx = x * x2, xy = x * y2, xz = x * z2;
            double yy = y * y2, yz = y * z2, zz = z * z2;
            double wx = w * x2, wy = w * y2, wz = w * z2;
            var m = Identity();
            m.M[0, 0] = 1.0 - (yy + zz);
            m.M[0, 1] = xy + wz;
            m.M[0, 2] = xz - wy;
            m.M[1, 0] = xy - wz;
            m.M[1, 1] = 1.0 - (xx + zz);
            m.M[1, 2] = yz + wx;
            m.M[2, 0] = xz + wy;
            m.M[2, 1] = yz - wx;
            m.M[2, 2] = 1.0 - (xx + yy);
            return m;
        }

        public DVec3 GetEuler()
        {
            const double toDeg = 180.0 / Math.PI;
            double x, y, z;
            var sy = -M[0, 2];
            if (sy >= 1.0 - 1e-12 || sy <= -1.0 + 1e-12)
            {
                // gimbal lock, Z goes into X
                y = sy > 0 ? Math.PI / 2 : -Math.PI / 2;
                z = 0;
                x = Math.Atan2(sy > 0 ? M[1, 0] : -M[1, 0], M[1, 1]);
            }
            else
            {
                y = Math.Asin(sy);
                x = Math.Atan2(M[1, 2], M[2, 2]);
                z = Math.Atan2(M[0, 1], M[0, 0]);
            }
            return new DVec3(x * toDeg, y * toDeg, z * toDeg);
        }

        public DVec3 GetTranslation() => new(M[3, 0], M[3, 1], M[3, 2]);

        public DMat Inverse()
        {
            // Gauss-Jordan with partial pivoting
            var a = new double[4, 8];
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 4; j++)
                    a[i, j] = M[i, j];
                a[i, 4 + i] = 1;
            }
            for (var c = 0; c < 4; c++)
            {
                var pivot = c;
                for (var r = c + 1; r < 4; r++)
                    if (Math.Abs(a[r, c]) > Math.Abs(a[pivot, c]))
                        pivot = r;
                if (pivot != c)
                    for (var j = 0; j < 8; j++)
                        (a[c, j], a[pivot, j]) = (a[pivot, j], a[c, j]);
                var d = a[c, c];
                if (d == 0)
                    return Identity();
                for (var j = 0; j < 8; j++)
                    a[c, j] /= d;
                for (var r = 0; r < 4; r++)
                {
                    if (r == c)
                        continue;
                    var f = a[r, c];
                    if (f == 0)
                        continue;
                    for (var j = 0; j < 8; j++)
                        a[r, j] -= f * a[c, j];
                }
            }
            var inv = new DMat();
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                    inv.M[i, j] = a[i, 4 + j];
            return inv;
        }
    }

    public static class FbxMath
    {
        public static Vector3 QuaternionToEuler(Quaternion q)
        {
            var e = DMat.FromQuaternion(q.X, q.Y, q.Z, q.W).GetEuler();
            return new Vector3((float)e.X, (float)e.Y, (float)e.Z);
        }

        public static Quaternion EulerToQuaternion(Vector3 v)
        {
            const double toRad = Math.PI / 360.0;
            double cx = Math.Cos(v.X * toRad), sx = Math.Sin(v.X * toRad);
            double cy = Math.Cos(v.Y * toRad), sy = Math.Sin(v.Y * toRad);
            double cz = Math.Cos(v.Z * toRad), sz = Math.Sin(v.Z * toRad);
            var w = cz * cy * cx + sz * sy * sx;
            var x = cz * cy * sx - sz * sy * cx;
            var y = cz * sy * cx + sz * cy * sx;
            var z = sz * cy * cx - cz * sy * sx;
            return new Quaternion((float)x, (float)y, (float)z, (float)w);
        }

        public const long TicksPerSecond = 46186158000L;

        // like FbxTime::SetSecondDouble: rounded down to 1/141120000 s, then to ticks (7697693 / 23520)
        public static long SecondsToTicks(double seconds)
        {
            var units = (Int128)Math.Floor(seconds * 141120000.0);
            var scaled = units * 7697693;
            var ticks = scaled / 23520;
            if (scaled % 23520 < 0)
                ticks--;
            return (long)ticks;
        }
    }
}
