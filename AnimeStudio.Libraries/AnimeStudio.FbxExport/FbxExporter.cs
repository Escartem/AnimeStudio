using System;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio.FbxExport
{
    public sealed record FbxExportOptions
    {
        public bool EulerFilter = true;
        public float FilterPrecision = 0.25f;
        public bool ExportAllNodes = true;
        public bool ExportSkins = true;
        public bool ExportAnimations = true;
        public bool ExportBlendShape = true;
        public bool CastToBone;
        public int BoneSize = 10;
        public float ScaleFactor = 1;
        // 6.1, 7.1, 7.2, 7.3, 7.4, 7.5
        public int FbxVersion = 3;
        // 0 binary, 1 ASCII
        public int FbxFormat;
    }

    public static class FbxExporter
    {
        private static readonly int[] Versions = { 6100, 7100, 7200, 7300, 7400, 7500 };

        public static void Export(string path, IImported imported, FbxExportOptions options)
        {
            var file = new FileInfo(path);
            file.Directory?.Create();

            var version = Versions[Math.Clamp(options.FbxVersion, 0, Versions.Length - 1)];

            var scene = new FbxScene
            {
                Version = version,
                UnitScaleFactor = options.ScaleFactor,
                Frames60 = imported.AnimationList.Count > 0 && imported.AnimationList[0].SampleRate.Equals(60.0f),
                FileName = file.Name,
            };
            new FbxSceneBuilder(scene, imported, options, file.DirectoryName).Build();
            List<FbxRecord> records, trailing = null;
            if (version < 7000)
            {
                var document = new Fbx6Document(scene);
                records = document.Build();
                trailing = document.Summary();
            }
            else
            {
                records = scene.BuildDocument();
            }

            using var stream = File.Create(file.FullName);
            if (options.FbxFormat == 1)
            {
                FbxAsciiWriter.Write(stream, records, version);
            }
            else
            {
                FbxBinaryWriter.Write(stream, records, version, trailing);
            }
        }
    }

    // like FbxAnimCurveFilterUnroll: each key takes the equivalent Euler angles closest to the previous key
    internal static class FbxEulerFilter
    {
        public static void Apply(FbxAnimCurve x, FbxAnimCurve y, FbxAnimCurve z, float precision)
        {
            var count = x.Values.Count;
            if (count < 2 || y.Values.Count != count || z.Values.Count != count)
                return;

            x.Default = x.Values[0];
            y.Default = y.Values[0];
            z.Default = z.Values[0];

            var previous = (X: 0.0, Y: 0.0, Z: 0.0);
            for (var i = 0; i < count; i++)
            {
                var raw = (X: (double)x.Values[i], Y: (double)y.Values[i], Z: (double)z.Values[i]);
                // X and Z turn around the same axis there, only their sum or difference matters
                if (Math.Abs(Math.Cos(raw.Y * Math.PI / 180)) < GimbalLock)
                {
                    previous = SplitTurn(raw, previous);
                }
                else
                {
                    var a = Closest(raw, previous);
                    var b = Closest(Flip(raw), previous);
                    previous = Distance(b, previous) <= Distance(a, previous) ? b : a;
                }
                Store(i, previous);
            }

            void Store(int i, (double X, double Y, double Z) v)
            {
                x.Values[i] = (float)v.X;
                y.Values[i] = (float)v.Y;
                z.Values[i] = (float)v.Z;
            }
        }

        private const double GimbalLock = 1e-6, Tie = 1e-9;

        private static (double X, double Y, double Z) SplitTurn((double X, double Y, double Z) v, (double X, double Y, double Z) previous)
        {
            var sign = Math.Sin(v.Y * Math.PI / 180) > 0 ? -1 : 1;
            var turn = v.X + sign * v.Z;
            turn += 360.0 * Math.Floor((previous.X + sign * previous.Z - turn) / 360.0 + 0.5 + Tie);
            var x = (turn + previous.X - sign * previous.Z) / 2;
            return (x, Unwrap(v.Y, previous.Y), sign * (turn - x));
        }

        private static (double X, double Y, double Z) Flip((double X, double Y, double Z) v) =>
            (v.X + 180, 180 - v.Y, v.Z + 180);

        private static double Distance((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
            (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);

        private static (double X, double Y, double Z) Closest((double X, double Y, double Z) v, (double X, double Y, double Z) previous) =>
            (Unwrap(v.X, previous.X), Unwrap(v.Y, previous.Y), Unwrap(v.Z, previous.Z));

        private static double Unwrap(double angle, double previous)
        {
            var turns = (previous - angle) / 360.0;
            return angle + 360.0 * Math.Sign(turns) * Math.Max(0, Math.Ceiling(Math.Abs(turns) - 0.5 - Tie));
        }
    }
}
