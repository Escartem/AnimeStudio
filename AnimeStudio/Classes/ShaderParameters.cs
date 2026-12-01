using System.Collections.Generic;

namespace AnimeStudio
{
    internal static class ShaderBinding
    {
        // a plain number before 6000.6
        public static int Slot(ref FieldReader f, string number, string binding) =>
            f.Has(number) ? f.Int32(number) : f.Struct(binding, static (ref FieldReader e) => (int)e.UInt32("m_Slot"));
    }

    public class StructParameter
    {
        public int m_NameIndex;
        public int m_Index;
        public int m_ArraySize;
        public int m_StructSize;
        public List<VectorParameter> m_VectorParams;
        public List<MatrixParameter> m_MatrixParams;

        public StructParameter(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_Index = f.Int32(f.Has("m_Index") ? "m_Index" : "m_OffsetInConstantBuffer");
            m_ArraySize = f.Int32("m_ArraySize");
            m_StructSize = f.Int32("m_StructSize");
            m_VectorParams = f.List("m_VectorMembers", static (ref FieldReader e) => new VectorParameter(ref e));
            m_MatrixParams = f.List("m_MatrixMembers", static (ref FieldReader e) => new MatrixParameter(ref e));
        }
    }

    public class SamplerParameter
    {
        public uint sampler;
        public int bindPoint;

        public SamplerParameter(ref FieldReader f)
        {
            sampler = f.UInt32("sampler");
            bindPoint = ShaderBinding.Slot(ref f, "bindPoint", "m_Binding");
        }
    }

    public class DescriptorSetParam
    {
        public int m_NameIndex;
        public int m_SetId;
        public int m_MaxBindingIndex;
        public List<SetBinding> m_SetBindings;

        public DescriptorSetParam(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_SetId = f.Int32("m_SetId");
            m_MaxBindingIndex = f.Int32("m_MaxBindingIndex");
            m_SetBindings = f.List("m_Bindings", static (ref FieldReader e) => new SetBinding(ref e));
        }
    }

    public class SetBinding
    {
        public int m_NameIndex;
        public int m_BindingIndex;
        public int m_DescriptorType;
        public uint m_PackedBinding;
        public uint m_PackedInfo;

        public SetBinding(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_BindingIndex = f.Int32("m_BindingIndex");
            m_DescriptorType = f.Int32("m_DescriptorType");
            m_PackedBinding = f.UInt32("m_PackedBinding");
            m_PackedInfo = f.UInt32("m_PackedInfo");
        }
    }

    public class VectorParameter
    {
        public int m_NameIndex;
        public int m_Index;
        public int m_ArraySize;
        public sbyte m_Type;
        public sbyte m_Dim;

        public VectorParameter(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_Index = f.Int32(f.Has("m_Index") ? "m_Index" : "m_OffsetInConstantBuffer");
            m_ArraySize = f.Int32("m_ArraySize");
            m_Type = f.SByte("m_Type");
            m_Dim = f.SByte("m_Dim");
        }
    }

    public class MatrixParameter
    {
        public int m_NameIndex;
        public int m_Index;
        public int m_ArraySize;
        public sbyte m_Type;
        public sbyte m_RowCount;

        public MatrixParameter(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_Index = f.Int32(f.Has("m_Index") ? "m_Index" : "m_OffsetInConstantBuffer");
            m_ArraySize = f.Int32("m_ArraySize");
            m_Type = f.SByte("m_Type");
            m_RowCount = f.SByte("m_RowCount");
        }
    }

    public class TextureParameter
    {
        public int m_NameIndex;
        public int m_Index;
        public int m_SamplerIndex;
        public int m_SamplerSpace;
        public sbyte m_Dim;

        public TextureParameter(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_Index = ShaderBinding.Slot(ref f, "m_Index", "m_Binding");
            m_SamplerIndex = ShaderBinding.Slot(ref f, "m_SamplerIndex", "m_SamplerBinding");
            if (f.Has("m_SamplerSpace"))
                m_SamplerSpace = f.Int32("m_SamplerSpace");
            m_Dim = f.SByte("m_Dim");
        }
    }

    public class BufferBinding
    {
        public int m_NameIndex;
        public int m_Index;
        public int m_ArraySize;

        public BufferBinding(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_Index = ShaderBinding.Slot(ref f, "m_Index", "m_Binding");
            if (f.Has("m_ArraySize"))
                m_ArraySize = f.Int32("m_ArraySize");
        }
    }

    public class ConstantBuffer
    {
        public int m_NameIndex;
        public List<MatrixParameter> m_MatrixParams;
        public List<VectorParameter> m_VectorParams;
        public List<StructParameter> m_StructParams;
        public int m_Size;
        public bool m_IsPartialCB;

        public ConstantBuffer(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_MatrixParams = f.List("m_MatrixParams", static (ref FieldReader e) => new MatrixParameter(ref e));
            m_VectorParams = f.List("m_VectorParams", static (ref FieldReader e) => new VectorParameter(ref e));
            if (f.Has("m_StructParams"))
                m_StructParams = f.List("m_StructParams", static (ref FieldReader e) => new StructParameter(ref e));
            m_Size = f.Int32("m_Size");
            if (f.Has("m_IsPartialCB"))
                m_IsPartialCB = f.Bool("m_IsPartialCB");
        }
    }

    public class UAVParameter
    {
        public int m_NameIndex;
        public int m_Index;
        public int m_OriginalIndex;

        public UAVParameter(ref FieldReader f)
        {
            m_NameIndex = f.Int32("m_NameIndex");
            m_Index = ShaderBinding.Slot(ref f, "m_Index", "m_Binding");
            m_OriginalIndex = ShaderBinding.Slot(ref f, "m_OriginalIndex", "m_OriginalBinding");
        }
    }

    public class SerializedProgramParameters
    {
        public List<VectorParameter> m_VectorParams;
        public List<MatrixParameter> m_MatrixParams;
        public List<TextureParameter> m_TextureParams;
        public List<BufferBinding> m_BufferParams;
        public List<ConstantBuffer> m_ConstantBuffers;
        public List<BufferBinding> m_ConstantBufferBindings;
        public List<UAVParameter> m_UAVParams;
        public List<SamplerParameter> m_Samplers;
        public List<DescriptorSetParam> m_DescriptorSetParams;

        public SerializedProgramParameters(ref FieldReader f)
        {
            m_VectorParams = f.List("m_VectorParams", static (ref FieldReader e) => new VectorParameter(ref e));
            m_MatrixParams = f.List("m_MatrixParams", static (ref FieldReader e) => new MatrixParameter(ref e));
            m_TextureParams = f.List("m_TextureParams", static (ref FieldReader e) => new TextureParameter(ref e));
            m_BufferParams = f.List("m_BufferParams", static (ref FieldReader e) => new BufferBinding(ref e));
            m_ConstantBuffers = f.List("m_ConstantBuffers", static (ref FieldReader e) => new ConstantBuffer(ref e));
            m_ConstantBufferBindings = f.List("m_ConstantBufferBindings", static (ref FieldReader e) => new BufferBinding(ref e));
            m_UAVParams = f.List("m_UAVParams", static (ref FieldReader e) => new UAVParameter(ref e));
            if (f.Has("m_Samplers"))
                m_Samplers = f.List("m_Samplers", static (ref FieldReader e) => new SamplerParameter(ref e));
            if (f.Has("m_DescriptorSetParams"))
                m_DescriptorSetParams = f.List("m_DescriptorSetParams", static (ref FieldReader e) => new DescriptorSetParam(ref e));
        }
    }
}
