using System;

namespace AnimeStudio
{
    public static class ObjectFactory
    {
        public static bool IsKept(ClassIDType type) => IsAlwaysKept(type) || (KeepCatalogObjects && IsCatalogOnly(type));

        // false with MemoryStrategy.Disk, only changes while nothing is loaded
        public static bool KeepCatalogObjects = true;

        public static bool IsAlwaysKept(ClassIDType type) => IsSceneType(type) ? KeepScene : type switch
        {
            ClassIDType.Animator or ClassIDType.Animation or ClassIDType.Sprite or ClassIDType.SpriteAtlas => true,
            _ => false,
        };

        // MemoryStrategy.Ram only, only changes while nothing is loaded
        public static bool KeepScene = true;

        public static bool IsSceneType(ClassIDType type) => type switch
        {
            ClassIDType.GameObject or ClassIDType.Transform or ClassIDType.RectTransform
                or ClassIDType.MeshFilter or ClassIDType.MeshRenderer or ClassIDType.SkinnedMeshRenderer => true,
            _ => false,
        };

        public static bool IsLinkedComponent(ClassIDType type) => type switch
        {
            ClassIDType.Transform or ClassIDType.RectTransform or ClassIDType.MeshFilter or ClassIDType.MeshRenderer
                or ClassIDType.SkinnedMeshRenderer or ClassIDType.Animator or ClassIDType.Animation => true,
            _ => false,
        };

        public static bool IsCatalogOnly(ClassIDType type) => type switch
        {
            ClassIDType.AssetBundle or ClassIDType.ResourceManager or ClassIDType.IndexObject
                or ClassIDType.PlayerSettings or ClassIDType.NapAssetBundleIndexAsset => true,
            _ => false,
        };

        public static bool IsNameOnlySummary(ClassIDType type) => type switch
        {
            ClassIDType.Mesh or ClassIDType.AnimationClip or ClassIDType.Material or ClassIDType.TextAsset
                or ClassIDType.Font or ClassIDType.Avatar or ClassIDType.AnimatorController
                or ClassIDType.AnimatorOverrideController or ClassIDType.MovieTexture => true,
            _ => false,
        };

        private sealed class NameOnly : NamedObject
        {
            public NameOnly(ObjectReader reader) : base(reader) { }
        }

        public static string ReadName(ObjectReader objectReader) => new NameOnly(objectReader).m_Name;

        public static Type ClassOf(ClassIDType type)
        {
            if (!type.CanParse())
                return typeof(Object);
            return type switch
            {
                ClassIDType.Animation => typeof(Animation),
                ClassIDType.AnimationClip => typeof(AnimationClip),
                ClassIDType.Animator => typeof(Animator),
                ClassIDType.AnimatorController => typeof(AnimatorController),
                ClassIDType.AnimatorOverrideController => typeof(AnimatorOverrideController),
                ClassIDType.AssetBundle => typeof(AssetBundle),
                ClassIDType.AudioClip => typeof(AudioClip),
                ClassIDType.Avatar => typeof(Avatar),
                ClassIDType.Font => typeof(Font),
                ClassIDType.GameObject => typeof(GameObject),
                ClassIDType.IndexObject => typeof(IndexObject),
                ClassIDType.Material => typeof(Material),
                ClassIDType.Mesh => typeof(Mesh),
                ClassIDType.MeshFilter => typeof(MeshFilter),
                ClassIDType.MeshRenderer => typeof(MeshRenderer),
                ClassIDType.MiHoYoBinData => typeof(MiHoYoBinData),
                ClassIDType.MonoBehaviour => typeof(MonoBehaviour),
                ClassIDType.MonoScript => typeof(MonoScript),
                ClassIDType.MovieTexture => typeof(MovieTexture),
                ClassIDType.PlayerSettings => typeof(PlayerSettings),
                ClassIDType.RectTransform => typeof(RectTransform),
                ClassIDType.Shader => typeof(Shader),
                ClassIDType.SkinnedMeshRenderer => typeof(SkinnedMeshRenderer),
                ClassIDType.Sprite => typeof(Sprite),
                ClassIDType.SpriteAtlas => typeof(SpriteAtlas),
                ClassIDType.TextAsset => typeof(TextAsset),
                ClassIDType.Texture2D => typeof(Texture2D),
                ClassIDType.Transform => typeof(Transform),
                ClassIDType.VideoClip => typeof(VideoClip),
                ClassIDType.ResourceManager => typeof(ResourceManager),
                ClassIDType.NapAssetBundleIndexAsset => typeof(NapAssetBundleIndexAsset),
                _ => typeof(Object),
            };
        }

        public static Object Create(ObjectReader objectReader)
        {
            if (Layouts.IsUsedBy(objectReader.type) && !Layouts.HasLayout(objectReader))
                return Unreadable(objectReader);
            try
            {
                return CreateObject(objectReader);
            }
            catch (LayoutException e)
            {
                Layouts.Warn(objectReader, $"doesn't read with its layout, it can only be dumped or exported raw ({e.Message})");
                return Unreadable(objectReader);
            }
        }

        private static Object Unreadable(ObjectReader objectReader)
        {
            if (objectReader.type.CanParse())
                objectReader.assetsFile.assetsManager.Report?.ObjectError(objectReader.assetsFile.fileName, objectReader.m_PathID);
            return new Object(objectReader);
        }

        private static Object CreateObject(ObjectReader objectReader) => objectReader.type switch
        {
            ClassIDType.Animation when ClassIDType.Animation.CanParse() => new Animation(objectReader),
            ClassIDType.AnimationClip when ClassIDType.AnimationClip.CanParse() => new AnimationClip(objectReader),
            ClassIDType.Animator when ClassIDType.Animator.CanParse() => new Animator(objectReader),
            ClassIDType.AnimatorController when ClassIDType.AnimatorController.CanParse() => new AnimatorController(objectReader),
            ClassIDType.AnimatorOverrideController when ClassIDType.AnimatorOverrideController.CanParse() => new AnimatorOverrideController(objectReader),
            ClassIDType.AssetBundle when ClassIDType.AssetBundle.CanParse() => new AssetBundle(objectReader),
            ClassIDType.AudioClip when ClassIDType.AudioClip.CanParse() => new AudioClip(objectReader),
            ClassIDType.Avatar when ClassIDType.Avatar.CanParse() => new Avatar(objectReader),
            ClassIDType.Font when ClassIDType.Font.CanParse() => new Font(objectReader),
            ClassIDType.GameObject when ClassIDType.GameObject.CanParse() => new GameObject(objectReader),
            ClassIDType.IndexObject when ClassIDType.IndexObject.CanParse() => new IndexObject(objectReader),
            ClassIDType.Material when ClassIDType.Material.CanParse() => new Material(objectReader),
            ClassIDType.Mesh when ClassIDType.Mesh.CanParse() => new Mesh(objectReader),
            ClassIDType.MeshFilter when ClassIDType.MeshFilter.CanParse() => new MeshFilter(objectReader),
            ClassIDType.MeshRenderer when ClassIDType.MeshRenderer.CanParse() => new MeshRenderer(objectReader),
            ClassIDType.MiHoYoBinData when ClassIDType.MiHoYoBinData.CanParse() => new MiHoYoBinData(objectReader),
            ClassIDType.MonoBehaviour when ClassIDType.MonoBehaviour.CanParse() => new MonoBehaviour(objectReader),
            ClassIDType.MonoScript when ClassIDType.MonoScript.CanParse() => new MonoScript(objectReader),
            ClassIDType.MovieTexture when ClassIDType.MovieTexture.CanParse() => new MovieTexture(objectReader),
            ClassIDType.PlayerSettings when ClassIDType.PlayerSettings.CanParse() => new PlayerSettings(objectReader),
            ClassIDType.RectTransform when ClassIDType.RectTransform.CanParse() => new RectTransform(objectReader),
            ClassIDType.Shader when ClassIDType.Shader.CanParse() => new Shader(objectReader),
            ClassIDType.SkinnedMeshRenderer when ClassIDType.SkinnedMeshRenderer.CanParse() => new SkinnedMeshRenderer(objectReader),
            ClassIDType.Sprite when ClassIDType.Sprite.CanParse() => new Sprite(objectReader),
            ClassIDType.SpriteAtlas when ClassIDType.SpriteAtlas.CanParse() => new SpriteAtlas(objectReader),
            ClassIDType.TextAsset when ClassIDType.TextAsset.CanParse() => new TextAsset(objectReader),
            ClassIDType.Texture2D when ClassIDType.Texture2D.CanParse() => new Texture2D(objectReader),
            ClassIDType.Transform when ClassIDType.Transform.CanParse() => new Transform(objectReader),
            ClassIDType.VideoClip when ClassIDType.VideoClip.CanParse() => new VideoClip(objectReader),
            ClassIDType.ResourceManager when ClassIDType.ResourceManager.CanParse() => new ResourceManager(objectReader),
            ClassIDType.NapAssetBundleIndexAsset when ClassIDType.NapAssetBundleIndexAsset.CanParse() => new NapAssetBundleIndexAsset(objectReader),
            _ => new Object(objectReader),
        };
    }
}
