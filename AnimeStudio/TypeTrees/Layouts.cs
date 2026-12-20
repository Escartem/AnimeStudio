using System;
using System.Collections.Generic;

namespace AnimeStudio
{
    public enum LayoutSource
    {
        None,
        File,
        GameVerified,
        UnityVerified,
        GameFitted,
        UnityFitted,
        // happens with closed betas, whose layouts are incomplete
        GamePrefix,
        Game,
        Unity,
    }

    public static class Layouts
    {
        private static readonly HashSet<ClassIDType> classes = new()
        {
            ClassIDType.Transform,
            ClassIDType.RectTransform,
            ClassIDType.GameObject,
            ClassIDType.Material,
            ClassIDType.Texture2D,
            ClassIDType.MeshRenderer,
            ClassIDType.SkinnedMeshRenderer,
            ClassIDType.Animator,
            ClassIDType.AssetBundle,
            ClassIDType.AnimatorController,
            ClassIDType.AnimatorOverrideController,
            ClassIDType.Avatar,
            ClassIDType.IndexObject,
            ClassIDType.Shader,
            ClassIDType.ShaderSubProgramCode,
            ClassIDType.Mesh,
            ClassIDType.AnimationClip,
            ClassIDType.Sprite,
            ClassIDType.SpriteAtlas,
            ClassIDType.AudioClip,
            ClassIDType.VideoClip,
            ClassIDType.MovieTexture,
            ClassIDType.Font,
            ClassIDType.TextAsset,
            ClassIDType.MeshFilter,
            ClassIDType.Animation,
            ClassIDType.MonoBehaviour,
            ClassIDType.MonoScript,
            ClassIDType.PlayerSettings,
            ClassIDType.ResourceManager,
        };

        public static bool IsUsedBy(ClassIDType type) => classes.Contains(type);

        // in order: the file's own tree, the one its type hash names, the one of the picked game version, the one that fits
        // the object's bytes
        public static (TypeTree Tree, LayoutSource Source) Resolve(ObjectReader reader)
        {
            // the fields after the name depend on the script
            if (reader.type == ClassIDType.MonoBehaviour && reader.platform != BuildTarget.NoTarget)
                return (UnityTree(reader.assetsFile.unityVersion, reader.info.classID), LayoutSource.Unity);

            var (tree, source) = Resolve(reader.assetsFile.unityVersion, reader.info.classID, reader.serializedType, reader.Game, reader.assetsFile.gameVersion);
            if (source is LayoutSource.File or LayoutSource.GameVerified or LayoutSource.UnityVerified)
                return (tree, source);

            var candidates = GameLayout.CandidatesFor(reader.Game, reader.assetsFile.unityVersion, reader.info.classID);
            if (reader.assetsFile.gameVersion is { } gameVersion && PickedVersion(reader, candidates, gameVersion) is { } picked)
                return picked;
            foreach (var candidate in candidates)
                if (Fits(reader, candidate.Tree) == Fit.Exact)
                    return (candidate.Tree, candidate.Changed ? LayoutSource.GameFitted : LayoutSource.UnityFitted);
            var unityTree = UnityTree(reader.assetsFile.unityVersion, reader.info.classID);
            if (unityTree != null && Fits(reader, unityTree) == Fit.Exact)
                return (unityTree, LayoutSource.UnityFitted);
            foreach (var candidate in candidates)
                if (candidate.Changed && Fits(reader, candidate.Tree) == Fit.Prefix)
                    return (candidate.Tree, LayoutSource.GamePrefix);
            // no type hashes before Unity 5
            if (unityTree != null && reader.serializedType?.m_OldTypeHash == null)
                return (unityTree, LayoutSource.Unity);
            return (null, LayoutSource.None);
        }

        public enum Fit { None, Prefix, Exact }

        private static (TypeTree, LayoutSource)? PickedVersion(ObjectReader reader, GameLayout.Candidate[] candidates, string gameVersion)
        {
            GameLayout.Candidate prefix = null;
            foreach (var candidate in candidates)
            {
                if (!candidate.IsFor(gameVersion))
                    continue;
                var fit = Fits(reader, candidate.Tree);
                if (fit == Fit.Exact)
                    return (candidate.Tree, candidate.Changed ? LayoutSource.GameFitted : LayoutSource.UnityFitted);
                if (fit == Fit.Prefix)
                    prefix ??= candidate;
            }
            if (prefix != null)
                return (prefix.Tree, LayoutSource.GamePrefix);
            if (candidates.Length > 0)
                Warn(reader, $"can't be read as version {gameVersion} of the game, looking for another one");
            return null;
        }

        public static (TypeTree Tree, LayoutSource Source) Resolve(string unityVersion, int classID, SerializedType type, Game game, string gameVersion = null)
        {
            var own = type?.m_Type;
            if (own?.m_Nodes != null && own.m_Nodes.Count > 0)
                return (own, LayoutSource.File);

            // scripts have a zero hash
            var hash = type?.m_OldTypeHash;
            if (hash != null && hash.AsSpan().IndexOfAnyExcept((byte)0) < 0)
                hash = null;

            var candidates = GameLayout.CandidatesFor(game, unityVersion, classID);
            var unityTree = UnityTree(unityVersion, classID);
            if (hash != null)
            {
                foreach (var candidate in candidates)
                    if (TypeTreeHash.Matches(candidate.Tree, hash))
                        return (candidate.Tree, candidate.Changed ? LayoutSource.GameVerified : LayoutSource.UnityVerified);
                if (unityTree != null && TypeTreeHash.Matches(unityTree, hash))
                    return (unityTree, LayoutSource.UnityVerified);
            }
            if (candidates.Length > 0)
            {
                var chosen = (gameVersion != null ? Array.Find(candidates, c => c.IsFor(gameVersion)) : null) ?? candidates[0];
                return (chosen.Tree, chosen.Changed ? LayoutSource.Game : LayoutSource.Unity);
            }
            return unityTree != null ? (unityTree, LayoutSource.Unity) : (null, LayoutSource.None);
        }

        private static TypeTree UnityTree(string unityVersion, int classID)
        {
            var unity = UnityTypeTrees.Bundled.GetClasses(unityVersion);
            return unity != null && unity.TryGet(classID, out var unityClass) && !unityClass.IsAbstract ? unityClass.Tree : null;
        }

        public static Fit Fits(ObjectReader reader, TypeTree tree)
        {
            var position = reader.Position;
            try
            {
                reader.Position = reader.byteStart;
                LayoutPlan.For(tree).Skip(reader, 0);
                return reader.Position == reader.byteStart + reader.byteSize ? Fit.Exact : Fit.Prefix;
            }
            catch (Exception)
            {
                return Fit.None;
            }
            finally
            {
                reader.Position = position;
            }
        }

        internal static void Begin(ObjectReader reader)
        {
            var plan = IsUsedBy(reader.type) ? PlanFor(reader) : null;
            reader.Fields = plan != null ? new FieldReader(reader, plan, 0) : default;
        }

        public static bool HasLayout(ObjectReader reader) => IsUsedBy(reader.type) && PlanFor(reader) != null;

        public static TypeTree TreeOf(ObjectReader reader) => PlanFor(reader)?.Tree;

        private static LayoutPlan PlanFor(ObjectReader reader)
        {
            var file = reader.assetsFile;
            var type = reader.serializedType;
            if (type?.Layout is { } shared && shared.UnityVersion == file.unityVersion)
                return shared.Plan;
            if (file.LayoutPlans?.TryGetValue(reader.info.typeID, out var plan) == true)
                return plan;

            var (tree, source) = Resolve(reader);
            plan = tree != null ? LayoutPlan.For(tree) : null;
            // one picked by the size of an object is only good for its file
            if (type != null && (source is LayoutSource.File or LayoutSource.GameVerified or LayoutSource.UnityVerified || reader.type == ClassIDType.MonoBehaviour))
            {
                type.Layout = new(plan, file.unityVersion);
                return plan;
            }
            if (plan == null && IsUsedBy(reader.type))
                Warn(reader, "fits none of its layouts, it can only be exported raw");
            System.Threading.Interlocked.CompareExchange(ref file.LayoutPlans, new(), null);
            file.LayoutPlans.TryAdd(reader.info.typeID, plan);
            return plan;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ClassIDType, string), bool> warned = new();

        internal static void Warn(ObjectReader reader, string problem)
        {
            if (warned.TryAdd((reader.type, reader.assetsFile.unityVersion), true))
                Logger.Warning($"{reader.type} of Unity {reader.assetsFile.unityVersion} {problem}.");
        }
    }
}
