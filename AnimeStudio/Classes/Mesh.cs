using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace AnimeStudio
{
    public class CompressedMesh
    {
        public PackedFloatVector m_Vertices;
        public PackedFloatVector m_UV;
        public PackedFloatVector m_BindPoses;
        public PackedFloatVector m_Normals;
        public PackedFloatVector m_Tangents;
        public PackedIntVector m_Weights;
        public PackedIntVector m_NormalSigns;
        public PackedIntVector m_TangentSigns;
        public PackedFloatVector m_FloatColors;
        public PackedIntVector m_BoneIndices;
        public PackedIntVector m_Triangles;
        public PackedIntVector m_Colors;
        public uint m_UVInfo;

        public CompressedMesh(ref FieldReader f)
        {
            m_Vertices = Floats(ref f, "m_Vertices");
            m_UV = Floats(ref f, "m_UV");
            m_BindPoses = Floats(ref f, "m_BindPoses");
            m_Normals = Floats(ref f, "m_Normals");
            m_Tangents = Floats(ref f, "m_Tangents");
            m_Weights = Ints(ref f, "m_Weights");
            m_NormalSigns = Ints(ref f, "m_NormalSigns");
            m_TangentSigns = Ints(ref f, "m_TangentSigns");
            m_FloatColors = Floats(ref f, "m_FloatColors");
            m_BoneIndices = Ints(ref f, "m_BoneIndices");
            m_Triangles = Ints(ref f, "m_Triangles");
            m_Colors = Ints(ref f, "m_Colors");
            if (f.Has("m_UVInfo"))
                m_UVInfo = f.UInt32("m_UVInfo");
        }

        private static PackedFloatVector Floats(ref FieldReader f, string name) => f.Has(name) ? f.Struct(name, static (ref FieldReader s) => new PackedFloatVector(ref s)) : null;
        private static PackedIntVector Ints(ref FieldReader f, string name) => f.Has(name) ? f.Struct(name, static (ref FieldReader s) => new PackedIntVector(ref s)) : null;
    }

    public class BoneWeights4
    {
        public float[] weight;
        public int[] boneIndex;

        public BoneWeights4()
        {
            weight = new float[4];
            boneIndex = new int[4];
        }

        private struct Data
        {
            public float weight0, weight1, weight2, weight3;
            public int bone0, bone1, bone2, bone3;
        }

        public static List<BoneWeights4> ReadList(ref FieldReader f, string name) => f.Array<Data>(name).Select(x => new BoneWeights4
        {
            weight = new[] { x.weight0, x.weight1, x.weight2, x.weight3 },
            boneIndex = new[] { x.bone0, x.bone1, x.bone2, x.bone3 },
        }).ToList();
    }

    public enum GfxPrimitiveType
    {
        Triangles = 0,
        TriangleStrip = 1,
        Quads = 2,
        Lines = 3,
        LineStrip = 4,
        Points = 5
    };

    public class SubMesh
    {
        public uint firstByte;
        public uint indexCount;
        public GfxPrimitiveType topology;
        public uint triangleCount;
        public uint baseVertex;
        public uint firstVertex;
        public uint vertexCount;
        public AABB localAABB;

        public SubMesh(ref FieldReader f)
        {
            firstByte = f.UInt32("firstByte");
            indexCount = f.UInt32("indexCount");
            topology = (GfxPrimitiveType)f.Integer(f.Has("topology") ? "topology" : "isTriStrip");
            if (f.Has("triangleCount"))
                triangleCount = f.UInt32("triangleCount");
            if (f.Has("baseVertex"))
                baseVertex = f.UInt32("baseVertex");
            firstVertex = f.UInt32("firstVertex");
            vertexCount = f.UInt32("vertexCount");
            localAABB = f.Struct("localAABB", static (ref FieldReader s) => new AABB(ref s));
        }
    }

    public sealed class Mesh : NamedObject
    {
        private bool m_Use16BitIndices = true;
        public List<SubMesh> m_SubMeshes;
        private uint[] m_IndexBuffer;
        public BlendShapeData m_Shapes;
        public uint[] m_BoneNameHashes;
        public Matrix4x4[] m_BindPose { get { EnsureDecoded(); return bindPose; } }
        public int m_VertexCount { get { EnsureDecoded(); return vertexCount; } }
        public float[] m_Vertices { get { EnsureDecoded(); return vertices; } }
        public List<BoneWeights4> m_Skin { get { EnsureDecoded(); return skin; } }
        public float[] m_Normals { get { EnsureDecoded(); return normals; } }
        public float[] m_Colors { get { EnsureDecoded(); return colors; } }
        public float[] m_UV0 { get { EnsureDecoded(); return uv0; } }
        public float[] m_UV1 { get { EnsureDecoded(); return uv1; } }
        public float[] m_UV2 { get { EnsureDecoded(); return uv2; } }
        public float[] m_UV3 { get { EnsureDecoded(); return uv3; } }
        public float[] m_UV4 { get { EnsureDecoded(); return uv4; } }
        public float[] m_UV5 { get { EnsureDecoded(); return uv5; } }
        public float[] m_UV6 { get { EnsureDecoded(); return uv6; } }
        public float[] m_UV7 { get { EnsureDecoded(); return uv7; } }
        public float[] m_Tangents { get { EnsureDecoded(); return tangents; } }
        public List<uint> m_Indices { get { EnsureDecoded(); return indices; } }

        private Matrix4x4[] bindPose;
        private int vertexCount;
        private float[] vertices;
        private List<BoneWeights4> skin;
        private float[] normals;
        private float[] colors;
        private float[] uv0;
        private float[] uv1;
        private float[] uv2;
        private float[] uv3;
        private float[] uv4;
        private float[] uv5;
        private float[] uv6;
        private float[] uv7;
        private float[] tangents;
        private List<uint> indices = new List<uint>();
        private readonly object decodeLock = new object();
        private volatile bool decoded;
        private VertexData m_VertexData;
        private CompressedMesh m_CompressedMesh;
        private StreamingInfo m_StreamData;
        private bool m_CollisionMeshBaked = false;

        public Mesh(ObjectReader reader) : base(reader)
        {
            ref var f = ref reader.Fields;
            if (f.Has("m_Use16BitIndices"))
                m_Use16BitIndices = f.Int32("m_Use16BitIndices") > 0;
            m_SubMeshes = f.List("m_SubMeshes", static (ref FieldReader e) => new SubMesh(ref e));
            if (f.Has("m_ShapeVertices"))
            {
                var shapes = f.List("m_Shapes", static (ref FieldReader e) => new MeshBlendShape(ref e));
                m_Shapes = new BlendShapeData(shapes, f.Array<BlendShapeVertex>("m_ShapeVertices").ToList());
            }
            else if (f.Has("m_Shapes"))
            {
                m_Shapes = f.Struct("m_Shapes", static (ref FieldReader s) => new BlendShapeData(ref s));
            }
            // after the skin before 4.3, with the vertices before 3.5
            var hasBoneHashes = f.Has("m_BoneNameHashes");
            if (hasBoneHashes)
            {
                bindPose = f.Array<Matrix4x4>("m_BindPose");
                m_BoneNameHashes = f.Array<uint>("m_BoneNameHashes");
            }

            var m_MeshCompression = f.Byte("m_MeshCompression");
            if (f.Has("m_CollisionMeshBaked"))
                m_CollisionMeshBaked = f.Bool("m_CollisionMeshBaked");
            if (f.Has("m_IndexFormat"))
            {
                if (m_MeshCompression != 0 && LacksIndexFormat)
                    f.Raw("m_IndexFormat");
                else
                    m_Use16BitIndices = f.Int32("m_IndexFormat") == 0;
            }
            m_IndexBuffer = ToIndices(f.Bytes("m_IndexBuffer"), m_Use16BitIndices, reader.Endian);

            if (f.Has("m_VertexData"))
            {
                if (f.Has("m_Skin"))
                    skin = BoneWeights4.ReadList(ref f, "m_Skin");
                if (!hasBoneHashes)
                    bindPose = f.Array<Matrix4x4>("m_BindPose");
                m_VertexData = f.Struct("m_VertexData", (ref FieldReader s) => new VertexData(ref s, version));
            }
            else
            {
                vertices = ToFloats(f.Array<Vector3>("m_Vertices"));
                vertexCount = vertices.Length / 3;
                skin = BoneWeights4.ReadList(ref f, "m_Skin");
                bindPose = f.Array<Matrix4x4>("m_BindPose");
                uv0 = ToFloats(f.Array<Vector2>("m_UV"));
                uv1 = ToFloats(f.Array<Vector2>("m_UV1"));
                tangents = ToFloats(f.Array<Vector4>("m_Tangents"));
                normals = ToFloats(f.Array<Vector3>("m_Normals"));
            }

            if (m_CollisionMeshBaked)
                f.Raw("m_CompressedMesh");
            else
                m_CompressedMesh = f.Struct("m_CompressedMesh", static (ref FieldReader s) => new CompressedMesh(ref s));

            if (f.Has("m_Colors"))
            {
                var rgba = f.Array<uint>("m_Colors");
                if (reader.Endian == EndianType.BigEndian)
                    BinaryPrimitives.ReverseEndianness(rgba, rgba);
                colors = Array.ConvertAll(MemoryMarshal.AsBytes(rgba.AsSpan()).ToArray(), x => (float)x / 0xFF);
            }
            if (f.Has("m_StreamData"))
                m_StreamData = f.Struct("m_StreamData", static (ref FieldReader s) => new StreamingInfo(ref s));
        }

        // 2017.3 leaves the format out of compressed meshes, fixed in 2017.3.1p1
        private bool LacksIndexFormat => version[0] == 2017 && version[1] == 3 && !(version[2] == 1 && buildType.IsPatch);

        private static float[] ToFloats<T>(T[] values) where T : unmanaged => MemoryMarshal.Cast<T, float>(values).ToArray();

        private static uint[] ToIndices(byte[] data, bool use16Bit, EndianType endian)
        {
            var indices = new uint[data.Length / (use16Bit ? 2 : 4)];
            if (use16Bit)
            {
                var source = MemoryMarshal.Cast<byte, ushort>(data);
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = endian == EndianType.BigEndian ? BinaryPrimitives.ReverseEndianness(source[i]) : source[i];
            }
            else
            {
                MemoryMarshal.Cast<byte, uint>(data)[..indices.Length].CopyTo(indices);
                if (endian == EndianType.BigEndian)
                    BinaryPrimitives.ReverseEndianness(indices, indices);
            }
            return indices;
        }

        private void EnsureDecoded()
        {
            if (decoded)
                return;
            lock (decodeLock)
            {
                if (decoded)
                    return;
                try
                {
                    ProcessData();
                }
                catch (Exception e)
                {
                    Logger.Error($"Unable to decode mesh {m_Name} ({m_PathID}) in {assetsFile.fileName}", e);
                    assetsFile.assetsManager.Report?.ObjectError(assetsFile.fileName, m_PathID);
                }
                finally
                {
                    if (m_VertexData != null)
                        m_VertexData.m_DataSize = null;
                    m_CompressedMesh = null;
                    m_IndexBuffer = null;
                    decoded = true;
                }
            }
        }

        private void ProcessData()
        {
            if (!string.IsNullOrEmpty(m_StreamData?.path))
            {
                if (m_VertexData.m_VertexCount > 0)
                {
                    var resourceReader = new ResourceReader(m_StreamData.path, assetsFile, m_StreamData.offset, m_StreamData.size);
                    m_VertexData.m_DataSize = resourceReader.GetData();
                }
            }
            if (version[0] > 3 || (version[0] == 3 && version[1] >= 5)) //3.5 and up
            {
                ReadVertexData();
            }

            if (m_CollisionMeshBaked)
            {
                return;
            }

            if ((version[0] > 2 || (version[0] == 2 && version[1] >= 6))) //2.6.0 and later
            {
                DecompressCompressedMesh();
            }

            GetTriangles();
        }


        private void ReadVertexData()
        {
            var bigEndian = OpenReader().Endian == EndianType.BigEndian;
            vertexCount = (int)m_VertexData.m_VertexCount;

            for (var chn = 0; chn < m_VertexData.m_Channels.Count; chn++)
            {
                var m_Channel = m_VertexData.m_Channels[chn];
                if (m_Channel.dimension > 0)
                {
                    var m_Stream = m_VertexData.m_Streams[m_Channel.stream];
                    var channelMask = new BitArray(new[] { (int)m_Stream.channelMask });
                    if (channelMask.Get(chn))
                    {
                        if (version[0] < 2018 && chn == 2 && m_Channel.format == 2) //kShaderChannelColor && kChannelFormatColor
                        {
                            m_Channel.dimension = 4;
                        }

                        var vertexFormat = MeshHelper.ToVertexFormat(m_Channel.format, version);
                        var componentByteSize = (int)MeshHelper.GetFormatSize(vertexFormat);
                        var componentBytes = new byte[vertexCount * m_Channel.dimension * componentByteSize];
                        for (int v = 0; v < vertexCount; v++)
                        {
                            var vertexOffset = (int)m_Stream.offset + m_Channel.offset + (int)m_Stream.stride * v;
                            for (int d = 0; d < m_Channel.dimension; d++)
                            {
                                var componentOffset = vertexOffset + componentByteSize * d;
                                Buffer.BlockCopy(m_VertexData.m_DataSize, componentOffset, componentBytes, componentByteSize * (v * m_Channel.dimension + d), componentByteSize);
                            }
                        }

                        if (bigEndian && componentByteSize > 1) //swap bytes
                        {
                            for (var i = 0; i < componentBytes.Length / componentByteSize; i++)
                            {
                                var buff = new byte[componentByteSize];
                                Buffer.BlockCopy(componentBytes, i * componentByteSize, buff, 0, componentByteSize);
                                buff = buff.Reverse().ToArray();
                                Buffer.BlockCopy(buff, 0, componentBytes, i * componentByteSize, componentByteSize);
                            }
                        }

                        int[] componentsIntArray = null;
                        float[] componentsFloatArray = null;
                        // Endfield packs normals in one component
                        if (chn == 1 && m_Channel.dimension == 1)
                        {
                            componentsFloatArray = MeshHelper.DecompressEndfieldNormal(componentBytes, vertexFormat);
                        }
                        else
                        {
                            if (MeshHelper.IsIntFormat(vertexFormat))
                                componentsIntArray = MeshHelper.BytesToIntArray(componentBytes, vertexFormat);
                            else
                                componentsFloatArray = MeshHelper.BytesToFloatArray(componentBytes, vertexFormat);
                        }

                        if (version[0] >= 2018)
                        {
                            switch (chn)
                            {
                                case 0: //kShaderChannelVertex
                                    vertices = componentsFloatArray;
                                    break;
                                case 1: //kShaderChannelNormal
                                    normals = componentsFloatArray;
                                    break;
                                case 2: //kShaderChannelTangent
                                    tangents = componentsFloatArray;
                                    break;
                                case 3: //kShaderChannelColor
                                    colors = componentsFloatArray;
                                    break;
                                case 4: //kShaderChannelTexCoord0
                                    uv0 = componentsFloatArray;
                                    break;
                                case 5: //kShaderChannelTexCoord1
                                    uv1 = componentsFloatArray;
                                    break;
                                case 6: //kShaderChannelTexCoord2
                                    uv2 = componentsFloatArray;
                                    break;
                                case 7: //kShaderChannelTexCoord3
                                    uv3 = componentsFloatArray;
                                    break;
                                case 8: //kShaderChannelTexCoord4
                                    uv4 = componentsFloatArray;
                                    break;
                                case 9: //kShaderChannelTexCoord5
                                    uv5 = componentsFloatArray;
                                    break;
                                case 10: //kShaderChannelTexCoord6
                                    uv6 = componentsFloatArray;
                                    break;
                                case 11: //kShaderChannelTexCoord7
                                    uv7 = componentsFloatArray;
                                    break;
                                //2018.2 and up
                                case 12: //kShaderChannelBlendWeight
                                    if (skin == null)
                                    {
                                        InitMSkin();
                                    }
                                    for (int i = 0; i < vertexCount; i++)
                                    {
                                        for (int j = 0; j < m_Channel.dimension; j++)
                                        {
                                            skin[i].weight[j] = componentsFloatArray[i * m_Channel.dimension + j];
                                        }

                                        skin[i].weight[0] = 1.0f - skin[i].weight.Sum();

                                    }
                                    break;
                                case 13: //kShaderChannelBlendIndices
                                    if (skin == null)
                                    {
                                        InitMSkin();
                                    }
                                    for (int i = 0; i < vertexCount; i++)
                                    {
                                        for (int j = 0; j < m_Channel.dimension; j++)
                                        {
                                            skin[i].boneIndex[j] = componentsIntArray[i * m_Channel.dimension + j];
                                        }

                                        skin[i].weight[0] = 1.0f - skin[i].weight.Sum();
                                    }
                                    break;
                            }
                        }
                        else
                        {
                            switch (chn)
                            {
                                case 0: //kShaderChannelVertex
                                    vertices = componentsFloatArray;
                                    break;
                                case 1: //kShaderChannelNormal
                                    normals = componentsFloatArray;
                                    break;
                                case 2: //kShaderChannelColor
                                    colors = componentsFloatArray;
                                    break;
                                case 3: //kShaderChannelTexCoord0
                                    uv0 = componentsFloatArray;
                                    break;
                                case 4: //kShaderChannelTexCoord1
                                    uv1 = componentsFloatArray;
                                    break;
                                case 5:
                                    if (version[0] >= 5) //kShaderChannelTexCoord2
                                    {
                                        uv2 = componentsFloatArray;
                                    }
                                    else //kShaderChannelTangent
                                    {
                                        tangents = componentsFloatArray;
                                    }
                                    break;
                                case 6: //kShaderChannelTexCoord3
                                    uv3 = componentsFloatArray;
                                    break;
                                case 7: //kShaderChannelTangent
                                    tangents = componentsFloatArray;
                                    break;
                            }
                        }
                    }
                }
            }
        }

        private void DecompressCompressedMesh()
        {
            //Vertex
            if (m_CompressedMesh.m_Vertices.m_NumItems > 0)
            {
                vertexCount = (int)m_CompressedMesh.m_Vertices.m_NumItems / 3;
                vertices = m_CompressedMesh.m_Vertices.UnpackFloats(3, 3 * 4);
            }
            //UV
            if (m_CompressedMesh.m_UV.m_NumItems > 0)
            {
                var m_UVInfo = m_CompressedMesh.m_UVInfo;
                if (m_UVInfo != 0)
                {
                    const int kInfoBitsPerUV = 4;
                    const int kUVDimensionMask = 3;
                    const int kUVChannelExists = 4;
                    const int kMaxTexCoordShaderChannels = 8;

                    int uvSrcOffset = 0;
                    for (int uv = 0; uv < kMaxTexCoordShaderChannels; uv++)
                    {
                        var texCoordBits = m_UVInfo >> (uv * kInfoBitsPerUV);
                        texCoordBits &= (1u << kInfoBitsPerUV) - 1u;
                        if ((texCoordBits & kUVChannelExists) != 0)
                        {
                            var uvDim = 1 + (int)(texCoordBits & kUVDimensionMask);
                            var m_UV = m_CompressedMesh.m_UV.UnpackFloats(uvDim, uvDim * 4, uvSrcOffset, vertexCount);
                            SetUV(uv, m_UV);
                            uvSrcOffset += uvDim * vertexCount;
                        }
                    }
                }
                else
                {
                    uv0 = m_CompressedMesh.m_UV.UnpackFloats(2, 2 * 4, 0, vertexCount);
                    if (m_CompressedMesh.m_UV.m_NumItems >= vertexCount * 4)
                    {
                        uv1 = m_CompressedMesh.m_UV.UnpackFloats(2, 2 * 4, vertexCount * 2, vertexCount);
                    }
                }
            }
            //BindPose
            if (version[0] < 5)
            {
                if (m_CompressedMesh.m_BindPoses.m_NumItems > 0)
                {
                    bindPose = new Matrix4x4[m_CompressedMesh.m_BindPoses.m_NumItems / 16];
                    var m_BindPoses_Unpacked = m_CompressedMesh.m_BindPoses.UnpackFloats(16, 4 * 16);
                    var buffer = new float[16];
                    for (int i = 0; i < bindPose.Length; i++)
                    {
                        Array.Copy(m_BindPoses_Unpacked, i * 16, buffer, 0, 16);
                        bindPose[i] = new Matrix4x4(buffer);
                    }
                }
            }
            //Normal
            if (m_CompressedMesh.m_Normals.m_NumItems > 0)
            {
                var normalData = m_CompressedMesh.m_Normals.UnpackFloats(2, 4 * 2);
                var signs = m_CompressedMesh.m_NormalSigns.UnpackInts();
                normals = new float[m_CompressedMesh.m_Normals.m_NumItems / 2 * 3];
                for (int i = 0; i < m_CompressedMesh.m_Normals.m_NumItems / 2; ++i)
                {
                    var x = normalData[i * 2 + 0];
                    var y = normalData[i * 2 + 1];
                    var zsqr = 1 - x * x - y * y;
                    float z;
                    if (zsqr >= 0f)
                        z = (float)Math.Sqrt(zsqr);
                    else
                    {
                        z = 0;
                        var normal = new Vector3(x, y, z);
                        normal.Normalize();
                        x = normal.X;
                        y = normal.Y;
                        z = normal.Z;
                    }
                    if (signs[i] == 0)
                        z = -z;
                    normals[i * 3] = x;
                    normals[i * 3 + 1] = y;
                    normals[i * 3 + 2] = z;
                }
            }
            //Tangent
            if (m_CompressedMesh.m_Tangents.m_NumItems > 0)
            {
                var tangentData = m_CompressedMesh.m_Tangents.UnpackFloats(2, 4 * 2);
                var signs = m_CompressedMesh.m_TangentSigns.UnpackInts();
                tangents = new float[m_CompressedMesh.m_Tangents.m_NumItems / 2 * 4];
                for (int i = 0; i < m_CompressedMesh.m_Tangents.m_NumItems / 2; ++i)
                {
                    var x = tangentData[i * 2 + 0];
                    var y = tangentData[i * 2 + 1];
                    var zsqr = 1 - x * x - y * y;
                    float z;
                    if (zsqr >= 0f)
                        z = (float)Math.Sqrt(zsqr);
                    else
                    {
                        z = 0;
                        var vector3f = new Vector3(x, y, z);
                        vector3f.Normalize();
                        x = vector3f.X;
                        y = vector3f.Y;
                        z = vector3f.Z;
                    }
                    if (signs[i * 2 + 0] == 0)
                        z = -z;
                    var w = signs[i * 2 + 1] > 0 ? 1.0f : -1.0f;
                    tangents[i * 4] = x;
                    tangents[i * 4 + 1] = y;
                    tangents[i * 4 + 2] = z;
                    tangents[i * 4 + 3] = w;
                }
            }
            //FloatColor
            if (version[0] >= 5)
            {
                if (m_CompressedMesh.m_FloatColors.m_NumItems > 0)
                {
                    colors = m_CompressedMesh.m_FloatColors.UnpackFloats(1, 4);
                }
            }
            //Skin
            if (m_CompressedMesh.m_Weights.m_NumItems > 0)
            {
                var weights = m_CompressedMesh.m_Weights.UnpackInts();
                var boneIndices = m_CompressedMesh.m_BoneIndices.UnpackInts();

                InitMSkin();

                int bonePos = 0;
                int boneIndexPos = 0;
                int j = 0;
                int sum = 0;

                for (int i = 0; i < m_CompressedMesh.m_Weights.m_NumItems; i++)
                {
                    //read bone index and weight.
                    skin[bonePos].weight[j] = weights[i] / 31.0f;
                    skin[bonePos].boneIndex[j] = boneIndices[boneIndexPos++];
                    j++;
                    sum += weights[i];

                    //the weights add up to one. fill the rest for this vertex with zero, and continue with next one.
                    if (sum >= 31)
                    {
                        for (; j < 4; j++)
                        {
                            skin[bonePos].weight[j] = 0;
                            skin[bonePos].boneIndex[j] = 0;
                        }
                        bonePos++;
                        j = 0;
                        sum = 0;
                    }
                    //we read three weights, but they don't add up to one. calculate the fourth one, and read
                    //missing bone index. continue with next vertex.
                    else if (j == 3)
                    {
                        skin[bonePos].weight[j] = (31 - sum) / 31.0f;
                        skin[bonePos].boneIndex[j] = boneIndices[boneIndexPos++];
                        bonePos++;
                        j = 0;
                        sum = 0;
                    }
                }
            }
            //IndexBuffer
            if (m_CompressedMesh.m_Triangles.m_NumItems > 0)
            {
                m_IndexBuffer = Array.ConvertAll(m_CompressedMesh.m_Triangles.UnpackInts(), x => (uint)x);
            }
            //Color
            if (m_CompressedMesh.m_Colors?.m_NumItems > 0)
            {
                m_CompressedMesh.m_Colors.m_NumItems *= 4;
                m_CompressedMesh.m_Colors.m_BitSize /= 4;
                var tempColors = m_CompressedMesh.m_Colors.UnpackInts();
                colors = new float[m_CompressedMesh.m_Colors.m_NumItems];
                for (int v = 0; v < m_CompressedMesh.m_Colors.m_NumItems; v++)
                {
                    colors[v] = tempColors[v] / 255f;
                }
            }
        }

        private void GetTriangles()
        {
            foreach (var m_SubMesh in m_SubMeshes)
            {
                var firstIndex = m_SubMesh.firstByte / 2;
                if (!m_Use16BitIndices)
                {
                    firstIndex /= 2;
                }
                var indexCount = m_SubMesh.indexCount;
                var topology = m_SubMesh.topology;
                if (topology == GfxPrimitiveType.Triangles)
                {
                    for (int i = 0; i < indexCount; i += 3)
                    {
                        indices.Add(m_IndexBuffer[firstIndex + i]);
                        indices.Add(m_IndexBuffer[firstIndex + i + 1]);
                        indices.Add(m_IndexBuffer[firstIndex + i + 2]);
                    }
                }
                else if (version[0] < 4 || topology == GfxPrimitiveType.TriangleStrip)
                {
                    // de-stripify :
                    uint triIndex = 0;
                    for (int i = 0; i < indexCount - 2; i++)
                    {
                        var a = m_IndexBuffer[firstIndex + i];
                        var b = m_IndexBuffer[firstIndex + i + 1];
                        var c = m_IndexBuffer[firstIndex + i + 2];

                        // skip degenerates
                        if (a == b || a == c || b == c)
                            continue;

                        // do the winding flip-flop of strips :
                        if ((i & 1) == 1)
                        {
                            indices.Add(b);
                            indices.Add(a);
                        }
                        else
                        {
                            indices.Add(a);
                            indices.Add(b);
                        }
                        indices.Add(c);
                        triIndex += 3;
                    }
                    //fix indexCount
                    m_SubMesh.indexCount = triIndex;
                }
                else if (topology == GfxPrimitiveType.Quads)
                {
                    for (int q = 0; q < indexCount; q += 4)
                    {
                        indices.Add(m_IndexBuffer[firstIndex + q]);
                        indices.Add(m_IndexBuffer[firstIndex + q + 1]);
                        indices.Add(m_IndexBuffer[firstIndex + q + 2]);
                        indices.Add(m_IndexBuffer[firstIndex + q]);
                        indices.Add(m_IndexBuffer[firstIndex + q + 2]);
                        indices.Add(m_IndexBuffer[firstIndex + q + 3]);
                    }
                    //fix indexCount
                    m_SubMesh.indexCount = indexCount / 2 * 3;
                }
                else
                {
                    m_SubMesh.indexCount = 0;
                }
            }
        }

        private void InitMSkin()
        {
            skin = new List<BoneWeights4>();
            for (int i = 0; i < vertexCount; i++)
            {
                skin.Add(new BoneWeights4());
            }
        }

        private void SetUV(int uv, float[] m_UV)
        {
            switch (uv)
            {
                case 0:
                    uv0 = m_UV;
                    break;
                case 1:
                    uv1 = m_UV;
                    break;
                case 2:
                    uv2 = m_UV;
                    break;
                case 3:
                    uv3 = m_UV;
                    break;
                case 4:
                    uv4 = m_UV;
                    break;
                case 5:
                    uv5 = m_UV;
                    break;
                case 6:
                    uv6 = m_UV;
                    break;
                case 7:
                    uv7 = m_UV;
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        public float[] GetUV(int uv)
        {
            switch (uv)
            {
                case 0:
                    return uv0;
                case 1:
                    return uv1;
                case 2:
                    return uv2;
                case 3:
                    return uv3;
                case 4:
                    return uv4;
                case 5:
                    return uv5;
                case 6:
                    return uv6;
                case 7:
                    return uv7;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }
    }
}
