using System;
using System.Collections.Generic;

namespace AnimeStudio
{
    public class SecondarySpriteTexture
    {
        public PPtr<Texture2D> texture;
        public string name;

        public SecondarySpriteTexture(ref FieldReader f)
        {
            texture = f.PPtr<Texture2D>("texture");
            name = f.String("name");
        }
    }

    public enum SpritePackingRotation
    {
        None = 0,
        FlipHorizontal = 1,
        FlipVertical = 2,
        Rotate180 = 3,
        Rotate90 = 4
    };

    public enum SpritePackingMode
    {
        Tight = 0,
        Rectangle
    };

    public enum SpriteMeshType
    {
        FullRect,
        Tight
    };

    public class SpriteSettings
    {
        public uint settingsRaw;

        public uint packed;
        public SpritePackingMode packingMode;
        public SpritePackingRotation packingRotation;
        public SpriteMeshType meshType;

        public SpriteSettings(uint raw)
        {
            settingsRaw = raw;

            packed = settingsRaw & 1; //1
            packingMode = (SpritePackingMode)((settingsRaw >> 1) & 1); //1
            packingRotation = (SpritePackingRotation)((settingsRaw >> 2) & 0xf); //4
            meshType = (SpriteMeshType)((settingsRaw >> 6) & 1); //1
            //reserved
        }
    }

    public class SpriteVertex
    {
        public Vector3 pos;
        public Vector2 uv;

        public SpriteVertex(ref FieldReader f)
        {
            pos = f.Vector3("pos");
            if (f.Has("uv"))
                uv = f.Vector2("uv");
        }
    }

    public class SpriteRenderData
    {
        public PPtr<Texture2D> texture;
        public PPtr<Texture2D> alphaTexture;
        public List<SecondarySpriteTexture> secondaryTextures;
        public List<SubMesh> m_SubMeshes;
        public byte[] m_IndexBuffer;
        public VertexData m_VertexData;
        // before 5.6
        public List<SpriteVertex> vertices;
        public ushort[] indices;
        public Matrix4x4[] m_Bindpose;
        // 2018.1 only
        public List<BoneWeights4> m_SourceSkin;
        public Rectf textureRect;
        public Vector2 textureRectOffset;
        public Vector2 atlasRectOffset;
        public SpriteSettings settingsRaw;
        public Vector4 uvTransform;
        public float downscaleMultiplier;

        public SpriteRenderData(ref FieldReader f)
        {
            var version = f.Object.version;

            texture = f.PPtr<Texture2D>("texture");
            if (f.Has("alphaTexture"))
                alphaTexture = f.PPtr<Texture2D>("alphaTexture");
            if (f.Has("secondaryTextures"))
                secondaryTextures = f.List("secondaryTextures", static (ref FieldReader e) => new SecondarySpriteTexture(ref e));
            if (f.Has("m_VertexData"))
            {
                m_SubMeshes = f.List("m_SubMeshes", static (ref FieldReader e) => new SubMesh(ref e));
                m_IndexBuffer = f.Bytes("m_IndexBuffer");
                m_VertexData = f.Struct("m_VertexData", (ref FieldReader s) => new VertexData(ref s, version));
            }
            else
            {
                vertices = f.List("vertices", static (ref FieldReader e) => new SpriteVertex(ref e));
                indices = f.Array<ushort>("indices");
            }
            if (f.Has("m_Bindpose"))
                m_Bindpose = f.Array<Matrix4x4>("m_Bindpose");
            if (f.Has("m_SourceSkin"))
                m_SourceSkin = BoneWeights4.ReadList(ref f, "m_SourceSkin");
            textureRect = f.Struct("textureRect", static (ref FieldReader s) => new Rectf(ref s));
            textureRectOffset = f.Vector2("textureRectOffset");
            if (f.Has("atlasRectOffset"))
                atlasRectOffset = f.Vector2("atlasRectOffset");
            settingsRaw = new SpriteSettings(f.UInt32("settingsRaw"));
            if (f.Has("uvTransform"))
                uvTransform = f.Vector4("uvTransform");
            if (f.Has("downscaleMultiplier"))
                downscaleMultiplier = f.Single("downscaleMultiplier");
        }
    }

    public class Rectf
    {
        public float x;
        public float y;
        public float width;
        public float height;

        public Rectf(ref FieldReader f)
        {
            x = f.Single("x");
            y = f.Single("y");
            width = f.Single("width");
            height = f.Single("height");
        }
    }

    public sealed class Sprite : NamedObject
    {
        public Rectf m_Rect;
        public Vector2 m_Offset;
        public Vector4 m_Border;
        public float m_PixelsToUnits;
        public Vector2 m_Pivot = new Vector2(0.5f, 0.5f);
        public uint m_Extrude;
        public bool m_IsPolygon;
        public KeyValuePair<Guid, long> m_RenderDataKey;
        public string[] m_AtlasTags;
        public PPtr<SpriteAtlas> m_SpriteAtlas;
        public SpriteRenderData m_RD;
        public List<Vector2[]> m_PhysicsShape;

        public Sprite(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            m_Rect = f.Struct("m_Rect", static (ref FieldReader s) => new Rectf(ref s));
            m_Offset = f.Vector2("m_Offset");
            if (f.Has("m_Border"))
                m_Border = f.Vector4("m_Border");
            m_PixelsToUnits = f.Single("m_PixelsToUnits");
            if (f.Has("m_Pivot"))
                m_Pivot = f.Vector2("m_Pivot");
            m_Extrude = f.UInt32("m_Extrude");
            if (f.Has("m_IsPolygon"))
                m_IsPolygon = f.Bool("m_IsPolygon");
            if (f.Has("m_RenderDataKey"))
            {
                m_RenderDataKey = f.Struct("m_RenderDataKey", ReadRenderDataKey);
                m_AtlasTags = f.Strings("m_AtlasTags");
                m_SpriteAtlas = f.PPtr<SpriteAtlas>("m_SpriteAtlas");
            }
            m_RD = f.Struct("m_RD", static (ref FieldReader s) => new SpriteRenderData(ref s));
            if (f.Has("m_PhysicsShape"))
                m_PhysicsShape = f.List("m_PhysicsShape", static (ref FieldReader e) => e.Array<Vector2>(FieldReader.Self));
        }

        internal static KeyValuePair<Guid, long> ReadRenderDataKey(ref FieldReader f) => new(f.Guid("first"), f.Int64("second"));
    }
}
