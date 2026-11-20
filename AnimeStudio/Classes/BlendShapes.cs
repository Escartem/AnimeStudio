using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio
{
    public struct BlendShapeVertex
    {
        public Vector3 vertex;
        public Vector3 normal;
        public Vector3 tangent;
        public uint index;
    }

    public struct BlendShapeAdditionalVertex
    {
        public Vector3 additionalNormal;
    }

    public class MeshBlendShape
    {
        public string name;
        public uint firstVertex;
        public uint vertexCount;
        public bool hasNormals;
        public bool hasTangents;
        public bool hasAdditionalNormals;

        public MeshBlendShape(ref FieldReader f)
        {
            if (f.Has("name"))
                name = f.String("name");
            firstVertex = f.UInt32("firstVertex");
            vertexCount = f.UInt32("vertexCount");
            hasNormals = f.Bool("hasNormals");
            hasTangents = f.Bool("hasTangents");
            if (f.Has("hasAdditionalNormals"))
                hasAdditionalNormals = f.Bool("hasAdditionalNormals");
        }
    }

    public class MeshBlendShapeChannel
    {
        public string name;
        public uint nameHash;
        public int frameIndex;
        public int frameCount;

        public MeshBlendShapeChannel() { }

        public MeshBlendShapeChannel(ref FieldReader f)
        {
            name = f.String("name");
            nameHash = f.UInt32("nameHash");
            frameIndex = f.Int32("frameIndex");
            frameCount = f.Int32("frameCount");
        }
    }

    public class BlendShapeData
    {
        public List<BlendShapeVertex> vertices;
        public List<MeshBlendShape> shapes;
        public List<MeshBlendShapeChannel> channels;
        public float[] fullWeights;
        public List<BlendShapeAdditionalVertex> additionalVertices;

        public BlendShapeData(ref FieldReader f)
        {
            vertices = f.Array<BlendShapeVertex>("vertices").ToList();
            shapes = f.List("shapes", static (ref FieldReader e) => new MeshBlendShape(ref e));
            channels = f.List("channels", static (ref FieldReader e) => new MeshBlendShapeChannel(ref e));
            fullWeights = f.Array<float>("fullWeights");
            if (f.Has("additionalVertices"))
                additionalVertices = f.Array<BlendShapeAdditionalVertex>("additionalVertices").ToList();
            if (f.Has("m_VarintVertices"))
                UnpackVertices(f.Bytes("m_VarintVertices"));
        }

        // 4.1 and 4.2 have one frame per shape and no channels
        public BlendShapeData(List<MeshBlendShape> shapes, List<BlendShapeVertex> vertices)
        {
            this.shapes = shapes;
            this.vertices = vertices;
            channels = shapes.Select((x, i) => new MeshBlendShapeChannel { name = x.name, frameIndex = i, frameCount = 1 }).ToList();
            fullWeights = Enumerable.Repeat(100f, shapes.Count).ToArray();
        }

        // Love and Deepspace, index with 3 flags for the vectors that follow, the others are zero
        private void UnpackVertices(byte[] data)
        {
            for (int offset = 0; offset + 4 <= data.Length;)
            {
                var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
                offset += 4;
                var flags = value >> 0x1D;
                if (data.Length - offset < 12 * System.Numerics.BitOperations.PopCount(flags))
                    break;
                vertices.Add(new BlendShapeVertex
                {
                    index = value & 0x0FFFFFFF,
                    vertex = (flags & 4) != 0 ? ReadVector3(data, ref offset) : Vector3.Zero,
                    normal = (flags & 2) != 0 ? ReadVector3(data, ref offset) : Vector3.Zero,
                    tangent = (flags & 1) != 0 ? ReadVector3(data, ref offset) : Vector3.Zero,
                });
            }

            if (vertices.Count == 0)
                return;
            // firstVertex is an offset in the data
            var stride = (uint)(data.Length / vertices.Count);
            foreach (var shape in shapes)
                shape.firstVertex /= stride;
        }

        private static Vector3 ReadVector3(byte[] data, ref int offset)
        {
            var span = data.AsSpan(offset, 12);
            offset += 12;
            return new Vector3(BinaryPrimitives.ReadSingleLittleEndian(span), BinaryPrimitives.ReadSingleLittleEndian(span[4..]), BinaryPrimitives.ReadSingleLittleEndian(span[8..]));
        }
    }
}
