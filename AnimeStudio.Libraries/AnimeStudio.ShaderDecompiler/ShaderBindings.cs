using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.Shaders
{
    internal enum ShaderVariableType
    {
        Float, Int, Bool, Half, Short, UInt
    }

    internal sealed record ShaderVariable
    {
        public string Name;
        public ShaderVariableType Type;
        public int Size;
        public int Columns;
        public int ArraySize;
        public int Offset;

        public int Registers => Math.Max(Columns, 1) * Math.Max(ArraySize, 1);
    }

    internal sealed class ShaderStructure
    {
        public string Name;
        public int Offset;
        public int ArraySize;
        public int Size;
        public List<ShaderVariable> Members = new();
    }

    internal sealed class ShaderConstantBuffer
    {
        public string Name;
        public int Register = -1;
        public int Size;
        public List<ShaderVariable> Variables = new();
        public List<ShaderStructure> Structures = new();
    }

    internal sealed class ShaderBindings
    {
        public readonly List<ShaderConstantBuffer> ConstantBuffers = new();
        public readonly List<(string Name, int Register, int Sampler)> Textures = new();
        public readonly List<(string Name, int Register)> Buffers = new();
        public readonly List<(string Name, int Register)> Uavs = new();
        public readonly List<int> InlineSamplers = new();

        private readonly List<(string Name, int Register)> registers = new();

        public void Read(EndianBinaryReader reader, int version)
        {
            if (version >= ShaderSubProgram.Unity60006)
            {
                ReadUnity60006(reader);
                return;
            }
            var hasStructures = version >= 201708220;
            var buffers = reader.ReadInt32();
            for (var i = 0; i < buffers; i++)
            {
                var buffer = AddBuffer(reader.ReadAlignedString());
                buffer.Size = reader.ReadInt32();
                ReadVariables(reader, buffer.Variables);
                if (!hasStructures)
                    continue;
                var structures = reader.ReadInt32();
                for (var j = 0; j < structures; j++)
                {
                    var structure = new ShaderStructure { Name = reader.ReadAlignedString(), Offset = reader.ReadInt32(), ArraySize = reader.ReadInt32(), Size = reader.ReadInt32() };
                    ReadVariables(reader, structure.Members);
                    buffer.Structures.Add(structure);
                }
            }

            var bindings = reader.ReadInt32();
            for (var i = 0; i < bindings; i++)
            {
                var name = reader.ReadAlignedString();
                var type = reader.ReadInt32();
                var register = reader.ReadInt32();
                var value = reader.ReadInt32();
                switch (type)
                {
                    case 0:
                        if (hasStructures)
                            reader.ReadInt32();
                        // the dimension is in the same value before 2018.2
                        Textures.Add((name, register, version >= 201802150 ? value : value >> 8 == 0xFFFFFF ? -1 : value >> 8));
                        break;
                    case 1:
                        registers.Add((name, register));
                        break;
                    case 2:
                        Buffers.Add((name, register));
                        break;
                    case 3:
                        Uavs.Add((name, register));
                        break;
                    case 4:
                        InlineSamplers.Add(register);
                        break;
                    default:
                        throw new NotSupportedException($"Unknown shader binding {type}");
                }
            }
        }

        private static void ReadVariables(EndianBinaryReader reader, List<ShaderVariable> variables)
        {
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadAlignedString();
                var type = (ShaderVariableType)reader.ReadInt32();
                var rows = reader.ReadInt32();
                var columns = reader.ReadInt32();
                var isMatrix = reader.ReadInt32() != 0;
                variables.Add(new ShaderVariable
                {
                    Name = name,
                    Type = type,
                    Size = isMatrix ? rows : columns,
                    Columns = isMatrix ? columns : 0,
                    ArraySize = reader.ReadInt32(),
                    Offset = reader.ReadInt32(),
                });
            }
        }

        // one list for each kind instead of a type in each entry
        private void ReadUnity60006(EndianBinaryReader reader)
        {
            var buffers = reader.ReadInt32();
            for (var i = 0; i < buffers; i++)
            {
                var buffer = AddBuffer(reader.ReadAlignedString());
                buffer.Size = reader.ReadInt32();
                ReadValues(buffer.Variables, false);
                ReadValues(buffer.Variables, true);
                var structures = reader.ReadInt32();
                for (var j = 0; j < structures; j++)
                {
                    var structure = new ShaderStructure { Name = reader.ReadAlignedString(), Offset = reader.ReadInt32(), ArraySize = reader.ReadInt32(), Size = reader.ReadInt32() };
                    ReadValues(structure.Members, false);
                    ReadValues(structure.Members, true);
                    buffer.Structures.Add(structure);
                }
            }

            var textures = reader.ReadInt32();
            for (var i = 0; i < textures; i++)
            {
                var name = reader.ReadAlignedString();
                reader.ReadInt32();
                var register = reader.ReadInt32();
                reader.ReadInt32();
                Textures.Add((name, register, reader.ReadInt32()));
                reader.ReadInt32();
            }
            ReadRegisters(Buffers);
            ReadRegisters(registers);

            void ReadValues(List<ShaderVariable> variables, bool isMatrix)
            {
                var count = reader.ReadInt32();
                for (var i = 0; i < count; i++)
                {
                    var name = reader.ReadAlignedString();
                    var size = reader.ReadInt16();
                    var type = (ShaderVariableType)reader.ReadInt16();
                    var arraySize = reader.ReadInt32();
                    variables.Add(new ShaderVariable { Name = name, Type = type, Size = size, Columns = isMatrix ? size : 0, ArraySize = arraySize, Offset = reader.ReadInt32() });
                }
            }

            void ReadRegisters(List<(string, int)> list)
            {
                var count = reader.ReadInt32();
                for (var i = 0; i < count; i++)
                {
                    var name = reader.ReadAlignedString();
                    reader.ReadInt32();
                    list.Add((name, reader.ReadInt32()));
                }
            }
        }

        public void Add(SerializedProgramParameters parameters, Func<int, string> nameOf)
        {
            if (parameters != null)
                Add(parameters.m_ConstantBuffers, parameters.m_ConstantBufferBindings, parameters.m_TextureParams, parameters.m_BufferParams, parameters.m_UAVParams, parameters.m_Samplers, nameOf);
        }

        public void Add(List<ConstantBuffer> constantBuffers, List<BufferBinding> constantBufferBindings, List<TextureParameter> textures,
            List<BufferBinding> buffers, List<UAVParameter> uavs, List<SamplerParameter> samplers, Func<int, string> nameOf)
        {
            foreach (var parameter in constantBuffers)
            {
                var buffer = AddBuffer(nameOf(parameter.m_NameIndex));
                buffer.Size = Math.Max(buffer.Size, parameter.m_Size);
                AddVariables(buffer.Variables, parameter.m_VectorParams, parameter.m_MatrixParams);
                foreach (var structure in parameter.m_StructParams ?? new List<StructParameter>())
                {
                    var added = new ShaderStructure { Name = nameOf(structure.m_NameIndex), Offset = structure.m_Index, ArraySize = structure.m_ArraySize, Size = structure.m_StructSize };
                    AddVariables(added.Members, structure.m_VectorParams, structure.m_MatrixParams);
                    buffer.Structures.Add(added);
                }
            }
            registers.AddRange(constantBufferBindings.Select(x => (nameOf(x.m_NameIndex), x.m_Index)));
            Textures.AddRange(textures.Select(x => (nameOf(x.m_NameIndex), x.m_Index, x.m_SamplerIndex)));
            Buffers.AddRange(buffers.Select(x => (nameOf(x.m_NameIndex), x.m_Index)));
            Uavs.AddRange(uavs.Select(x => (nameOf(x.m_NameIndex), x.m_Index)));
            if (samplers != null)
                InlineSamplers.AddRange(samplers.Select(x => x.bindPoint));

            void AddVariables(List<ShaderVariable> list, List<VectorParameter> vectors, List<MatrixParameter> matrices)
            {
                list.AddRange(vectors.Select(x => new ShaderVariable { Name = nameOf(x.m_NameIndex), Type = (ShaderVariableType)x.m_Type, Size = x.m_Dim, ArraySize = x.m_ArraySize, Offset = x.m_Index }));
                list.AddRange(matrices.Select(x => new ShaderVariable { Name = nameOf(x.m_NameIndex), Type = (ShaderVariableType)x.m_Type, Size = x.m_RowCount, Columns = x.m_RowCount, ArraySize = x.m_ArraySize, Offset = x.m_Index }));
            }
        }

        // the same buffer comes in several parts when variants share some of it
        private ShaderConstantBuffer AddBuffer(string name)
        {
            var buffer = ConstantBuffers.Find(x => x.Name == name);
            if (buffer == null)
                ConstantBuffers.Add(buffer = new ShaderConstantBuffer { Name = name });
            return buffer;
        }

        public void Resolve()
        {
            foreach (var (name, register) in registers)
            {
                var buffer = ConstantBuffers.Find(x => x.Name == name);
                if (buffer == null)
                    ConstantBuffers.Add(buffer = new ShaderConstantBuffer { Name = name });
                buffer.Register = register;
            }
        }

        public int ComputeHash()
        {
            var hash = new HashCode();
            foreach (var buffer in ConstantBuffers)
            {
                hash.Add((buffer.Name, buffer.Register, buffer.Size));
                foreach (var variable in buffer.Variables)
                    hash.Add(variable);
                foreach (var structure in buffer.Structures)
                {
                    hash.Add((structure.Name, structure.Offset, structure.ArraySize, structure.Size, structure.Members.Count));
                    foreach (var member in structure.Members)
                        hash.Add(member);
                }
            }
            hash.Add((Textures.Count, Buffers.Count, Uavs.Count));
            foreach (var texture in Textures)
                hash.Add(texture);
            foreach (var buffer in Buffers)
                hash.Add(buffer);
            foreach (var uav in Uavs)
                hash.Add(uav);
            foreach (var sampler in InlineSamplers)
                hash.Add(sampler);
            return hash.ToHashCode();
        }
    }
}
