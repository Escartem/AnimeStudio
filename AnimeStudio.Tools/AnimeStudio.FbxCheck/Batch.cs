using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AnimeStudio.App;
using AnimeStudio.FbxExport;

namespace AnimeStudio.FbxCheck
{
    // batch <file or folder> <output folder> --game X [--limit n] [--clips n] [--materials] [--keep] [--name x] + the options of the single export.
    // Every root object and every animator with meshes, written by the SDK and by the managed writer, compared record by record.
    public static class Batch
    {
        private sealed class Difference
        {
            public int Count;
            public string Example;
        }

        public static int Run(string input, string output, Game game, ExportConfig config, int limit, int maxClips, bool materials, bool keep, string onlyName)
        {
            var assetsManager = new AssetsManager { Game = game, Silent = true, ResolveDependencies = true };
            var context = new StudioContext(assetsManager) { Game = game };
            if (Directory.Exists(input))
                assetsManager.LoadFolder(input);
            else
                assetsManager.LoadFiles(input);

            var models = new List<(string Name, Func<IImported> Convert)>();
            var clips = maxClips > 0 ? assetsManager.assetsFileList.SelectMany(x => x.EnumerateObjects(ClassIDType.AnimationClip)).OfType<AnimationClip>().ToList() : null;
            foreach (var file in assetsManager.assetsFileList)
            {
                foreach (var go in file.EnumerateObjects(ClassIDType.GameObject).OfType<GameObject>())
                {
                    var isRoot = go.m_Transform != null && !go.m_Transform.m_Father.TryGet(out _);
                    if (!isRoot && go.m_Animator == null || onlyName != null && go.m_Name != onlyName)
                        continue;
                    models.Add(($"{file.fileName}#{go.m_PathID} {go.m_Name}", () =>
                    {
                        var options = config.CreateModelOptions(game, materials);
                        return go.m_Animator == null || maxClips == 0 ? new ModelConverter(go, options)
                            : new ModelConverter(go.m_Animator, options, ClipsFor(go, clips, maxClips));
                    }));
                }
            }

            return CompareAll(models, output, config, limit, keep);
        }

        // fuzz <output folder> [--count n] [--seed n] + the options of the single export, in every version and with every flag when none is set.
        public static int RunFuzz(string output, ExportConfig config, int count, int seed, bool keep, bool randomOptions)
        {
            var models = Enumerable.Range(seed, count).Select(i => ($"seed {i}", new Func<IImported>(() => new Fuzz(i)))).ToList();
            var failed = 0;
            var uvs = config.Uvs;
            foreach (var group in models.GroupBy(x => randomOptions ? int.Parse(x.Item1[5..]) % 8 : 0))
            {
                if (randomOptions)
                {
                    config = new ExportConfig
                    {
                        Uvs = uvs,
                        FbxVersion = 2 + group.Key % 4, // the SDK drops the shape animations before 7.2
                        CastToBone = group.Key is 2 or 5,
                        ExportAllNodes = group.Key is not (3 or 5),
                        EulerFilter = group.Key != 4,
                        ExportSkins = group.Key != 6,
                        ScaleFactor = group.Key == 7 ? 100 : 1,
                    };
                    Console.Write($"version {config.FbxVersion}, castToBone {config.CastToBone}, allNodes {config.ExportAllNodes}, eulerFilter {config.EulerFilter}, skins {config.ExportSkins}, scale {config.ScaleFactor}: ");
                }
                failed |= CompareAll(group.ToList(), randomOptions ? Path.Combine(output, $"options {group.Key}") : output, config, -1, keep);
            }
            return failed;
        }

        private static int CompareAll(List<(string Name, Func<IImported> Convert)> models, string output, ExportConfig config, int limit, bool keep)
        {
            var differences = new Dictionary<string, Difference>();
            int same = 0, close = 0, different = 0, empty = 0, failed = 0, total = 0;
            var times = new Stopwatch[] { new(), new() };
            foreach (var (name, convert) in models)
            {
                if (total == limit)
                    break;
                IImported model;
                try
                {
                    model = convert();
                }
                catch (Exception e)
                {
                    Add(differences, $"convert: {e.GetType().Name} {e.StackTrace?.Split('\n')[0].Trim()}", name);
                    failed++;
                    continue;
                }
                if (model.MeshList.Count == 0)
                {
                    empty++;
                    continue;
                }
                var folder = Path.Combine(output, total.ToString("0000"));
                var paths = new[] { Path.Combine(folder, "sdk", "model.fbx"), Path.Combine(folder, "managed", "model.fbx") };
                var errors = new string[2];
                for (var i = 0; i < 2; i++)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(paths[i]));
                    times[i].Start();
                    try
                    {
                        ModelExporter.ExportFbx(paths[i], model, config.CreateFbxOptions() with { legacyExporter = i == 0 });
                    }
                    catch (Exception e)
                    {
                        errors[i] = $"{e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n')[0].Trim()}";
                    }
                    times[i].Stop();
                }
                total++;
                if (errors[0] != null || errors[1] != null)
                {
                    failed++;
                    Add(differences, $"export: sdk [{errors[0]}] managed [{errors[1]}]", name);
                }
                else if (config.FbxFormat == 0)
                {
                    var before = differences.Values.Sum(x => x.Count);
                    var rigid = IsRigid(model);
                    var exact = Compare(paths[0], paths[1], (where, sdk, managed) => { if (rigid || !where.Contains("Matrix") && !where.Contains("/Transform")) Add(differences, where, $"{name}: sdk {sdk}, managed {managed}"); });
                    if (differences.Values.Sum(x => x.Count) != before)
                        different++;
                    else if (exact)
                        same++;
                    else
                        close++;
                }
                if (!keep)
                {
                    try
                    {
                        Directory.Delete(folder, true);
                    }
                    catch (IOException)
                    {
                        // the SDK keeps the file open after an error
                    }
                }
                else
                    File.WriteAllText(Path.Combine(folder, "name.txt"), name);
            }

            Console.WriteLine($"{total} models: {same} same, {close} same with rounding, {different} different, {failed} failed ({empty} without meshes), sdk {times[0].ElapsedMilliseconds} ms, managed {times[1].ElapsedMilliseconds} ms");
            foreach (var (where, d) in differences.OrderByDescending(x => x.Value.Count).Take(40))
                Console.WriteLine($"  {d.Count,6} {where}\n         {d.Example}");
            return different + failed == 0 ? 0 : 1;
        }

        private static AnimationClip[] ClipsFor(GameObject go, List<AnimationClip> clips, int max)
        {
            var own = new List<AnimationClip>();
            if (go.m_Animator.m_Controller.TryGet(out var controller))
            {
                if (controller is AnimatorOverrideController over)
                    over.m_Controller.TryGet(out controller);
                if (controller is AnimatorController animator)
                    own.AddRange(animator.m_AnimationClips.Select(x => x.TryGet(out var clip) ? clip : null).Where(x => x != null));
            }
            return own.Concat(clips).Distinct().Take(max).ToArray();
        }

        private static void Add(Dictionary<string, Difference> differences, string where, string example)
        {
            if (!differences.TryGetValue(where, out var difference))
                differences[where] = difference = new Difference { Example = example.Length > 300 ? example[..300] : example };
            difference.Count++;
        }

        private static bool IsRigid(IImported model)
        {
            var frames = new Stack<ImportedFrame>(new[] { model.RootFrame });
            while (frames.TryPop(out var frame))
            {
                var s = frame.LocalScale;
                if (Math.Abs(s.X - s.Y) > 1e-5 * Math.Abs(s.X) || Math.Abs(s.X - s.Z) > 1e-5 * Math.Abs(s.X) || s.X == 0)
                    return false;
                for (var i = 0; i < frame.Count; i++)
                    frames.Push(frame[i]);
            }
            return true;
        }

        // what the managed writer does better on purpose
        private static void DropKnown(List<FbxRecord> sdk, List<FbxRecord> managed)
        {
            if (sdk.Find(x => x.Name == "Connections").Children.Exists(x => x.Values[1] is not long))
                return;
            var (a, b) = (sdk.Find(x => x.Name == "Objects").Children, managed.Find(x => x.Name == "Objects").Children);
            // hidden skeletons have a bind pose
            if (b.Exists(x => x.Name == "Pose" && (string)x.Values[2] == "BindPose"))
            {
                a.RemoveAll(x => x.Name == "Pose");
                b.RemoveAll(x => x.Name == "Pose");
            }
            // rest poses come from the skeleton instead of the mesh
            foreach (var cluster in a.Concat(b).Where(x => x.Name == "Deformer"))
                cluster.Children.RemoveAll(x => x.Name is "TransformLink" or "TransformAssociateModel");
            // matrices are multiplied like in Unity
            foreach (var model in b.Where(x => x.Name == "Model"))
                model.Children.Find(x => x.Name == "Properties70")?.Children.RemoveAll(x => (string)x.Values[0] == "InheritType");
            foreach (var mesh in a.Where(x => x.Name == "Geometry"))
            {
                // with a second UV layer the SDK file has empty copies of the other elements in each layer
                if (mesh.Children.Count(x => x.Name == "Layer") > 1)
                {
                    foreach (var children in new[] { mesh.Children, b[a.IndexOf(mesh)].Children })
                    {
                        var elements = children.Where(x => x.Name.StartsWith("LayerElement") && x.Name != "LayerElementMaterial" && x.Children.Exists(y => y.Values[0] is Array)).OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
                        children.RemoveAll(x => x.Name.StartsWith("Layer"));
                        children.AddRange(elements);
                        for (var i = 0; i < elements.Count; i++)
                        {
                            elements[i].Values[0] = i;
                            elements[i].Children.RemoveAll(x => x.Name == "MappingInformationType");
                        }
                    }
                }
            }
            // the same material or texture is connected once, polygons use its first slot
            var links = sdk.Find(x => x.Name == "Connections").Children;
            var slots = new Dictionary<long, List<long>>();
            var seen = new HashSet<string>();
            var materials = a.Where(x => x.Name == "Material").Select(x => (long)x.Values[0]).ToHashSet();
            var geometry = a.Where(x => x.Name == "Geometry").ToDictionary(x => (long)x.Values[0]);
            links.RemoveAll(x =>
            {
                if (materials.Contains((long)x.Values[1]))
                {
                    if (!slots.TryGetValue((long)x.Values[2], out var list))
                        slots[(long)x.Values[2]] = list = new List<long>();
                    list.Add((long)x.Values[1]);
                }
                return !seen.Add(string.Join("|", x.Values));
            });
            foreach (var link in links)
            {
                if (!geometry.TryGetValue((long)link.Values[1], out var mesh) || !slots.TryGetValue((long)link.Values[2], out var list))
                    continue;
                var first = list.Distinct().ToList();
                if (mesh.Children.Find(x => x.Name == "LayerElementMaterial")?.Children.Find(x => x.Name == "Materials")?.Values[0] is int[] indices)
                    for (var i = 0; i < indices.Length; i++)
                        indices[i] = indices[i] < list.Count ? first.IndexOf(list[indices[i]]) : indices[i];
            }
            // it goes through the last key of the curves in an odd way
            foreach (var take in sdk.Concat(managed).Where(x => x.Name == "Takes").SelectMany(x => x.Children))
                take.Children.RemoveAll(x => x.Name is "LocalTime" or "ReferenceTime");
            // with Y at 90 degrees several X and Z are the same rotation, the Euler filter goes on from there
            foreach (var (x, y) in RotationCurves(sdk, a).Zip(RotationCurves(managed, b)))
            {
                var locked = false;
                for (var i = 0; i < x[0].Length && x.Zip(y).All(c => c.First.Length == x[0].Length && c.Second.Length == x[0].Length); i++)
                {
                    var (p, q) = (FbxMath.EulerToQuaternion(new Vector3(x[0][i], x[1][i], x[2][i])), FbxMath.EulerToQuaternion(new Vector3(y[0][i], y[1][i], y[2][i])));
                    locked |= Math.Abs(Math.Abs(x[1][i]) - 90) < 1e-3;
                    if (locked && Math.Abs(p.X * q.X + p.Y * q.Y + p.Z * q.Z + p.W * q.W) > 1 - 1e-6)
                        for (var c = 0; c < 3; c++)
                            y[c][i] = x[c][i];
                }
            }
            foreach (var (x, y) in a.Zip(b).SelectMany(p => p.First.Name != "Geometry" ? Array.Empty<(FbxRecord, FbxRecord)>()
                : (string)p.First.Values[2] == "Shape" ? new[] { p } : p.First.Children.Where(c => c.Name == "Shape").Zip(p.Second.Children.Where(c => c.Name == "Shape")).ToArray()))
            {
                T Get<T>(FbxRecord r, string name) where T : class => r.Children.Find(c => c.Name == name)?.Values[0] as T;
                var (indexes, vertices, normals) = (Get<int[]>(y, "Indexes"), Get<double[]>(y, "Vertices"), Get<double[]>(y, "Normals"));
                var kept = Get<int[]>(x, "Indexes").ToHashSet();
                if (kept.Count == 1 && kept.Contains(0) && Get<double[]>(x, "Vertices").All(v => v == 0) && Get<double[]>(x, "Normals")?.Any(v => v != 0) != true && indexes.Length > 0 && vertices.All(v => Math.Abs(v) < 1e-6))
                    (indexes, vertices, normals) = (new int[1], new double[3], normals != null ? new double[3] : null);
                var keep = Enumerable.Range(0, indexes.Length).Where(i => kept.Contains(indexes[i]) || vertices.AsSpan(i * 3, 3).ToArray().Any(v => Math.Abs(v) >= 1e-6)).ToArray();
                y.Children.Find(c => c.Name == "Indexes").Values[0] = keep.Select(i => indexes[i]).ToArray();
                y.Children.Find(c => c.Name == "Vertices").Values[0] = keep.SelectMany(i => vertices.AsSpan(i * 3, 3).ToArray()).ToArray();
                if (normals != null)
                    y.Children.Find(c => c.Name == "Normals").Values[0] = keep.SelectMany(i => normals.AsSpan(i * 3, 3).ToArray()).ToArray();
            }
        }

        private static List<float[][]> RotationCurves(List<FbxRecord> file, List<FbxRecord> objects)
        {
            var curves = objects.Where(x => x.Name == "AnimationCurve").ToDictionary(x => (long)x.Values[0], x => x.Children.Find(c => c.Name == "KeyValueFloat").Values[0] as float[]);
            var links = file.Find(x => x.Name == "Connections").Children.Where(x => curves.ContainsKey((long)x.Values[1])).ToLookup(x => (long)x.Values[2], x => curves[(long)x.Values[1]]);
            return objects.Where(x => x.Name == "AnimationCurveNode" && x.Values[1].ToString().Split('\0')[0] == "R").Select(x => links[(long)x.Values[0]].ToArray()).Where(x => x.Length == 3).ToList();
        }

        private static bool Compare(string sdkPath, string managedPath, Action<string, string, string> report)
        {
            var a = FbxBinaryReader.Read(sdkPath).Records;
            var b = FbxBinaryReader.Read(managedPath).Records;
            DropKnown(a, b);
            var exact = true;
            CompareList("", a, b, IdsOf(a), IdsOf(b), report, ref exact);
            return exact;
        }

        private static Dictionary<long, string> IdsOf(List<FbxRecord> records)
        {
            var ids = new Dictionary<long, string> { [0] = "root" };
            foreach (var record in records.Where(x => x.Name == "Objects").SelectMany(x => x.Children))
            {
                if (record.Values.Count > 1 && record.Values[0] is long id)
                    ids[id] = $"#{ids.Count} {record.Name} {record.Values[1].ToString().Split('\0')[0]}";
            }
            return ids;
        }

        private static readonly HashSet<string> skipped = new() { "FBXHeaderExtension", "FileId", "CreationTime", "Creator", "DocumentInfo" };

        private static void CompareList(string path, List<FbxRecord> a, List<FbxRecord> b, Dictionary<long, string> idsA, Dictionary<long, string> idsB, Action<string, string, string> report, ref bool exact)
        {
            if (a.Count != b.Count)
            {
                var namesA = a.GroupBy(x => x.Name).ToDictionary(x => x.Key, x => x.Count());
                var namesB = b.GroupBy(x => x.Name).ToDictionary(x => x.Key, x => x.Count());
                foreach (var name in namesA.Keys.Union(namesB.Keys))
                {
                    if (namesA.GetValueOrDefault(name) != namesB.GetValueOrDefault(name))
                        report($"{path}/{name} count", namesA.GetValueOrDefault(name).ToString(), namesB.GetValueOrDefault(name).ToString());
                }
                return;
            }
            for (var i = 0; i < a.Count; i++)
            {
                var (x, y) = (a[i], b[i]);
                if (x.Name != y.Name)
                {
                    report($"{path} order", x.Name, y.Name);
                    return;
                }
                if (skipped.Contains(x.Name))
                    continue;
                var where = $"{path}/{x.Name}" + (x.Name is "P" or "Property" && x.Values.Count > 0 ? $"[{x.Values[0]}]" : "");
                if (x.Values.Count != y.Values.Count)
                    report($"{where} values", x.Values.Count.ToString(), y.Values.Count.ToString());
                else
                    for (var v = 0; v < x.Values.Count; v++)
                        CompareValue(where, Expand(a, x, v), Expand(b, y, v), idsA, idsB, report, ref exact);
                CompareList(where, x.Children, y.Children, idsA, idsB, report, ref exact);
            }
        }

        private static object Expand(List<FbxRecord> siblings, FbxRecord record, int v)
        {
            if (!record.Name.StartsWith("KeyAttr") || siblings.Find(x => x.Name == "KeyAttrRefCount")?.Values[0] is not int[] counts || record.Values[v] is not Array values || counts.Length == 0)
                return record.Values[v];
            if (record.Name == "KeyAttrRefCount")
                return new[] { counts.Sum() };
            var size = values.Length / counts.Length;
            var expanded = new List<object>();
            for (var i = 0; i < counts.Length; i++)
                for (var n = 0; n < counts[i]; n++)
                    for (var j = 0; j < size; j++)
                        expanded.Add(values.GetValue(i * size + j));
            var result = Array.CreateInstance(values.GetType().GetElementType(), expanded.Count);
            for (var i = 0; i < expanded.Count; i++)
                result.SetValue(expanded[i], i);
            return result;
        }

        private static void CompareValue(string where, object a, object b, Dictionary<long, string> idsA, Dictionary<long, string> idsB, Action<string, string, string> report, ref bool exact)
        {
            if (a.GetType() != b.GetType())
            {
                report($"{where} type", $"{a.GetType().Name} {a}", $"{b.GetType().Name} {b}");
                return;
            }
            switch (a)
            {
                case long when where == "/Documents/Document":
                    break;
                // the SDK keeps the longest take so far, ours are the first and last keys
                case long when where is "/Takes/Take/LocalTime" or "/Takes/Take/ReferenceTime" && (long)a > (long)b:
                    break;
                case long id when where is not ("/Takes/Take/LocalTime" or "/Takes/Take/ReferenceTime") && idsA.TryGetValue(id, out var nameA):
                    var nameB = idsB.GetValueOrDefault((long)b, "?");
                    if (nameA != nameB)
                        report($"{where} object", nameA, nameB);
                    break;
                case long when where == "/Connections/C" && !idsB.ContainsKey((long)b):
                    break;
                case Array first:
                    var second = (Array)b;
                    if (first.Length != second.Length)
                    {
                        report($"{where} length", first.Length.ToString(), second.Length.ToString());
                        break;
                    }
                    // indices and flags have to be the same, times can be one tick away
                    var whole = first is not (float[] or double[]) && !where.EndsWith("/KeyTime");
                    for (var i = 0; i < first.Length; i++)
                    {
                        if (whole)
                        {
                            if (first.GetValue(i).Equals(second.GetValue(i)))
                                continue;
                            exact = false;
                            report(where, $"[{i} of {first.Length}] {first.GetValue(i)}", second.GetValue(i).ToString());
                            break;
                        }
                        var (p, q) = (Convert.ToDouble(first.GetValue(i)), Convert.ToDouble(second.GetValue(i)));
                        if (p.Equals(q))
                            continue;
                        exact = false;
                        if (Math.Abs(p - q) > 1e-4 * Math.Max(1, Math.Abs(p)) || double.IsNaN(p) != double.IsNaN(q))
                        {
                            report(where, $"[{i} of {first.Length}] {p:R}", $"{q:R}");
                            break;
                        }
                    }
                    break;
                case float or double:
                    var (c, d) = (Convert.ToDouble(a), Convert.ToDouble(b));
                    if (!c.Equals(d))
                    {
                        exact = false;
                        if (Math.Abs(c - d) > 1e-4 * Math.Max(1, Math.Abs(c)) || double.IsNaN(c) != double.IsNaN(d))
                            report(where, c.ToString("R"), d.ToString("R"));
                    }
                    break;
                default:
                    if (!a.Equals(b) && !(a is string s && s.Contains("sdk") && ((string)b).Contains("managed")))
                        report(where, a.ToString(), b.ToString());
                    break;
            }
        }
    }
}
