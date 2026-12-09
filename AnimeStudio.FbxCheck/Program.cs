using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio;
using AnimeStudio.App;

namespace AnimeStudio.FbxCheck
{
    // Usage: AnimeStudio.FbxCheck <bundle folder> <GameObject name> <output folder> [--game SR] [--version 3] [--ascii] [--scale 1] [--clips a.anim,b.anim] [--writer sdk|managed] [--set Name=Value]
    // Like "Export selected objects" (not merged) in the GUI, for every GameObject of that name that has meshes.
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "eulertest")
            {
                NativeProbing.Install();
                EulerTest.Run();
                return 0;
            }

            if (args.Length == 3 && args[0] == "roundtrip")
            {
                var (records, version) = FbxBinaryReader.Read(args[1]);
                using var stream = File.Create(args[2]);
                AnimeStudio.FbxExport.FbxBinaryWriter.Write(stream, records, version);
                return 0;
            }

            var positional = args.Where(a => !a.StartsWith("--")).ToList();
            if (positional.Count < 3 && positional.FirstOrDefault() != "fuzz")
            {
                Console.Error.WriteLine("usage: AnimeStudio.FbxCheck <bundle folder> <GameObject name> <output folder> [--game SR] [--version 3] [--ascii] [--scale 1] [--clips a.anim,b.anim]");
                return 2;
            }
            string Option(string name, string fallback)
            {
                var i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
            }

            NativeProbing.Install();
            Logger.Default = new ConsoleLogger();

            if (args[0] is "fuzz" or "batch" && args.Contains("--ascii"))
            {
                Console.Error.WriteLine("only binary files can be compared, remove --ascii");
                return 2;
            }

            if (args[0] == "fuzz")
                return Batch.RunFuzz(args[1], ReadConfig(), int.Parse(Option("--count", "200")), int.Parse(Option("--seed", "0")), args.Contains("--keep"), !args.Contains("--set") && !args.Contains("--version"));

            var game = GameManager.GetGame(Option("--game", "SR"));
            if (game == null)
            {
                Console.Error.WriteLine($"Unknown game, expected one of: {string.Join(", ", GameManager.Games)}");
                return 2;
            }

            if (positional[0] == "batch")
                return RunBatch();

            var assetsManager = new AssetsManager { Game = game, Silent = true };
            var context = new StudioContext(assetsManager) { Game = game };
            var files = Directory.GetFiles(positional[0], "*.*", SearchOption.TopDirectoryOnly).OrderBy(x => x).ToArray();
            assetsManager.LoadFiles(files);

            var name = positional[1];
            var matches = assetsManager.assetsFileList
                .SelectMany(f => f.EnumerateObjects(ClassIDType.GameObject))
                .OfType<GameObject>()
                .Where(g => g.m_Name == name)
                .ToList();
            Console.WriteLine($"{matches.Count} GameObject(s) named {name}");

            var config = ReadConfig();
            var exporter = new AssetExporter(context, config);

            AnimationClip[] clips = null;
            var clipFiles = Option("--clips", null);
            if (clipFiles != null)
            {
                clips = clipFiles.Split(',').Select(YamlClip.Load).ToArray();
                foreach (var clip in clips)
                {
                    Console.WriteLine($"clip {clip.m_Name}: {clip.m_RotationCurves.Count} rotation, {clip.m_PositionCurves.Count} position, {clip.m_ScaleCurves.Count} scale curves at {clip.m_SampleRate} fps");
                }
            }

            var output = positional[2];
            for (var i = 0; i < matches.Count; i++)
            {
                var go = matches[i];
                var father = go.m_Transform?.m_Father.TryGet(out var parent) == true ? parent.m_GameObject.TryGet(out var pgo) ? pgo.m_Name : "?" : "(root)";
                var dir = Path.Combine(output, $"{i}_{father}") + Path.DirectorySeparatorChar;
                var convert = clips == null
                    ? new ModelConverter(go, config.CreateModelOptions(game, config.ExportMaterials))
                    : new ModelConverter(go, config.CreateModelOptions(game, config.ExportMaterials), clips);
                var exported = convert.MeshList.Count > 0;
                if (exported)
                {
                    Directory.CreateDirectory(dir);
                    var path = dir + AssetExporter.FixFileName(go.m_Name) + ".fbx";
                    if (Option("--matrixtest", null) is { } sdkFile)
                {
                    MatrixTest.Run(convert, sdkFile);
                    continue;
                }
                if (Option("--writer", "sdk") == "managed")
                    {
                        var o = config.CreateFbxOptions();
                        AnimeStudio.FbxExport.FbxExporter.Export(path, convert, new AnimeStudio.FbxExport.FbxExportOptions
                        {
                            EulerFilter = o.eulerFilter,
                            FilterPrecision = o.filterPrecision,
                            ExportAllNodes = o.exportAllNodes,
                            ExportSkins = o.exportSkins,
                            ExportAnimations = o.exportAnimations,
                            ExportBlendShape = o.exportBlendShape,
                            CastToBone = o.castToBone,
                            BoneSize = o.boneSize,
                            ScaleFactor = o.scaleFactor,
                            FbxVersion = o.fbxVersion,
                            FbxFormat = o.fbxFormat,
                        });
                    }
                    else
                    {
                        ModelExporter.ExportFbx(path, convert, config.CreateFbxOptions() with { legacyExporter = true });
                    }
                }
                Console.WriteLine($"[{i}] parent={father} exported={exported} -> {dir}");
            }
            return 0;

            int RunBatch() => Batch.Run(positional[1], positional[2], game, ReadConfig(), int.Parse(Option("--limit", "-1")), int.Parse(Option("--clips", "0")),
                args.Contains("--materials"), args.Contains("--keep"), Option("--name", null));

            ExportConfig ReadConfig()
            {
                var config = new ExportConfig
                {
                    Uvs = new Dictionary<string, (bool, int)>
                    {
                        ["UV0"] = (true, 0), ["UV1"] = (true, 1), ["UV2"] = (false, 0), ["UV3"] = (false, 0),
                        ["UV4"] = (false, 0), ["UV5"] = (false, 0), ["UV6"] = (false, 0), ["UV7"] = (false, 0),
                    },
                    FbxVersion = int.Parse(Option("--version", "3")),
                    FbxFormat = args.Contains("--ascii") ? 1 : 0,
                    ScaleFactor = decimal.Parse(Option("--scale", "1"), System.Globalization.CultureInfo.InvariantCulture),
                };
                // any other ExportConfig property, like --set CastToBone=true
                for (var a = 0; a + 1 < args.Length; a++)
                {
                    if (args[a] != "--set")
                        continue;
                    var (key, raw) = (args[a + 1].Split('=')[0], args[a + 1].Split('=')[1]);
                    var property = typeof(ExportConfig).GetProperty(key) ?? throw new ArgumentException($"no ExportConfig.{key}");
                    property.SetValue(config, Convert.ChangeType(raw, property.PropertyType, System.Globalization.CultureInfo.InvariantCulture));
                }
                return config;
            }
        }
    }
}
