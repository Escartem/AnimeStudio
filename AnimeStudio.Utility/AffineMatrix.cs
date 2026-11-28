using System;

namespace AnimeStudio
{
    // in doubles, objects can be far from the center of a scene
    internal sealed class AffineMatrix
    {
        private readonly double[,] m;

        private AffineMatrix(double[,] m) => this.m = m;

        public bool IsMirrored => Determinant < 0;

        private double Determinant => Minor(0, 0) * m[0, 0] + Minor(0, 1) * m[0, 1] + Minor(0, 2) * m[0, 2];

        public static AffineMatrix World(ImportedFrame frame)
        {
            var world = Local(frame);
            while ((frame = frame.Parent) != null)
                world = Local(frame) * world;
            return world;
        }

        private static AffineMatrix Local(ImportedFrame frame)
        {
            double x = frame.LocalRotation.X, y = frame.LocalRotation.Y, z = frame.LocalRotation.Z, w = frame.LocalRotation.W;
            var length = x * x + y * y + z * z + w * w;
            var n = length > 0 ? 2 / length : 0;
            var (p, s) = (frame.LocalPosition, frame.LocalScale);
            return new AffineMatrix(new[,]
            {
                { (1 - n * (y * y + z * z)) * s.X, n * (x * y - z * w) * s.Y, n * (x * z + y * w) * s.Z, p.X },
                { n * (x * y + z * w) * s.X, (1 - n * (x * x + z * z)) * s.Y, n * (y * z - x * w) * s.Z, p.Y },
                { n * (x * z - y * w) * s.X, n * (y * z + x * w) * s.Y, (1 - n * (x * x + y * y)) * s.Z, p.Z },
            });
        }

        public static AffineMatrix operator *(AffineMatrix a, AffineMatrix b)
        {
            var r = new double[3, 4];
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 4; j++)
                    r[i, j] = a.m[i, 0] * b.m[0, j] + a.m[i, 1] * b.m[1, j] + a.m[i, 2] * b.m[2, j] + (j == 3 ? a.m[i, 3] : 0);
            }
            return new AffineMatrix(r);
        }

        public AffineMatrix Inverse()
        {
            var determinant = Determinant;
            if (Math.Abs(determinant) < 1e-18)
                return new AffineMatrix(new double[,] { { 1, 0, 0, 0 }, { 0, 1, 0, 0 }, { 0, 0, 1, 0 } });
            var r = new double[3, 4];
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                    r[i, j] = Minor(j, i) / determinant;
            }
            for (var i = 0; i < 3; i++)
                r[i, 3] = -(r[i, 0] * m[0, 3] + r[i, 1] * m[1, 3] + r[i, 2] * m[2, 3]);
            return new AffineMatrix(r);
        }

        private double Minor(int row, int column)
        {
            int a = (row + 1) % 3, b = (row + 2) % 3, c = (column + 1) % 3, d = (column + 2) % 3;
            return m[a, c] * m[b, d] - m[a, d] * m[b, c];
        }

        public Vector3 Point(Vector3 v) => new((float)(m[0, 0] * v.X + m[0, 1] * v.Y + m[0, 2] * v.Z + m[0, 3]),
            (float)(m[1, 0] * v.X + m[1, 1] * v.Y + m[1, 2] * v.Z + m[1, 3]),
            (float)(m[2, 0] * v.X + m[2, 1] * v.Y + m[2, 2] * v.Z + m[2, 3]));

        public Vector3 Direction(Vector3 v) => Normalize(m[0, 0] * v.X + m[0, 1] * v.Y + m[0, 2] * v.Z,
            m[1, 0] * v.X + m[1, 1] * v.Y + m[1, 2] * v.Z,
            m[2, 0] * v.X + m[2, 1] * v.Y + m[2, 2] * v.Z);

        public Vector3 Normal(Vector3 v)
        {
            var sign = Math.Sign(Determinant);
            return Normalize(sign * (Minor(0, 0) * v.X + Minor(0, 1) * v.Y + Minor(0, 2) * v.Z),
                sign * (Minor(1, 0) * v.X + Minor(1, 1) * v.Y + Minor(1, 2) * v.Z),
                sign * (Minor(2, 0) * v.X + Minor(2, 1) * v.Y + Minor(2, 2) * v.Z));
        }

        private static Vector3 Normalize(double x, double y, double z)
        {
            var length = Math.Sqrt(x * x + y * y + z * z);
            return length > 0 ? new Vector3((float)(x / length), (float)(y / length), (float)(z / length)) : Vector3.Zero;
        }
    }
}
