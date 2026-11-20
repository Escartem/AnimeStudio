using System;
using System.Collections.Generic;

namespace AnimeStudio
{
    public class SpriteAtlasData
    {
        public PPtr<Texture2D> texture;
        public PPtr<Texture2D> alphaTexture;
        public Rectf textureRect;
        public Vector2 textureRectOffset;
        public Vector2 atlasRectOffset;
        public Vector4 uvTransform;
        public float downscaleMultiplier;
        public SpriteSettings settingsRaw;
        public List<SecondarySpriteTexture> secondaryTextures;

        public SpriteAtlasData(ref FieldReader f)
        {
            texture = f.PPtr<Texture2D>("texture");
            alphaTexture = f.PPtr<Texture2D>("alphaTexture");
            textureRect = f.Struct("textureRect", static (ref FieldReader s) => new Rectf(ref s));
            textureRectOffset = f.Vector2("textureRectOffset");
            if (f.Has("atlasRectOffset"))
                atlasRectOffset = f.Vector2("atlasRectOffset");
            uvTransform = f.Vector4("uvTransform");
            downscaleMultiplier = f.Single("downscaleMultiplier");
            settingsRaw = new SpriteSettings(f.UInt32("settingsRaw"));
            if (f.Has("secondaryTextures"))
                secondaryTextures = f.List("secondaryTextures", static (ref FieldReader e) => new SecondarySpriteTexture(ref e));
        }
    }

    public sealed class SpriteAtlas : NamedObject
    {
        public List<PPtr<Sprite>> m_PackedSprites;
        public Dictionary<KeyValuePair<Guid, long>, SpriteAtlasData> m_RenderDataMap;
        public bool m_IsVariant;

        public SpriteAtlas(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_PackedSprites = f.PPtrList<Sprite>("m_PackedSprites");
            var renderData = f.List("m_RenderDataMap", static (ref FieldReader e) => (Key: e.Struct("first", Sprite.ReadRenderDataKey), Data: e.Struct("second", static (ref FieldReader d) => new SpriteAtlasData(ref d))));
            m_RenderDataMap = new Dictionary<KeyValuePair<Guid, long>, SpriteAtlasData>(renderData.Count);
            foreach (var (key, data) in renderData)
                m_RenderDataMap[key] = data;
            m_IsVariant = f.Bool("m_IsVariant");
        }
    }
}
