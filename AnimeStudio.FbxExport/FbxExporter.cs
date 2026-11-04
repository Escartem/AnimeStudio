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

    // FbxAnimCurveFilterUnroll on XYZ curves: each key takes the equivalent Euler triple closest to the previous key, as is
    // or flipped (x+180, 180-y, z+180), with any multiple of 360 per axis. The first key takes the smallest angles.
    internal static class FbxEulerFilter
    {
        public static void Apply(FbxAnimCurve x, FbxAnimCurve y, FbxAnimCurve z, float precision)
        {
            var count = x.Values.Count;
            if (count == 0 || y.Values.Count != count || z.Values.Count != count)
                return;

            x.Default = x.Values[0];
            y.Default = y.Values[0];
            z.Default = z.Values[0];

            var raw = (X: (double)x.Values[0], Y: (double)y.Values[0], Z: (double)z.Values[0]);
            var flipped = Flip(raw);
            var previous = Sum(flipped) < Sum(raw) ? flipped : raw;
            // Same arithmetic as the others, it turns -0 into 0.
            previous = Closest(previous, previous);
            Store(0, previous);

            for (var i = 1; i < count; i++)
            {
                raw = (x.Values[i], y.Values[i], z.Values[i]);
                var a = Closest(raw, previous);
                var b = Closest(Flip(raw), previous);
                previous = Distance(b, previous) < Distance(a, previous) ? b : a;
                Store(i, previous);
            }

            void Store(int i, (double X, double Y, double Z) v)
            {
                x.Values[i] = (float)v.X;
                y.Values[i] = (float)v.Y;
                z.Values[i] = (float)v.Z;
            }
        }

        private static (double X, double Y, double Z) Flip((double X, double Y, double Z) v) =>
            (v.X < 0 ? v.X + 180 : v.X - 180, v.Y < 0 ? -180 - v.Y : 180 - v.Y, v.Z < 0 ? v.Z + 180 : v.Z - 180);

        private static double Sum((double X, double Y, double Z) v) => Math.Abs(v.X) + Math.Abs(v.Y) + Math.Abs(v.Z);

        private static double Distance((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
            Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z);

        // Whole turns only.
        private static (double X, double Y, double Z) Closest((double X, double Y, double Z) v, (double X, double Y, double Z) previous) =>
            (Unwrap(v.X, previous.X), Unwrap(v.Y, previous.Y), Unwrap(v.Z, previous.Z));

        private static double Unwrap(double angle, double previous) => angle + 360.0 * Math.Round((previous - angle) / 360.0);
    }
}
