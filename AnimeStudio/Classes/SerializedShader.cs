using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio
{
    public class Hash128
    {
        private static readonly string[] fields = Enumerable.Range(0, 16).Select(x => $"bytes[{x}]").ToArray();

        public byte[] bytes;

        public Hash128(ref FieldReader f)
        {
            bytes = new byte[fields.Length];
            for (int i = 0; i < fields.Length; i++)
                bytes[i] = f.Byte(fields[i]);
        }
    }

    public enum TextureDimension
    {
        Unknown = -1,
        None = 0,
        Any = 1,
        Tex2D = 2,
        Tex3D = 3,
        Cube = 4,
        Tex2DArray = 5,
        CubeArray = 6
    };

    public class SerializedTextureProperty
    {
        public string m_DefaultName;
        public TextureDimension m_TexDim;

        public SerializedTextureProperty(ref FieldReader f)
        {
            m_DefaultName = f.String("m_DefaultName");
            m_TexDim = (TextureDimension)f.Int32("m_TexDim");
        }
    }

    public enum SerializedPropertyType
    {
        Color = 0,
        Vector = 1,
        Float = 2,
        Range = 3,
        Texture = 4,
        Int = 5
    };

    [Flags]
    public enum SerializedPropertyFlag
    {
        HideInInspector = 1 << 0,
        PerRendererData = 1 << 1,
        NoScaleOffset = 1 << 2,
        Normal = 1 << 3,
        HDR = 1 << 4,
        Gamma = 1 << 5,
        NonModifiableTextureData = 1 << 6,
        MainTexture = 1 << 7,
        MainColor = 1 << 8,
    }

    public class SerializedProperty
    {
        public string m_Name;
        public string m_Description;
        public string[] m_Attributes;
        public SerializedPropertyType m_Type;
        public SerializedPropertyFlag m_Flags;
        public float[] m_DefValue;
        public SerializedTextureProperty m_DefTexture;

        public SerializedProperty(ref FieldReader f)
        {
            m_Name = f.String("m_Name");
            m_Description = f.String("m_Description");
            m_Attributes = f.Strings("m_Attributes");
            m_Type = (SerializedPropertyType)f.Int32("m_Type");
            m_Flags = (SerializedPropertyFlag)f.UInt32("m_Flags");
            m_DefValue = new[] { f.Single("m_DefValue[0]"), f.Single("m_DefValue[1]"), f.Single("m_DefValue[2]"), f.Single("m_DefValue[3]") };
            m_DefTexture = f.Struct("m_DefTexture", static (ref FieldReader e) => new SerializedTextureProperty(ref e));
        }
    }

    public class SerializedProperties
    {
        public List<SerializedProperty> m_Props;

        public SerializedProperties(ref FieldReader f)
        {
            m_Props = f.List("m_Props", static (ref FieldReader e) => new SerializedProperty(ref e));
        }
    }

    public class SerializedShaderFloatValue
    {
        public float val;
        public string name;

        // the state is a property of the material, like Cull [_Cull]
        public bool IsProperty => !string.IsNullOrEmpty(name) && name != "<noninit>";

        public SerializedShaderFloatValue(ref FieldReader f)
        {
            val = f.Single("val");
            name = f.String("name");
        }

        internal static SerializedShaderFloatValue Read(ref FieldReader f, string name) => f.Struct(name, static (ref FieldReader e) => new SerializedShaderFloatValue(ref e));
    }

    public class SerializedShaderRTBlendState
    {
        public SerializedShaderFloatValue srcBlend;
        public SerializedShaderFloatValue destBlend;
        public SerializedShaderFloatValue srcBlendAlpha;
        public SerializedShaderFloatValue destBlendAlpha;
        public SerializedShaderFloatValue blendOp;
        public SerializedShaderFloatValue blendOpAlpha;
        public SerializedShaderFloatValue colMask;

        public SerializedShaderRTBlendState(ref FieldReader f)
        {
            srcBlend = SerializedShaderFloatValue.Read(ref f, "srcBlend");
            destBlend = SerializedShaderFloatValue.Read(ref f, "destBlend");
            srcBlendAlpha = SerializedShaderFloatValue.Read(ref f, "srcBlendAlpha");
            destBlendAlpha = SerializedShaderFloatValue.Read(ref f, "destBlendAlpha");
            blendOp = SerializedShaderFloatValue.Read(ref f, "blendOp");
            blendOpAlpha = SerializedShaderFloatValue.Read(ref f, "blendOpAlpha");
            colMask = SerializedShaderFloatValue.Read(ref f, "colMask");
        }
    }

    public class SerializedStencilOp
    {
        public SerializedShaderFloatValue pass;
        public SerializedShaderFloatValue fail;
        public SerializedShaderFloatValue zFail;
        public SerializedShaderFloatValue comp;

        public SerializedStencilOp(ref FieldReader f)
        {
            pass = SerializedShaderFloatValue.Read(ref f, "pass");
            fail = SerializedShaderFloatValue.Read(ref f, "fail");
            zFail = SerializedShaderFloatValue.Read(ref f, "zFail");
            comp = SerializedShaderFloatValue.Read(ref f, "comp");
        }
    }

    public class SerializedShaderVectorValue
    {
        public SerializedShaderFloatValue x;
        public SerializedShaderFloatValue y;
        public SerializedShaderFloatValue z;
        public SerializedShaderFloatValue w;
        public string name;

        public SerializedShaderVectorValue(ref FieldReader f)
        {
            x = SerializedShaderFloatValue.Read(ref f, "x");
            y = SerializedShaderFloatValue.Read(ref f, "y");
            z = SerializedShaderFloatValue.Read(ref f, "z");
            w = SerializedShaderFloatValue.Read(ref f, "w");
            name = f.String("name");
        }
    }

    public enum FogMode
    {
        Unknown = -1,
        Disabled = 0,
        Linear = 1,
        Exp = 2,
        Exp2 = 3
    };

    public class SerializedShaderState
    {
        public string m_Name;
        public List<SerializedShaderRTBlendState> rtBlend;
        public bool rtSeparateBlend;
        public SerializedShaderFloatValue zClip;
        public SerializedShaderFloatValue zTest;
        public SerializedShaderFloatValue zWrite;
        public SerializedShaderFloatValue culling;
        public SerializedShaderFloatValue conservative;
        public SerializedShaderFloatValue offsetFactor;
        public SerializedShaderFloatValue offsetUnits;
        public SerializedShaderFloatValue alphaToMask;
        public SerializedStencilOp stencilOp;
        public SerializedStencilOp stencilOpFront;
        public SerializedStencilOp stencilOpBack;
        public SerializedShaderFloatValue stencilReadMask;
        public SerializedShaderFloatValue stencilWriteMask;
        public SerializedShaderFloatValue stencilRef;
        public SerializedShaderFloatValue fogStart;
        public SerializedShaderFloatValue fogEnd;
        public SerializedShaderFloatValue fogDensity;
        public SerializedShaderVectorValue fogColor;
        public FogMode fogMode;
        public int gpuProgramID;
        public SerializedTagMap m_Tags;
        public int m_LOD;
        public bool lighting;

        public SerializedShaderState(ref FieldReader f)
        {
            m_Name = f.String("m_Name");
            rtBlend = new List<SerializedShaderRTBlendState>(8);
            for (int i = 0; i < 8; i++)
                rtBlend.Add(f.Struct($"rtBlend{i}", static (ref FieldReader e) => new SerializedShaderRTBlendState(ref e)));
            rtSeparateBlend = f.Bool("rtSeparateBlend");
            if (f.Has("zClip"))
                zClip = SerializedShaderFloatValue.Read(ref f, "zClip");
            zTest = SerializedShaderFloatValue.Read(ref f, "zTest");
            zWrite = SerializedShaderFloatValue.Read(ref f, "zWrite");
            culling = SerializedShaderFloatValue.Read(ref f, "culling");
            if (f.Has("conservative"))
                conservative = SerializedShaderFloatValue.Read(ref f, "conservative");
            offsetFactor = SerializedShaderFloatValue.Read(ref f, "offsetFactor");
            offsetUnits = SerializedShaderFloatValue.Read(ref f, "offsetUnits");
            alphaToMask = SerializedShaderFloatValue.Read(ref f, "alphaToMask");
            stencilOp = f.Struct("stencilOp", static (ref FieldReader e) => new SerializedStencilOp(ref e));
            stencilOpFront = f.Struct("stencilOpFront", static (ref FieldReader e) => new SerializedStencilOp(ref e));
            stencilOpBack = f.Struct("stencilOpBack", static (ref FieldReader e) => new SerializedStencilOp(ref e));
            stencilReadMask = SerializedShaderFloatValue.Read(ref f, "stencilReadMask");
            stencilWriteMask = SerializedShaderFloatValue.Read(ref f, "stencilWriteMask");
            stencilRef = SerializedShaderFloatValue.Read(ref f, "stencilRef");
            fogStart = SerializedShaderFloatValue.Read(ref f, "fogStart");
            fogEnd = SerializedShaderFloatValue.Read(ref f, "fogEnd");
            fogDensity = SerializedShaderFloatValue.Read(ref f, "fogDensity");
            fogColor = f.Struct("fogColor", static (ref FieldReader e) => new SerializedShaderVectorValue(ref e));
            fogMode = (FogMode)f.Int32("fogMode");
            gpuProgramID = f.Int32("gpuProgramID");
            m_Tags = f.Struct("m_Tags", static (ref FieldReader e) => new SerializedTagMap(ref e));
            m_LOD = f.Int32("m_LOD");
            lighting = f.Bool("lighting");
        }
    }

    public class ShaderBindChannel
    {
        public sbyte source;
        public sbyte target;

        public ShaderBindChannel(ref FieldReader f)
        {
            source = f.SByte("source");
            target = f.SByte("target");
        }
    }

    public class ParserBindChannels
    {
        public List<ShaderBindChannel> m_Channels;
        public uint m_SourceMap;

        public ParserBindChannels(ref FieldReader f)
        {
            m_Channels = f.List("m_Channels", static (ref FieldReader e) => new ShaderBindChannel(ref e));
            m_SourceMap = (uint)f.Int32("m_SourceMap");
        }
    }

    public enum ShaderGpuProgramType
    {
        Unknown = 0,
        GLLegacy = 1,
        GLES31AEP = 2,
        GLES31 = 3,
        GLES3 = 4,
        GLES = 5,
        GLCore32 = 6,
        GLCore41 = 7,
        GLCore43 = 8,
        DX9VertexSM20 = 9,
        DX9VertexSM30 = 10,
        DX9PixelSM20 = 11,
        DX9PixelSM30 = 12,
        DX10Level9Vertex = 13,
        DX10Level9Pixel = 14,
        DX11VertexSM40 = 15,
        DX11VertexSM50 = 16,
        DX11PixelSM40 = 17,
        DX11PixelSM50 = 18,
        DX11GeometrySM40 = 19,
        DX11GeometrySM50 = 20,
        DX11HullSM50 = 21,
        DX11DomainSM50 = 22,
        MetalVS = 23,
        MetalFS = 24,
        SPIRV = 25,
        ConsoleVS = 26,
        ConsoleFS = 27,
        ConsoleHS = 28,
        ConsoleDS = 29,
        ConsoleGS = 30,
        RayTracing = 31,
        PS5NGGC = 32,
        WebGPU = 33
    };

    public class SerializedSubProgram
    {
        public uint m_BlobIndex;
        public ParserBindChannels m_Channels;
        public ushort[] m_KeywordIndices;
        public sbyte m_ShaderHardwareTier;
        public ShaderGpuProgramType m_GpuProgramType;
        public SerializedProgramParameters m_Parameters;
        public List<VectorParameter> m_VectorParams;
        public List<MatrixParameter> m_MatrixParams;
        public List<TextureParameter> m_TextureParams;
        public List<BufferBinding> m_BufferParams;
        public List<ConstantBuffer> m_ConstantBuffers;
        public List<BufferBinding> m_ConstantBufferBindings;
        public List<UAVParameter> m_UAVParams;
        public List<SamplerParameter> m_Samplers;

        public SerializedSubProgram(ref FieldReader f)
        {
            m_BlobIndex = f.UInt32("m_BlobIndex");
            m_Channels = f.Struct("m_Channels", static (ref FieldReader e) => new ParserBindChannels(ref e));
            if (f.Has("m_KeywordIndices"))
                m_KeywordIndices = f.Array<ushort>("m_KeywordIndices");
            m_ShaderHardwareTier = f.SByte("m_ShaderHardwareTier");
            m_GpuProgramType = (ShaderGpuProgramType)f.SByte("m_GpuProgramType");
            if (f.Has("m_Parameters"))
            {
                m_Parameters = f.Struct("m_Parameters", static (ref FieldReader e) => new SerializedProgramParameters(ref e));
                return;
            }
            m_VectorParams = f.List("m_VectorParams", static (ref FieldReader e) => new VectorParameter(ref e));
            m_MatrixParams = f.List("m_MatrixParams", static (ref FieldReader e) => new MatrixParameter(ref e));
            m_TextureParams = f.List("m_TextureParams", static (ref FieldReader e) => new TextureParameter(ref e));
            m_BufferParams = f.List("m_BufferParams", static (ref FieldReader e) => new BufferBinding(ref e));
            m_ConstantBuffers = f.List("m_ConstantBuffers", static (ref FieldReader e) => new ConstantBuffer(ref e));
            m_ConstantBufferBindings = f.List("m_ConstantBufferBindings", static (ref FieldReader e) => new BufferBinding(ref e));
            m_UAVParams = f.List("m_UAVParams", static (ref FieldReader e) => new UAVParameter(ref e));
            if (f.Has("m_Samplers"))
                m_Samplers = f.List("m_Samplers", static (ref FieldReader e) => new SamplerParameter(ref e));
        }
    }

    public class SerializedPlayerSubProgram
    {
        public uint m_BlobIndex;
        public ushort[] m_KeywordIndices;
        public long m_ShaderRequirements;
        public ShaderGpuProgramType m_GpuProgramType;

        public SerializedPlayerSubProgram(ref FieldReader f)
        {
            m_BlobIndex = f.UInt32("m_BlobIndex");
            m_KeywordIndices = f.Array<ushort>("m_KeywordIndices");
            m_ShaderRequirements = f.Int64("m_ShaderRequirements");
            m_GpuProgramType = (ShaderGpuProgramType)f.SByte("m_GpuProgramType");
        }
    }

    public class SerializedProgram
    {
        public List<SerializedSubProgram> m_SubPrograms;
        public List<List<SerializedPlayerSubProgram>> m_PlayerSubPrograms;
        public uint[][] m_ParameterBlobIndices;
        public SerializedProgramParameters m_CommonParameters;
        public ushort[] m_SerializedKeywordStateMask;

        public SerializedProgram(ref FieldReader f)
        {
            m_SubPrograms = f.List("m_SubPrograms", static (ref FieldReader e) => new SerializedSubProgram(ref e));
            if (f.Has("m_PlayerSubPrograms"))
                m_PlayerSubPrograms = f.List("m_PlayerSubPrograms", static (ref FieldReader p) => p.List(FieldReader.Self, static (ref FieldReader e) => new SerializedPlayerSubProgram(ref e)));
            if (f.Has("m_ParameterBlobIndices"))
                m_ParameterBlobIndices = f.Array("m_ParameterBlobIndices", static (ref FieldReader e) => e.Array<uint>(FieldReader.Self));
            if (f.Has("m_CommonParameters"))
                m_CommonParameters = f.Struct("m_CommonParameters", static (ref FieldReader e) => new SerializedProgramParameters(ref e));
            if (f.Has("m_SerializedKeywordStateMask"))
                m_SerializedKeywordStateMask = f.Array<ushort>("m_SerializedKeywordStateMask");
        }
    }

    public enum PassType
    {
        Normal = 0,
        Use = 1,
        Grab = 2
    };

    public class SerializedPass
    {
        public List<Hash128> m_EditorDataHash;
        public byte[] m_Platforms;
        public ushort[] m_LocalKeywordMask;
        public ushort[] m_GlobalKeywordMask;
        public List<KeyValuePair<string, int>> m_NameIndices;
        public PassType m_Type;
        public SerializedShaderState m_State;
        public uint m_ProgramMask;
        public SerializedProgram progVertex;
        public SerializedProgram progFragment;
        public SerializedProgram progGeometry;
        public SerializedProgram progHull;
        public SerializedProgram progDomain;
        public SerializedProgram progRayTracing;
        public bool m_HasInstancingVariant;
        public string m_UseName;
        public string m_Name;
        public string m_TextureName;
        public SerializedTagMap m_Tags;
        public ushort[] m_SerializedKeywordStateMask;

        public SerializedPass(ref FieldReader f)
        {
            if (f.Has("m_EditorDataHash"))
                m_EditorDataHash = f.List("m_EditorDataHash", static (ref FieldReader e) => new Hash128(ref e));
            if (f.Has("m_Platforms"))
                m_Platforms = f.Bytes("m_Platforms");
            if (f.Has("m_LocalKeywordMask"))
                m_LocalKeywordMask = f.Array<ushort>("m_LocalKeywordMask");
            if (f.Has("m_GlobalKeywordMask"))
                m_GlobalKeywordMask = f.Array<ushort>("m_GlobalKeywordMask");
            m_NameIndices = f.List("m_NameIndices", static (ref FieldReader e) => new KeyValuePair<string, int>(e.String("first"), e.Int32("second")));
            m_Type = (PassType)f.Int32("m_Type");
            m_State = f.Struct("m_State", static (ref FieldReader e) => new SerializedShaderState(ref e));
            m_ProgramMask = f.UInt32("m_ProgramMask");
            progVertex = f.Struct("progVertex", static (ref FieldReader e) => new SerializedProgram(ref e));
            progFragment = f.Struct("progFragment", static (ref FieldReader e) => new SerializedProgram(ref e));
            progGeometry = f.Struct("progGeometry", static (ref FieldReader e) => new SerializedProgram(ref e));
            progHull = f.Struct("progHull", static (ref FieldReader e) => new SerializedProgram(ref e));
            progDomain = f.Struct("progDomain", static (ref FieldReader e) => new SerializedProgram(ref e));
            if (f.Has("progRayTracing"))
                progRayTracing = f.Struct("progRayTracing", static (ref FieldReader e) => new SerializedProgram(ref e));
            m_HasInstancingVariant = f.Bool("m_HasInstancingVariant");
            m_UseName = f.String("m_UseName");
            m_Name = f.String("m_Name");
            m_TextureName = f.String("m_TextureName");
            m_Tags = f.Struct("m_Tags", static (ref FieldReader e) => new SerializedTagMap(ref e));
            if (f.Has("m_SerializedKeywordStateMask"))
                m_SerializedKeywordStateMask = f.Array<ushort>("m_SerializedKeywordStateMask");
        }
    }

    public class SerializedTagMap
    {
        public List<KeyValuePair<string, string>> tags;

        public SerializedTagMap(ref FieldReader f)
        {
            tags = f.List("tags", static (ref FieldReader e) => new KeyValuePair<string, string>(e.String("first"), e.String("second")));
        }
    }

    public class SerializedSubShader
    {
        public List<SerializedPass> m_Passes;
        public SerializedTagMap m_Tags;
        public int m_LOD;

        public SerializedSubShader(ref FieldReader f)
        {
            m_Passes = f.List("m_Passes", static (ref FieldReader e) => new SerializedPass(ref e));
            m_Tags = f.Struct("m_Tags", static (ref FieldReader e) => new SerializedTagMap(ref e));
            m_LOD = f.Int32("m_LOD");
        }
    }

    public class SerializedShaderDependency
    {
        public string from;
        public string to;

        public SerializedShaderDependency(ref FieldReader f)
        {
            from = f.String("from");
            to = f.String("to");
        }
    }

    public class SerializedCustomEditorForRenderPipeline
    {
        public string customEditorName;
        public string renderPipelineType;

        public SerializedCustomEditorForRenderPipeline(ref FieldReader f)
        {
            customEditorName = f.String("customEditorName");
            renderPipelineType = f.String("renderPipelineType");
        }
    }

    public class SerializedShader
    {
        public SerializedProperties m_PropInfo;
        public List<SerializedSubShader> m_SubShaders;
        public string[] m_KeywordNames;
        public string[] m_DifferentMaterialCbKeywordNames;
        public byte[] m_KeywordFlags;
        public string m_Name;
        public string m_CustomEditorName;
        public string m_FallbackName;
        public List<SerializedShaderDependency> m_Dependencies;
        public List<SerializedCustomEditorForRenderPipeline> m_CustomEditorForRenderPipelines;
        public bool m_DisableNoSubshadersMessage;

        public SerializedShader(ref FieldReader f)
        {
            m_PropInfo = f.Struct("m_PropInfo", static (ref FieldReader e) => new SerializedProperties(ref e));
            m_SubShaders = f.List("m_SubShaders", static (ref FieldReader e) => new SerializedSubShader(ref e));
            if (f.Has("m_KeywordNames"))
                m_KeywordNames = f.Strings("m_KeywordNames");
            if (f.Has("m_DifferentMaterialCbKeywordNames"))
                m_DifferentMaterialCbKeywordNames = f.Strings("m_DifferentMaterialCbKeywordNames");
            if (f.Has("m_KeywordFlags"))
                m_KeywordFlags = f.Bytes("m_KeywordFlags");
            m_Name = f.String("m_Name");
            m_CustomEditorName = f.String("m_CustomEditorName");
            m_FallbackName = f.String("m_FallbackName");
            m_Dependencies = f.List("m_Dependencies", static (ref FieldReader e) => new SerializedShaderDependency(ref e));
            if (f.Has("m_CustomEditorForRenderPipelines"))
                m_CustomEditorForRenderPipelines = f.List("m_CustomEditorForRenderPipelines", static (ref FieldReader e) => new SerializedCustomEditorForRenderPipeline(ref e));
            m_DisableNoSubshadersMessage = f.Bool("m_DisableNoSubshadersMessage");
        }
    }
}
