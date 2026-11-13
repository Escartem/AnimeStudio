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
        // False reads the classes without their layout when they can, for LayoutCheck compare.
        public static bool Enabled = true;

        // Only read through a layout, a plain Object when none fits. Derived classes share the reader of their base, so
        // they have to be listed too.
        private static readonly HashSet<ClassIDType> layoutOnly = new()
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
        };

        // Can be read both with and without a layout.
        private static readonly HashSet<ClassIDType> migrated = new();

        public static bool IsMigrated(ClassIDType type) => migrated.Contains(type) || layoutOnly.Contains(type);

        public static bool IsLayoutOnly(ClassIDType type) => layoutOnly.Contains(type);

        // in order: the file's own tree, the one its type hash names, the one that fits the object's bytes
        public static (TypeTree Tree, LayoutSource Source) Resolve(ObjectReader reader)
        {
            var (tree, source) = Resolve(reader.assetsFile.unityVersion, reader.info.classID, reader.serializedType, reader.Game);
            if (source is LayoutSource.File or LayoutSource.GameVerified or LayoutSource.UnityVerified)
                return (tree, source);

            var candidates = GameLayout.CandidatesFor(reader.Game?.Type ?? GameType.Normal, reader.assetsFile.unityVersion, reader.info.classID);
            foreach (var candidate in candidates)
                if (Fits(reader, candidate.Tree) == Fit.Exact)
                    return (candidate.Tree, candidate.Changed ? LayoutSource.GameFitted : LayoutSource.UnityFitted);
            var unityTree = UnityTree(reader.assetsFile.unityVersion, reader.info.classID);
            if (unityTree != null && Fits(reader, unityTree) == Fit.Exact)
                return (unityTree, LayoutSource.UnityFitted);
            foreach (var candidate in candidates)
                if (candidate.Changed && Fits(reader, candidate.Tree) == Fit.Prefix)
                    return (candidate.Tree, LayoutSource.GamePrefix);
            return (null, LayoutSource.None);
        }

        public enum Fit { None, Prefix, Exact }

        public static (TypeTree Tree, LayoutSource Source) Resolve(string unityVersion, int classID, SerializedType type, Game game)
        {
            var own = type?.m_Type;
            if (own?.m_Nodes != null && own.m_Nodes.Count > 0)
                return (own, LayoutSource.File);

            // scripts have a zero hash
            var hash = type?.m_OldTypeHash;
            if (hash != null && hash.AsSpan().IndexOfAnyExcept((byte)0) < 0)
                hash = null;

            var candidates = GameLayout.CandidatesFor(game?.Type ?? GameType.Normal, unityVersion, classID);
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
                return (candidates[0].Tree, candidates[0].Changed ? LayoutSource.Game : LayoutSource.Unity);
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

        // The first object of each type picks the layout for the whole file.
        internal static void Begin(ObjectReader reader)
        {
            reader.Fields = default;
            if (reader.LegacyOnly || !IsMigrated(reader.type) || (!Enabled && !IsLayoutOnly(reader.type)))
                return;
            var plan = PlanFor(reader);
            if (plan != null)
                reader.Fields = new FieldReader(reader, plan, 0);
        }

        public static bool HasLayout(ObjectReader reader) => !reader.LegacyOnly && PlanFor(reader) != null;

        private static LayoutPlan PlanFor(ObjectReader reader)
        {
            var file = reader.assetsFile;
            var plans = file.LayoutPlans;
            if (plans == null)
            {
                System.Threading.Interlocked.CompareExchange(ref file.LayoutPlans, new(), null);
                plans = file.LayoutPlans;
            }
            if (!plans.TryGetValue(reader.info.typeID, out var plan))
            {
                var (tree, _) = Resolve(reader);
                plan = tree != null ? LayoutPlan.For(tree) : null;
                if (tree == null)
                    NoFit(reader);
                plans.TryAdd(reader.info.typeID, plan);
            }
            return plan;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ClassIDType, string), bool> warned = new();

        private static void NoFit(ObjectReader reader)
        {
            if (warned.TryAdd((reader.type, reader.assetsFile.unityVersion), true))
                Logger.Warning($"{reader.type} of Unity {reader.assetsFile.unityVersion} fits none of its layouts, read {(IsLayoutOnly(reader.type) ? "as a plain object" : "without it")} instead.");
        }

        // Warns once per class and version.
        internal static void Failed(ObjectReader reader, LayoutException e)
        {
            if (warned.TryAdd((reader.type, reader.assetsFile.unityVersion), true))
                Logger.Warning($"{reader.type} of Unity {reader.assetsFile.unityVersion} doesn't read with its layout, read {(IsLayoutOnly(reader.type) ? "as a plain object" : "without it")} instead: {e.Message}");
            reader.LegacyOnly = true;
        }
    }
}
