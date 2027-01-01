using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AnimeStudio
{
    public delegate T ReadField<T>(ref FieldReader reader);

    // forward only, asking for a field skips the ones before it so fields added by a game or a newer unity don't matter
    public struct FieldReader
    {
        public const string Self = "";

        public ObjectReader Object { get; }
        public LayoutPlan Plan { get; }
        private readonly int node;
        private int cursor;

        internal FieldReader(ObjectReader reader, LayoutPlan plan, int node)
        {
            Object = reader;
            Plan = plan;
            this.node = node;
            cursor = 0;
        }

        public bool IsActive => Plan != null;

        private bool IsValue => Plan.Nodes[node].Kind != FieldKind.Struct;

        public bool Has(string name) => IndexOf(name) >= 0;

        // "int", "SInt16", "vector", "PPtr<Mesh>"...
        public string TypeOf(string name)
        {
            var index = IndexOf(name);
            return index < 0 ? null : Plan.Nodes[index].Type;
        }

        public int SizeOf(string name)
        {
            var index = IndexOf(name);
            return index < 0 ? -1 : Plan.Nodes[index].ValueSize;
        }

        public string ElementTypeOf(string name)
        {
            var index = IndexOf(name);
            return index < 0 || Plan.Nodes[index].Kind != FieldKind.Array ? null : Plan.Nodes[Plan.Nodes[index].Element].Type;
        }

        public int ElementSizeOf(string name)
        {
            var index = IndexOf(name);
            return index < 0 || Plan.Nodes[index].Kind != FieldKind.Array ? -1 : Plan.Nodes[Plan.Nodes[index].Element].FixedSize;
        }

        private int IndexOf(string name)
        {
            if (IsValue)
                return name == Self ? node : -1;
            foreach (var child in Plan.ChildrenOf(node))
                if (Plan.Nodes[child].Name == name)
                    return child;
            return -1;
        }

        private int Seek(string name)
        {
            if (IsValue)
            {
                if (name != Self || cursor > 0)
                    throw new LayoutException(name == Self ? "array element read twice" : $"field {name} asked of a {Plan.Nodes[node].Type} array element, use FieldReader.Self", Object);
                return node;
            }
            var children = Plan.ChildrenOf(node);
            for (int k = cursor; k < children.Length; k++)
            {
                if (Plan.Nodes[children[k]].Name != name)
                    continue;
                for (int s = cursor; s < k; s++)
                    Plan.Skip(Object, children[s]);
                cursor = k;
                return children[k];
            }
            for (int k = 0; k < cursor; k++)
                if (Plan.Nodes[children[k]].Name == name)
                    throw new LayoutException($"field {name} of {Plan.Nodes[node].Type} read after a field that comes after it", Object);
            throw new LayoutException($"{Plan.Nodes[node].Type} has no field {name}", Object);
        }

        private void Next(int index)
        {
            if (Plan.Nodes[index].Align)
                Object.AlignStream();
            cursor++;
        }

        private int SeekPrimitive(string name, int size)
        {
            var index = Seek(name);
            ref readonly var n = ref Plan.Nodes[index];
            if (n.Kind != FieldKind.Primitive || Plan.Size(index) != size)
                throw new LayoutException($"{n.Type} {n.Name} read as a {size} byte value", Object);
            return index;
        }

        public bool Bool(string name) { var i = SeekPrimitive(name, 1); var v = Object.ReadBoolean(); Next(i); return v; }
        public byte Byte(string name) { var i = SeekPrimitive(name, 1); var v = Object.ReadByte(); Next(i); return v; }
        public sbyte SByte(string name) { var i = SeekPrimitive(name, 1); var v = Object.ReadSByte(); Next(i); return v; }
        public short Int16(string name) { var i = SeekPrimitive(name, 2); var v = Object.ReadInt16(); Next(i); return v; }
        public ushort UInt16(string name) { var i = SeekPrimitive(name, 2); var v = Object.ReadUInt16(); Next(i); return v; }
        public int Int32(string name) { var i = SeekPrimitive(name, 4); var v = Object.ReadInt32(); Next(i); return v; }
        public uint UInt32(string name) { var i = SeekPrimitive(name, 4); var v = Object.ReadUInt32(); Next(i); return v; }
        public long Int64(string name) { var i = SeekPrimitive(name, 8); var v = Object.ReadInt64(); Next(i); return v; }
        public ulong UInt64(string name) { var i = SeekPrimitive(name, 8); var v = Object.ReadUInt64(); Next(i); return v; }
        public float Single(string name) { var i = SeekPrimitive(name, 4); var v = Object.ReadSingle(); Next(i); return v; }
        public double Double(string name) { var i = SeekPrimitive(name, 8); var v = Object.ReadDouble(); Next(i); return v; }

        // some games store smaller integers
        public long Integer(string name)
        {
            var index = Seek(name);
            var value = ReadInteger(index);
            Next(index);
            return value;
        }

        private long ReadInteger(int index)
        {
            ref readonly var n = ref Plan.Nodes[index];
            if (n.Kind != FieldKind.Primitive)
                throw new LayoutException($"{n.Type} {n.Name} read as an integer", Object);
            var unsigned = n.Type.StartsWith("U", StringComparison.Ordinal) || n.Type.StartsWith("unsigned", StringComparison.Ordinal);
            return Plan.Size(index) switch
            {
                1 => unsigned ? Object.ReadByte() : Object.ReadSByte(),
                2 => unsigned ? Object.ReadUInt16() : Object.ReadInt16(),
                4 => unsigned ? Object.ReadUInt32() : Object.ReadInt32(),
                8 => Object.ReadInt64(),
                var s => throw new LayoutException($"{n.Type} {n.Name} is a {s} byte value, not an integer", Object),
            };
        }

        private int SeekArray(string name)
        {
            var index = Seek(name);
            if (Plan.Nodes[index].Kind != FieldKind.Array)
                throw new LayoutException($"{Plan.Nodes[index].Type} {Plan.Nodes[index].Name} read as an array", Object);
            return index;
        }

        public string String(string name)
        {
            var index = SeekArray(name);
            var value = ReadString(index);
            Next(index);
            return value;
        }

        private string ReadString(int index)
        {
            var count = Plan.ReadCount(Object, index);
            if (Plan.Nodes[Plan.Nodes[index].Element].FixedSize != 1)
                throw new LayoutException($"{Plan.Nodes[index].Type} {Plan.Nodes[index].Name} read as a string", Object);
            Span<byte> small = count <= 256 ? stackalloc byte[count] : default;
            var bytes = count <= 256 ? small : new byte[count];
            Object.BaseStream.ReadExactly(bytes);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }

        public (long Offset, int Size) Blob(string name)
        {
            var index = SeekArray(name);
            if (Plan.Nodes[Plan.Nodes[index].Element].FixedSize != 1)
                throw new LayoutException($"{Plan.Nodes[index].Type} {Plan.Nodes[index].Name} read as bytes", Object);
            var count = Plan.ReadCount(Object, index);
            var offset = Object.BaseStream.Position;
            Object.Position += count;
            Next(index);
            return (offset, count);
        }

        public T[] Array<T>(string name) where T : unmanaged
        {
            var index = SeekArray(name);
            var value = ReadBulk<T>(index);
            Next(index);
            return value;
        }

        public byte[] Bytes(string name) => Array<byte>(name);

        private T[] ReadBulk<T>(int index) where T : unmanaged
        {
            var element = Plan.Nodes[index].Element;
            var size = Plan.Nodes[element].FixedSize;
            if (size != Unsafe.SizeOf<T>())
                throw new LayoutException($"{Plan.Nodes[index].Name}: {Plan.Nodes[element].Type} elements ({size} bytes) read as {typeof(T).Name} ({Unsafe.SizeOf<T>()} bytes)", Object);
            var count = Plan.ReadCount(Object, index);
            if ((long)count * size > Object.Remaining)
                throw new LayoutException($"{Plan.Nodes[index].Name}: {count} elements of {size} bytes with {Object.Remaining} bytes left", Object);
            var values = new T[count];
            var bytes = MemoryMarshal.AsBytes(values.AsSpan());
            Object.BaseStream.ReadExactly(bytes);
            if (Object.Endian == EndianType.BigEndian && size > 1)
                SwapElements(bytes, element);
            return values;
        }

        private void SwapElements(Span<byte> bytes, int element)
        {
            var sizes = new List<int>();
            PrimitiveSizes(element, sizes);
            var stride = Plan.Nodes[element].FixedSize;
            for (int offset = 0; offset < bytes.Length; offset += stride)
            {
                var at = offset;
                foreach (var s in sizes)
                {
                    bytes.Slice(at, s).Reverse();
                    at += s;
                }
            }
        }

        private void PrimitiveSizes(int index, List<int> sizes)
        {
            if (Plan.Nodes[index].Kind == FieldKind.Primitive)
                sizes.Add(Plan.Size(index));
            else
                foreach (var child in Plan.ChildrenOf(index))
                    PrimitiveSizes(child, sizes);
        }

        public int[] Integers(string name)
        {
            var index = SeekArray(name);
            var element = Plan.Nodes[index].Element;
            int[] values;
            if (Plan.Nodes[element].Kind == FieldKind.Primitive && Plan.Size(element) == 4)
            {
                values = ReadBulk<int>(index);
            }
            else
            {
                var count = Plan.ReadCount(Object, index);
                values = new int[count];
                for (int i = 0; i < count; i++)
                    values[i] = checked((int)ReadInteger(element));
            }
            Next(index);
            return values;
        }

        public string[] Strings(string name) => Array(name, static (ref FieldReader e) => e.String(Self));

        public T Struct<T>(string name, ReadField<T> read)
        {
            var index = Seek(name);
            var value = ReadScoped(index, read);
            Next(index);
            return value;
        }

        // mecanim's OffsetPtr, a struct with a single "data" field
        public T OffsetPtr<T>(string name, ReadField<T> read) => Struct(name, (ref FieldReader o) => o.Struct("data", read));

        public List<T> OffsetPtrList<T>(string name, ReadField<T> read) => List(name, (ref FieldReader o) => o.Struct("data", read));

        public void Skip(string name)
        {
            var index = Seek(name);
            Plan.Skip(Object, index);
            cursor++;
        }

        // for a field that isn't stored the way the layout says
        public ObjectReader Raw(string name)
        {
            Seek(name);
            cursor++;
            return Object;
        }

        private T ReadScoped<T>(int index, ReadField<T> read)
        {
            var scoped = new FieldReader(Object, Plan, index);
            var value = read(ref scoped);
            scoped.Finish();
            return value;
        }

        public T[] Array<T>(string name, ReadField<T> read)
        {
            var index = SeekArray(name);
            var count = Plan.ReadCount(Object, index);
            var element = Plan.Nodes[index].Element;
            var values = new T[count];
            for (int i = 0; i < count; i++)
                values[i] = ReadElement(element, read);
            Next(index);
            return values;
        }

        public List<T> List<T>(string name, ReadField<T> read)
        {
            var index = SeekArray(name);
            var count = Plan.ReadCount(Object, index);
            var element = Plan.Nodes[index].Element;
            var values = new List<T>(count);
            for (int i = 0; i < count; i++)
                values.Add(ReadElement(element, read));
            Next(index);
            return values;
        }

        private T ReadElement<T>(int element, ReadField<T> read)
        {
            var value = ReadScoped(element, read);
            // a struct pads itself, only pad what was read inside it
            if (Plan.Nodes[element].Kind == FieldKind.Struct && Plan.Nodes[element].Align)
                Object.AlignStream();
            return value;
        }

        // must be the last call on this struct
        public void Finish()
        {
            if (IsValue)
            {
                if (cursor == 0)
                    Plan.Skip(Object, node);
                cursor = 1;
                return;
            }
            var children = Plan.ChildrenOf(node);
            for (; cursor < children.Length; cursor++)
                Plan.Skip(Object, children[cursor]);
        }

        public Vector2 Vector2(string name) => Fixed(name, 8, static r => r.ReadVector2());

        // some versions store mecanim float3 as float4
        public Vector3 Vector3(string name)
        {
            var index = Seek(name);
            var size = Plan.Nodes[index].ValueSize;
            Vector3 value = size switch
            {
                12 => Object.ReadVector3(),
                16 => Object.ReadVector4(),
                _ => throw new LayoutException($"{Plan.Nodes[index].Type} {Plan.Nodes[index].Name} ({size} bytes) read as a Vector3", Object),
            };
            Next(index);
            return value;
        }

        public Vector4 Vector4(string name) => Fixed(name, 16, static r => r.ReadVector4());
        public Quaternion Quaternion(string name) => Fixed(name, 16, static r => r.ReadQuaternion());
        public Color Color(string name) => Fixed(name, 16, static r => r.ReadColor4());
        public Guid Guid(string name) => Fixed(name, 16, static r => new Guid(r.ReadBytes(16)));
        public Matrix4x4 Matrix(string name) => Fixed(name, 64, static r => r.ReadMatrix());

        private T Fixed<T>(string name, int size, Func<ObjectReader, T> read)
        {
            var index = Seek(name);
            if (Plan.Nodes[index].ValueSize != size)
                throw new LayoutException($"{Plan.Nodes[index].Type} {Plan.Nodes[index].Name} ({Plan.Nodes[index].ValueSize} bytes) read as a {typeof(T).Name} ({size} bytes)", Object);
            var value = read(Object);
            Next(index);
            return value;
        }

        // the path id takes 4 bytes in old files and 8 since
        public PPtr<T> PPtr<T>(string name) where T : AnimeStudio.Object
        {
            var index = Seek(name);
            var value = ReadPPtr<T>(index);
            Next(index);
            return value;
        }

        public PPtr<T> PPtrFields<T>() where T : AnimeStudio.Object
        {
            var fileID = Int32("m_FileID");
            var pathID = Integer("m_PathID");
            return new PPtr<T>(fileID, pathID, Object.assetsFile);
        }

        private PPtr<T> ReadPPtr<T>(int index) where T : AnimeStudio.Object
        {
            switch (Plan.Nodes[index].ValueSize)
            {
                case 12:
                    return new PPtr<T>(Object.ReadInt32(), Object.ReadInt64(), Object.assetsFile);
                case 8:
                    return new PPtr<T>(Object.ReadInt32(), Object.ReadInt32(), Object.assetsFile);
                default:
                    var scoped = new FieldReader(Object, Plan, index);
                    var value = scoped.PPtrFields<T>();
                    scoped.Finish();
                    return value;
            }
        }

        public PackedPPtrs<T> PackedPPtrs<T>(string name) where T : AnimeStudio.Object
        {
            var index = SeekArray(name);
            var count = Plan.ReadCount(Object, index);
            var element = Plan.Nodes[index].Element;
            var values = new PackedPPtrs<T>(Object.assetsFile, count);
            for (int i = 0; i < count; i++)
            {
                values.Set(i, Plan.Nodes[element].ValueSize == 12 ? new FileRef(Object.ReadInt32(), Object.ReadInt64()) : FileRef.Of(ReadPPtr<T>(element)));
                if (Plan.Nodes[element].Align)
                    Object.AlignStream();
            }
            Next(index);
            values.Seal();
            return values;
        }

        public List<PPtr<T>> PPtrList<T>(string name) where T : AnimeStudio.Object
        {
            var index = SeekArray(name);
            var count = Plan.ReadCount(Object, index);
            var element = Plan.Nodes[index].Element;
            var values = new List<PPtr<T>>(count);
            for (int i = 0; i < count; i++)
            {
                values.Add(ReadPPtr<T>(element));
                if (Plan.Nodes[element].Align)
                    Object.AlignStream();
            }
            Next(index);
            return values;
        }
    }
}
