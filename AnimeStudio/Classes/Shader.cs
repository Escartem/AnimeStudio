using System.Collections.Generic;

namespace AnimeStudio
{
    public enum ShaderCompilerPlatform
    {
        None = -1,
        GL = 0,
        D3D9 = 1,
        Xbox360 = 2,
        PS3 = 3,
        D3D11 = 4,
        GLES20 = 5,
        NaCl = 6,
        Flash = 7,
        D3D11_9x = 8,
        GLES3Plus = 9,
        PSP2 = 10,
        PS4 = 11,
        XboxOne = 12,
        PSM = 13,
        Metal = 14,
        OpenGLCore = 15,
        N3DS = 16,
        WiiU = 17,
        Vulkan = 18,
        Switch = 19,
        XboxOneD3D12 = 20,
        GameCoreXboxOne = 21,
        GameCoreScarlett = 22,
        PS5 = 23,
        PS5NGGC = 24,
        WebGPU = 26,
        D3D12 = 28
    };

    // big blobs stay in the file until used, some shaders hold hundreds of megabytes
    public class ShaderPlatformInfos
    {
        public uint[] m_SubProgramInfoOffsets;
        public uint[] m_SubProgramInfoLengths;
        public byte[] m_CompressDictionary;
        public uint[] m_SubProgramCodeOffsets;
        public uint[] m_SubProgramCodeCompressedLengths;
        public uint[] m_SubProgramCodeDecompressedLengths;
        public ulong[] m_CompressMask;
        public byte[] m_SubProgramInfoBlob => shader.ReadBlob(infoBlob);
        public byte[] m_CompressedCodeBlob => shader.ReadBlob(codeBlob);
        public List<PPtr<Object>> m_SubProgramCodes;

        private readonly Shader shader;
        private readonly (long Offset, int Size) infoBlob;
        private readonly (long Offset, int Size) codeBlob;

        internal ShaderPlatformInfos(ref FieldReader f, Shader shader)
        {
            this.shader = shader;
            m_SubProgramInfoOffsets = f.Array<uint>("m_SubProgramInfoOffsets");
            m_SubProgramInfoLengths = f.Array<uint>("m_SubProgramInfoLengths");
            infoBlob = f.Blob("m_SubProgramInfoBlob");
            m_CompressDictionary = f.Bytes("m_CompressDictionary");
            m_SubProgramCodeOffsets = f.Array<uint>("m_SubProgramCodeOffsets");
            m_SubProgramCodeCompressedLengths = f.Array<uint>("m_SubProgramCodeCompressedLengths");
            m_SubProgramCodeDecompressedLengths = f.Array<uint>("m_SubProgramCodeDecompressedLengths");
            m_CompressMask = f.Array<ulong>("m_CompressMask");
            codeBlob = f.Blob("m_CompressedCodeBlob");
            if (f.Has("m_SubProgramCodes"))
                m_SubProgramCodes = f.PPtrList<Object>("m_SubProgramCodes");
        }

        public (byte[] Code, int DecompressedLength, bool IsCompressed) ReadCode(int index)
        {
            if (m_SubProgramCodes?.Count > 0)
            {
                if (!m_SubProgramCodes[index].TryGet(out var program))
                    throw new System.IO.FileNotFoundException($"The code of program {index} is in a file that isn't loaded");
                var reader = program.OpenReader();
                Layouts.Begin(reader);
                ref var f = ref reader.Fields;
                return (f.Bytes("m_Code"), (int)f.UInt32("m_DecompressedLength"), f.Bool("m_IsCompressed"));
            }
            var code = shader.ReadBlob((codeBlob.Offset + m_SubProgramCodeOffsets[index], (int)m_SubProgramCodeCompressedLengths[index]));
            return (code, (int)m_SubProgramCodeDecompressedLengths[index], (m_CompressMask[index / 64] & 1ul << (index % 64)) != 0);
        }
    }

    public class Shader : NamedObject
    {
        public byte[] m_Script;
        //5.3 - 5.4
        public uint decompressedSize;
        public byte[] m_SubProgramBlob;
        //5.5 and up
        public SerializedShader m_ParsedForm => parsedForm ??= ReadParsedForm();
        public bool m_UseExternalBlobs;
        public int[] m_SubShaderBinaryDataLODs;
        public List<PPtr<Object>> m_SubShaderBinaryData;
        public ShaderCompilerPlatform[] platforms;
        public uint[][] offsets;
        public uint[][] compressedLengths;
        public uint[][] decompressedLengths;
        public byte[] compressedBlob => blob is { } range ? ReadBlob(range) : null;
        public uint[] stageCounts;
        public ShaderPlatformInfos[] platformInfos;

        public override string Name => parsedName ?? m_Name;

        private readonly string parsedName;
        private readonly (long Offset, int Size)? blob;
        private SerializedShader parsedForm;

        public Shader(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            if (!f.Has("m_ParsedForm"))
            {
                m_Script = f.Bytes("m_Script");
                if (f.Has("m_SubProgramBlob"))
                {
                    decompressedSize = f.UInt32("decompressedSize");
                    m_SubProgramBlob = f.Bytes("m_SubProgramBlob");
                }
                return;
            }

            // parsing it all takes gigabytes for the biggest ones
            parsedName = f.Struct("m_ParsedForm", static (ref FieldReader e) => e.String("m_Name"));
            if (f.Has("m_UseExternalBlobs"))
            {
                m_UseExternalBlobs = f.Bool("m_UseExternalBlobs");
                m_SubShaderBinaryDataLODs = f.Array<int>("m_SubShaderBinaryDataLODs");
                m_SubShaderBinaryData = f.PPtrList<Object>("m_SubShaderBinaryData");
            }
            platforms = System.Array.ConvertAll(f.Array<uint>("platforms"), x => (ShaderCompilerPlatform)x);
            if (f.Has("platformInfos"))
                platformInfos = f.Array("platformInfos", (ref FieldReader e) => new ShaderPlatformInfos(ref e, this));
            if (f.Has("offsets"))
            {
                offsets = ReadBlobTable(ref f, "offsets");
                compressedLengths = ReadBlobTable(ref f, "compressedLengths");
                decompressedLengths = ReadBlobTable(ref f, "decompressedLengths");
            }
            if (f.Has("compressedBlob"))
            {
                blob = f.Blob("compressedBlob");
                // the type tree doesn't have the second one
                if (reader.Game.Hooks.StoresRawShaderBlobs && StartsWithMinusOne(reader, blob.Value))
                {
                    var size = reader.ReadInt32();
                    blob = (reader.Position, size);
                    return;
                }
            }
            if (f.Has("stageCounts"))
                stageCounts = f.Array<uint>("stageCounts");
        }

        private static bool StartsWithMinusOne(ObjectReader reader, (long Offset, int Size) range)
        {
            if (range.Size < 4)
                return false;
            var position = reader.Position;
            reader.Position = range.Offset;
            var value = reader.ReadInt32();
            reader.Position = position;
            return value == -1;
        }

        public bool HasField(string name)
        {
            var form = OpenLayout();
            return System.Array.Exists(form.Fields.Plan.Nodes, x => x.Name == name);
        }

        // one value per platform before 2019.3
        private static uint[][] ReadBlobTable(ref FieldReader f, string name) => f.ElementTypeOf(name) == "vector"
            ? f.Array(name, static (ref FieldReader e) => e.Array<uint>(FieldReader.Self))
            : System.Array.ConvertAll(f.Array<uint>(name), x => new[] { x });

        private SerializedShader ReadParsedForm()
        {
            if (parsedName == null)
                return null;
            return OpenLayout().Fields.Struct("m_ParsedForm", static (ref FieldReader e) => new SerializedShader(ref e));
        }

        private ObjectReader OpenLayout()
        {
            var form = assetsFile.CreateObjectReader(info);
            Layouts.Begin(form);
            return form;
        }

        internal byte[] ReadBlob((long Offset, int Size) range)
        {
            var data = new byte[range.Size];
            var stream = assetsFile.CreateObjectReader(info).BaseStream;
            stream.Position = range.Offset;
            stream.ReadExactly(data);
            return data;
        }
    }
}
