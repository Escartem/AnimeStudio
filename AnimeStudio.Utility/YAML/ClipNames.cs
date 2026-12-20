using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using SevenZip;

namespace AnimeStudio
{
    // Clips only have the hashes of the bones and properties they animate, the names come from the other loaded objects.
    internal sealed class ClipNames
    {
        // meshes and materials of models that don't use the clip
        private const int MaxOthers = 200;
        private const int MaxDepth = 64;

        private static readonly ConditionalWeakTable<SerializedFile, ClipNames> loaded = new();

        private readonly SerializedFile[] files;
        private readonly Dictionary<uint, (uint Parent, string Name)> paths = new();
        // hashes that aren't the CRC of the path
        private readonly Dictionary<uint, string> otherPaths = new();
        private readonly Dictionary<string, string> parts = new();
        private Dictionary<uint, (Transform Last, int Length)> anyPaths;
        private readonly Dictionary<uint, string> shapes = new();
        private readonly Dictionary<uint, string> materialProperties = new();
        private readonly Dictionary<uint, string> parameters = new();
        private readonly HashSet<(SerializedFile, long)> seen = new();
        private Dictionary<(SerializedFile, long), List<PPtr<GameObject>>> clipRoots;
        private List<PPtr<GameObject>> roots;
        private Dictionary<uint, string> scriptFields;
        private bool hasAvatars;
        private bool hasHierarchies;
        private int others;

        private ClipNames(SerializedFile[] files) => this.files = files;

        public static ClipNames For(AnimationClip clip)
        {
            var list = clip.assetsFile.assetsManager?.assetsFileList;
            var files = list == null || list.Count == 0 ? new[] { clip.assetsFile } : list.ToArray();
            lock (loaded)
            {
                if (!loaded.TryGetValue(files[0], out var names) || names.files.Length != files.Length || names.files[^1] != files[^1])
                    loaded.AddOrUpdate(files[0], names = new ClipNames(files));
                return names;
            }
        }

        private IEnumerable<T> All<T>(ClassIDType type) where T : Object => files.SelectMany(x => x.EnumerateObjects(type)).OfType<T>();

        public string PathOf(uint hash)
        {
            if (hash == 0)
                return string.Empty;
            lock (this)
            {
                if (!hasAvatars)
                {
                    hasAvatars = true;
                    foreach (var avatar in All<Avatar>(ClassIDType.Avatar))
                        AddPaths(avatar.m_TOS);
                }
                if (FindPath(hash) is { } path)
                    return path;
                if (!hasHierarchies)
                {
                    hasHierarchies = true;
                    foreach (var root in Roots)
                    {
                        if (root.TryGet(out var gameObject) && gameObject.m_Animator?.m_HasTransformHierarchy != false)
                            AddChildren(gameObject.m_Transform, 0, uint.MaxValue, new());
                    }
                }
                return FindPath(hash) ?? FindAnyPath(hash);
            }
        }

        // the game can also add the animator later
        private string FindAnyPath(uint hash)
        {
            anyPaths ??= AnyPaths();
            if (!anyPaths.TryGetValue(hash, out var found))
                return null;
            var names = new string[found.Length];
            var transform = found.Last;
            for (var i = names.Length - 1; i >= 0; i--)
            {
                names[i] = transform.m_GameObject.TryGet(out var gameObject) ? gameObject.m_Name : string.Empty;
                transform.m_Father.TryGet(out transform);
            }
            return string.Join('/', names);
        }

        private Dictionary<uint, (Transform, int)> AnyPaths()
        {
            var result = new Dictionary<uint, (Transform, int)>();
            var names = new List<string>();
            foreach (var last in All<Transform>(ClassIDType.Transform).Concat(All<Transform>(ClassIDType.RectTransform)))
            {
                names.Clear();
                for (var transform = last; names.Count < MaxDepth && transform.m_Father.TryGet(out var father) && transform.m_GameObject.TryGet(out var gameObject); transform = father)
                {
                    names.Add(gameObject.m_Name);
                    var state = uint.MaxValue;
                    for (var i = names.Count - 1; i >= 0; i--)
                    {
                        state = Update(state, names[i]);
                        if (i > 0)
                            state = Update(state, "/");
                    }
                    result.TryAdd(~state, (last, names.Count));
                }
            }
            return result;
        }

        private string FindPath(uint hash)
        {
            if (otherPaths.TryGetValue(hash, out var path))
                return path;
            if (!paths.TryGetValue(hash, out var part))
                return null;
            var names = new Stack<string>();
            names.Push(part.Name);
            while (part.Parent != 0 && names.Count < 1000 && paths.TryGetValue(part.Parent, out part))
                names.Push(part.Name);
            return string.Join('/', names);
        }

        private void AddPaths(Dictionary<uint, string> tos)
        {
            foreach (var (hash, path) in tos)
            {
                if (path.Length == 0 || paths.ContainsKey(hash))
                    continue;
                uint parent = 0, state = uint.MaxValue;
                var start = 0;
                for (var end = path.IndexOf('/'); end >= 0; end = path.IndexOf('/', end + 1))
                {
                    state = Update(state, path.AsSpan(start, end - start));
                    Add(~state, parent, path.Substring(start, end - start));
                    parent = ~state;
                    state = Update(state, "/");
                    start = end + 1;
                }
                state = Update(state, path.AsSpan(start));
                if (~state == hash)
                    Add(hash, parent, path.Substring(start));
                else
                    otherPaths.TryAdd(hash, path);
            }
        }

        private void AddChildren(Transform transform, uint parent, uint state, HashSet<Transform> added)
        {
            if (transform == null || !added.Add(transform))
                return;
            foreach (var child in transform.m_Children)
            {
                if (!child.TryGet(out var childTransform) || !childTransform.m_GameObject.TryGet(out var gameObject))
                    continue;
                var own = Update(state, gameObject.m_Name);
                Add(~own, parent, gameObject.m_Name);
                AddChildren(childTransform, ~own, Update(own, "/"), added);
            }
        }

        private void Add(uint hash, uint parent, string name)
        {
            if (paths.ContainsKey(hash))
                return;
            if (!parts.TryGetValue(name, out var shared))
                parts.Add(name, shared = name);
            paths.Add(hash, (parent, shared));
        }

        private static uint Update(uint state, ReadOnlySpan<char> text)
        {
            Span<byte> buffer = stackalloc byte[256];
            var bytes = text.Length <= buffer.Length / 3 ? buffer : new byte[text.Length * 3];
            foreach (var value in bytes[..Encoding.UTF8.GetBytes(text, bytes)])
                state = CRC.Table[(byte)state ^ value] ^ (state >> 8);
            return state;
        }

        private List<PPtr<GameObject>> Roots
        {
            get
            {
                FindRoots();
                return roots;
            }
        }

        private void FindRoots()
        {
            if (roots != null)
                return;
            roots = new();
            clipRoots = new();
            var controllers = new Dictionary<(SerializedFile, long), List<PPtr<AnimationClip>>>();
            foreach (var animator in All<Animator>(ClassIDType.Animator))
                AddRoot(animator.m_GameObject, ClipsOf(animator.m_Controller, controllers, 0));
            foreach (var animation in All<Animation>(ClassIDType.Animation))
                AddRoot(animation.m_GameObject, animation.m_Animations);
        }

        private void AddRoot(PPtr<GameObject> root, List<PPtr<AnimationClip>> clips)
        {
            roots.Add(root);
            foreach (var clip in clips)
            {
                if (!clip.TryGetInfo(out var file, out var info))
                    continue;
                if (!clipRoots.TryGetValue((file, info.m_PathID), out var list))
                    clipRoots.Add((file, info.m_PathID), list = new());
                list.Add(root);
            }
        }

        private static List<PPtr<AnimationClip>> ClipsOf(PPtr<RuntimeAnimatorController> pointer, Dictionary<(SerializedFile, long), List<PPtr<AnimationClip>>> controllers, int depth)
        {
            if (depth > 10 || !pointer.TryGetInfo(out var file, out var info))
                return new();
            if (controllers.TryGetValue((file, info.m_PathID), out var clips))
                return clips;
            clips = new();
            if (pointer.TryGet(out var controller))
            {
                if (controller is AnimatorController { m_AnimationClips: { } own })
                    clips = own;
                else if (controller is AnimatorOverrideController changed)
                    clips = changed.m_Clips.Select(x => x.m_OverrideClip).Concat(ClipsOf(changed.m_Controller, controllers, depth + 1)).ToList();
            }
            controllers[(file, info.m_PathID)] = clips;
            return clips;
        }

        public string ShapeOf(AnimationClip clip, string path, uint hash)
        {
            lock (this)
                return Find(shapes, hash, clip, path, AddShapes);
        }

        // null when no loaded material has it, only the low 28 bits are the hash
        public string MaterialPropertyOf(AnimationClip clip, string path, uint hash)
        {
            lock (this)
                return Find(materialProperties, hash & 0xFFFFFFF, clip, path, AddMaterials);
        }

        private string Find(Dictionary<uint, string> names, uint hash, AnimationClip clip, string path, Action<Renderer> add)
        {
            if (names.TryGetValue(hash, out var name) || path == null)
                return name;
            FindRoots();
            if (clipRoots.TryGetValue((clip.assetsFile, clip.m_PathID), out var own))
            {
                foreach (var root in own)
                {
                    if (RendererAt(root, path) is { } renderer)
                        add(renderer);
                    if (names.TryGetValue(hash, out name))
                        return name;
                }
            }
            foreach (var root in roots)
            {
                if (others >= MaxOthers)
                    break;
                if (RendererAt(root, path) is not { } renderer)
                    continue;
                var before = seen.Count;
                add(renderer);
                others += seen.Count - before;
                if (names.TryGetValue(hash, out name))
                    return name;
            }
            return null;
        }

        private static Renderer RendererAt(PPtr<GameObject> root, string path)
        {
            if (!root.TryGet(out var gameObject) || gameObject.m_Transform == null)
                return null;
            var transform = gameObject.m_Transform;
            foreach (var name in path.Length == 0 ? Array.Empty<string>() : path.Split('/'))
            {
                transform = ChildOf(transform, name);
                if (transform == null)
                    return null;
            }
            return transform.m_GameObject.TryGet(out gameObject) ? (Renderer)gameObject.m_SkinnedMeshRenderer ?? gameObject.m_MeshRenderer : null;
        }

        private static Transform ChildOf(Transform transform, string name)
        {
            foreach (var pointer in transform.m_Children)
            {
                if (pointer.TryGet(out var child) && child.m_GameObject.TryGet(out var gameObject) && gameObject.m_Name == name)
                    return child;
            }
            return null;
        }

        private bool IsNew<T>(PPtr<T> pointer) where T : Object
        {
            return pointer.TryGetInfo(out var file, out var info) && seen.Add((file, info.m_PathID));
        }

        private void AddShapes(Renderer renderer)
        {
            if (renderer is not SkinnedMeshRenderer skin || !IsNew(skin.m_Mesh) || !skin.m_Mesh.TryGet(out var mesh) || mesh.m_Shapes == null)
                return;
            foreach (var channel in mesh.m_Shapes.channels ?? new())
                shapes.TryAdd(channel.nameHash, channel.name);
            // before 4.3
            foreach (var shape in mesh.m_Shapes.shapes ?? new())
            {
                if (shape.name != null)
                    shapes.TryAdd(CRC.CalculateDigestUTF8(shape.name), shape.name);
            }
        }

        private void AddMaterials(Renderer renderer)
        {
            foreach (var pointer in renderer.m_Materials)
            {
                if (!IsNew(pointer) || !pointer.TryGet(out var material))
                    continue;
                var properties = material.m_SavedProperties;
                foreach (var (name, _) in properties.m_TexEnvs)
                {
                    AddMaterialProperty(name + "_ST");
                    AddMaterialProperty(name + "_HDR");
                    AddMaterialProperty(name + "_TexelSize");
                }
                foreach (var name in properties.m_Floats.Select(x => x.Key).Concat(properties.m_Colors.Select(x => x.Key)).Concat(properties.m_Ints?.Select(x => x.Key) ?? Array.Empty<string>()))
                    AddMaterialProperty(name);
            }
        }

        private void AddMaterialProperty(string name) => materialProperties.TryAdd(CRC.CalculateDigestUTF8(name) & 0xFFFFFFF, name);

        public string ParameterOf(uint hash)
        {
            lock (this)
            {
                if (!parameters.TryGetValue(hash, out var name))
                {
                    name = All<AnimatorController>(ClassIDType.AnimatorController).Select(x => x.m_TOS.GetValueOrDefault(hash)).FirstOrDefault(x => x != null);
                    parameters.Add(hash, name);
                }
                return name;
            }
        }

        public static string PropertyOf(AnimationClip clip, ClassIDType type, uint hash)
        {
            var file = clip.assetsFile;
            return PropertyNames.Find(Layouts.Resolve(file.unityVersion, (int)type, file.m_Types?.Find(x => x.classID == (int)type), file.game, file.gameVersion).Tree, hash);
        }

        public string ScriptFieldOf(GenericBinding binding, uint hash, AssemblyLoader assemblies)
        {
            if (assemblies?.Count > 0 && binding.script.Cast<MonoScript>().TryGet(out var script) && PropertyNames.Find(assemblies.TreeOf(script), hash) is { } name)
                return name;
            lock (this)
            {
                if (scriptFields == null)
                {
                    scriptFields = PropertyNames.OfUnityScripts();
                    foreach (var tree in files.SelectMany(x => x.m_Types ?? new()).Where(x => x.classID == (int)ClassIDType.MonoBehaviour && x.m_Type != null).Select(x => x.m_Type).Distinct())
                    {
                        foreach (var (key, field) in PropertyNames.Of(tree))
                            scriptFields.TryAdd(key, field);
                    }
                }
                return scriptFields.GetValueOrDefault(hash);
            }
        }
    }

    internal static class PropertyNames
    {
        private const int MaxElements = 16;

        private static readonly ConditionalWeakTable<TypeTree, Dictionary<uint, string>> trees = new();

        // fields of Unity's own UI scripts, for games without the DLLs
        private static readonly string[] scriptFields =
        {
            "m_Sprite", "m_FillAmount", "m_Material", "m_Texture", "m_Text", "m_text", "m_fontSize", "m_FontData.m_FontSize", "m_Value", "m_IsOn", "m_Alpha", "m_ShowMaskGraphic",
            "m_Spacing", "m_Padding.m_Left", "m_Padding.m_Right", "m_Padding.m_Top", "m_Padding.m_Bottom", "m_CellSize.x", "m_CellSize.y", "m_Spacing.x", "m_Spacing.y",
            "m_MinWidth", "m_MinHeight", "m_PreferredWidth", "m_PreferredHeight", "m_FlexibleWidth", "m_FlexibleHeight", "m_EffectDistance.x", "m_EffectDistance.y",
            "m_UVRect.x", "m_UVRect.y", "m_UVRect.width", "m_UVRect.height", "m_characterSpacing", "m_lineSpacing", "m_wordSpacing", "m_maxVisibleCharacters",
        };

        private static readonly string[] scriptColors = { "m_Color", "m_EffectColor", "m_fontColor", "m_faceColor", "m_outlineColor" };

        public static string Find(TypeTree tree, uint hash) => tree?.m_Nodes == null ? null : Of(tree).GetValueOrDefault(hash);

        public static Dictionary<uint, string> OfUnityScripts() => scriptFields.Concat(scriptColors.SelectMany(x => "rgba".Select(y => $"{x}.{y}")))
            .ToDictionary(CRC.CalculateDigestUTF8);

        public static Dictionary<uint, string> Of(TypeTree tree) => trees.GetValue(tree, static x =>
        {
            var names = new Dictionary<uint, string>();
            Add(x.m_Nodes, 1, string.Empty, names, false);
            return names;
        });

        private static int Add(List<TypeTreeNode> nodes, int index, string prefix, Dictionary<uint, string> names, bool inArray)
        {
            if (index >= nodes.Count)
                return index;
            var level = nodes[index].m_Level;
            while (index < nodes.Count && nodes[index].m_Level >= level)
            {
                var node = nodes[index];
                var path = prefix + node.m_Name;
                names.TryAdd(CRC.CalculateDigestUTF8(path), path);
                var next = index + 1;
                while (next < nodes.Count && nodes[next].m_Level > node.m_Level)
                    next++;
                if (next > index + 1 && node.m_Type != "string" && !node.m_Type.StartsWith("PPtr<", StringComparison.Ordinal))
                {
                    if (nodes[index + 1].m_Type != "Array")
                        Add(nodes, index + 1, path + ".", names, inArray);
                    else if (!inArray && index + 3 < next)
                        AddElements(nodes, index + 3, path + ".Array.data", names);
                }
                index = next;
            }
            return index;
        }

        private static void AddElements(List<TypeTreeNode> nodes, int data, string path, Dictionary<uint, string> names)
        {
            var hasFields = data + 1 < nodes.Count && nodes[data + 1].m_Level > nodes[data].m_Level && nodes[data].m_Type != "string" && !nodes[data].m_Type.StartsWith("PPtr<", StringComparison.Ordinal);
            for (var i = 0; i < MaxElements; i++)
            {
                var element = $"{path}[{i}]";
                names.TryAdd(CRC.CalculateDigestUTF8(element), element);
                if (hasFields)
                    Add(nodes, data + 1, element + ".", names, true);
            }
        }
    }
}
