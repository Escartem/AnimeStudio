using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio.Shaders
{
    internal sealed class HlslProgram
    {
        public readonly DxbcProgram Code;

        private readonly ShaderBindings bindings;
        private readonly HashSet<string> names = new(StringComparer.Ordinal);
        private readonly SortedDictionary<int, HlslResource> resources = new();
        private readonly SortedDictionary<int, HlslResource> uavs = new();
        private readonly SortedDictionary<int, (string Name, bool Compares)> samplers = new();
        private readonly SortedDictionary<int, HlslConstantBuffer> constantBuffers = new();
        private readonly Dictionary<DxbcSignatureElement, HlslElement> elements = new();
        private readonly HashSet<int> unnamedBuffers;

        private HlslProgram(DxbcProgram code, ShaderBindings bindings, HashSet<int> unnamedBuffers)
        {
            Code = code;
            this.bindings = bindings ?? new ShaderBindings();
            this.unnamedBuffers = unnamedBuffers;
            foreach (var word in ReservedNames)
                names.Add(word);
            DeclareResources();
            AddElements(code.Inputs);
            AddElements(code.Outputs);
            AddElements(code.PatchConstants);
        }

        private static readonly string[] ReservedNames =
        {
            "i", "o", "patch", "constants", "stream", "vert", "frag", "geom", "hull", "dom", "main", "icb", "point", "line", "triangle", "sample", "linear",
            "centroid", "texture", "sampler", "buffer", "matrix", "vector", "float", "int", "uint", "bool", "half", "double", "string", "in", "out", "inout",
            "Input", "Output", "PatchConstants", "abs", "min", "max", "dot", "mul", "lerp", "clamp", "pow", "exp", "log", "sin", "cos", "normalize", "length",
            "asfloat", "asint", "asuint", "ceil", "countbits", "ddx", "ddy", "exp2", "f16tof32", "f32tof16", "firstbithigh", "firstbitlow", "floor", "frac",
            "fwidth", "log2", "rcp", "reversebits", "round", "rsqrt", "saturate", "sqrt", "trunc", "sincos", "clip", "discard", "return", "if", "else",
            "for", "while", "do", "switch", "case", "default", "break", "continue", "struct", "cbuffer", "tbuffer", "static", "const", "extern", "uniform",
            "register", "packoffset", "row_major", "column_major", "precise", "shared", "groupshared", "typedef", "void", "true", "false", "this", "inline",
            "namespace", "interface", "class", "technique", "pass", "compile", "export", "snorm", "unorm", "unsigned", "dword", "noperspective",
            "nointerpolation", "lineadj", "triangleadj", "phase", "coverage", "primitiveID", "instanceID", "domainLocation", "controlPointID",
        };

        public static string Decompile(ReadOnlySpan<byte> data, ShaderBindings bindings)
        {
            var code = new DxbcProgram(data);
            var unnamed = new HashSet<int>();
            while (true)
            {
                try
                {
                    return new HlslProgram(code, bindings, unnamed).Write();
                }
                catch (UnnamedBufferException e) when (unnamed.Add(e.Register))
                {
                }
            }
        }

        private sealed class UnnamedBufferException : Exception
        {
            public int Register;
        }

        public string UniqueName(string name)
        {
            var clean = new StringBuilder();
            foreach (var c in name)
                clean.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
            if (clean.Length == 0 || char.IsAsciiDigit(clean[0]))
                clean.Insert(0, '_');
            var unique = clean.ToString();
            for (var i = 1; !names.Add(unique); i++)
                unique = $"{clean}_{i}";
            return unique;
        }

        private string Write()
        {
            var functions = new StringBuilder();
            switch (Code.Stage)
            {
                case DxbcStage.Vertex:
                    new HlslFunction(this, functions, Code.Instructions).WriteMain("Output vert(Input i" + SystemInputs() + ")");
                    break;
                case DxbcStage.Pixel:
                    if (Has(DxbcOpcode.DclGlobalFlags, x => (x.Control & 4) != 0))
                        functions.Append("[earlydepthstencil]\n");
                    new HlslFunction(this, functions, Code.Instructions).WriteMain("Output frag(Input i" + SystemInputs() + ")");
                    break;
                case DxbcStage.Geometry:
                    WriteGeometry(functions);
                    break;
                case DxbcStage.Domain:
                    WriteDomain(functions);
                    break;
                case DxbcStage.Hull:
                    WriteHull(functions);
                    break;
                default:
                    throw new NotSupportedException($"{Code.Stage} shaders aren't supported");
            }

            var sb = new StringBuilder();
            foreach (var buffer in constantBuffers.Values)
                buffer.Write(sb);
            foreach (var resource in resources.Values.Concat(uavs.Values))
                resource.Write(sb);
            foreach (var (register, (name, compares)) in samplers)
                sb.Append(compares ? "SamplerComparisonState " : "SamplerState ").Append(name).Append($" : register(s{register});\n");
            if (Code.ImmediateConstants != null)
                WriteImmediateConstants(sb);
            WriteStructure(sb, "Input", Code.Inputs);
            if (Code.Outputs.Count > 0 || Code.Stage != DxbcStage.Hull)
                WriteStructure(sb, "Output", Code.Outputs);
            if (Code.PatchConstants.Count > 0)
                WriteStructure(sb, "PatchConstants", Code.PatchConstants);
            if (sb.Length > 0)
                sb.Append('\n');
            return sb.Append(functions).ToString();
        }

        private DxbcInstruction Declaration(DxbcOpcode opcode) => Code.Declarations.Find(x => x.Opcode == opcode);
        private bool Has(DxbcOpcode opcode, Predicate<DxbcInstruction> test) => Code.Declarations.Exists(x => x.Opcode == opcode && test(x));

        private string SystemInputs()
        {
            var sb = new StringBuilder();
            foreach (var declaration in Code.Declarations.Where(x => x.Operands.Length > 0 && x.Opcode is >= DxbcOpcode.DclInput and <= DxbcOpcode.DclInputPsSiv))
            {
                if (SystemInput(declaration.Operands[0].Type) is { } input
                    && (Code.Stage == DxbcStage.Geometry || !Code.Inputs.Exists(x => x.Semantic.Equals(input.Semantic, StringComparison.OrdinalIgnoreCase))))
                    sb.Append($", {HlslExpression.NameOf(input.Type, input.Size)} {input.Name} : {input.Semantic}");
            }
            return sb.ToString();
        }

        public static (string Name, string Semantic, HlslType Type, int Size)? SystemInput(DxbcOperandType type) => type switch
        {
            DxbcOperandType.InputPrimitiveId => ("primitiveID", "SV_PrimitiveID", HlslType.Uint, 1),
            DxbcOperandType.InputCoverageMask => ("coverage", "SV_Coverage", HlslType.Uint, 1),
            DxbcOperandType.InputGsInstanceId => ("instanceID", "SV_GSInstanceID", HlslType.Uint, 1),
            DxbcOperandType.InputDomainPoint => ("domainLocation", "SV_DomainLocation", HlslType.Float, 3),
            DxbcOperandType.OutputControlPointId => ("controlPointID", "SV_OutputControlPointID", HlslType.Uint, 1),
            _ => null,
        };

        private void WriteGeometry(StringBuilder sb)
        {
            var (primitive, vertices) = (Declaration(DxbcOpcode.DclGsInputPrimitive).Control & 0x3F) switch
            {
                1 => ("point", 1),
                2 => ("line", 2),
                3 => ("triangle", 3),
                6 => ("lineadj", 4),
                7 => ("triangleadj", 6),
                var x => throw new NotSupportedException($"Geometry shaders for primitive {x} aren't supported"),
            };
            var stream = (Declaration(DxbcOpcode.DclGsOutputTopology)?.Control & 0x3F) switch
            {
                1 => "PointStream",
                3 => "LineStream",
                _ => "TriangleStream",
            };
            if (Code.Outputs.Exists(x => x.Stream > 0))
                throw new NotSupportedException("Geometry shaders with several streams aren't supported");
            if (Declaration(DxbcOpcode.DclGsInstanceCount) is { } instances)
                sb.Append($"[instance({instances.Data[0]})]\n");
            sb.Append($"[maxvertexcount({Declaration(DxbcOpcode.DclMaxOutputVertexCount).Data[0]})]\n");
            new HlslFunction(this, sb, Code.Instructions) { ReturnsOutput = false }.WriteMain($"void geom({primitive} Input i[{vertices}]{SystemInputs()}, inout {stream}<Output> stream)");
        }

        private static string DomainName(int domain) => domain switch { 1 => "isoline", 2 => "tri", _ => "quad" };

        private void WriteDomain(StringBuilder sb)
        {
            sb.Append($"[domain(\"{DomainName(Declaration(DxbcOpcode.DclTessDomain).Control & 3)}\")]\n");
            var points = Declaration(DxbcOpcode.DclInputControlPointCount)?.Control & 0x3F ?? 0;
            var domain = (Declaration(DxbcOpcode.DclTessDomain).Control & 3) == 2 ? "float3" : "float2";
            var constants = Code.PatchConstants.Count > 0 ? "PatchConstants constants, " : "";
            var inputs = SystemInputs().Replace(", float3 domainLocation : SV_DomainLocation", "");
            new HlslFunction(this, sb, Code.Instructions).WriteMain($"Output dom({constants}{domain} domainLocation : SV_DomainLocation{(points > 0 ? $", const OutputPatch<Input, {points}> i" : "")}{inputs})");
        }

        private void WriteHull(StringBuilder sb)
        {
            var starts = Enumerable.Range(0, Code.Instructions.Count)
                .Where(x => Code.Instructions[x].Opcode is DxbcOpcode.HsControlPointPhase or DxbcOpcode.HsForkPhase or DxbcOpcode.HsJoinPhase).ToList();
            var points = Declaration(DxbcOpcode.DclInputControlPointCount).Control & 0x3F;
            var outputPoints = Declaration(DxbcOpcode.DclOutputControlPointCount).Control & 0x3F;
            var patch = $"InputPatch<Input, {points}> i, const OutputPatch<Output, {outputPoints}> patch";
            var usesPatch = Code.Instructions.SelectMany(x => x.Operands).Any(x => x.Type == DxbcOperandType.OutputControlPoint);
            if (!usesPatch)
                patch = $"InputPatch<Input, {points}> i";

            sb.Append($"PatchConstants patchConstants({patch}, uint primitiveID : SV_PrimitiveID)\n{{\n    PatchConstants constants;\n");
            var main = new List<DxbcInstruction>();
            for (var i = 0; i < starts.Count; i++)
            {
                var end = i + 1 < starts.Count ? starts[i + 1] : Code.Instructions.Count;
                var body = Code.Instructions.GetRange(starts[i] + 1, end - starts[i] - 1);
                if (Code.Instructions[starts[i]].Opcode == DxbcOpcode.HsControlPointPhase)
                {
                    main = body;
                    continue;
                }
                var count = body.Find(x => x.Opcode is DxbcOpcode.DclHsForkPhaseInstanceCount or DxbcOpcode.DclHsJoinPhaseInstanceCount)?.Data[0];
                body.RemoveAll(x => x.Opcode is DxbcOpcode.DclHsForkPhaseInstanceCount or DxbcOpcode.DclHsJoinPhaseInstanceCount);
                new HlslFunction(this, sb, body) { ReturnsOutput = false, IsPatchPhase = true }.WritePhase(count);
            }
            sb.Append("    return constants;\n}\n\n");

            sb.Append($"[domain(\"{DomainName(Declaration(DxbcOpcode.DclTessDomain).Control & 3)}\")]\n");
            sb.Append($"[partitioning(\"{(Declaration(DxbcOpcode.DclTessPartitioning).Control & 7) switch { 1 => "integer", 2 => "pow2", 3 => "fractional_odd", _ => "fractional_even" }}\")]\n");
            sb.Append($"[outputtopology(\"{(Declaration(DxbcOpcode.DclTessOutputPrimitive).Control & 7) switch { 1 => "point", 2 => "line", 3 => "triangle_cw", _ => "triangle_ccw" }}\")]\n");
            sb.Append($"[outputcontrolpoints({outputPoints})]\n[patchconstantfunc(\"patchConstants\")]\n");
            if (Declaration(DxbcOpcode.DclHsMaxTessFactor) is { } factor)
                sb.Append($"[maxtessfactor({HlslLiteral.Format(factor.Data[0], HlslType.Float)})]\n");
            var signature = $"Output hull(InputPatch<Input, {points}> i, uint controlPointID : SV_OutputControlPointID, uint primitiveID : SV_PrimitiveID)";
            if (main.Count > 0)
            {
                new HlslFunction(this, sb, main).WriteMain(signature);
                return;
            }
            sb.Append($"{signature}\n{{\n    Output o;\n");
            foreach (var output in Code.Outputs)
            {
                var input = Code.Inputs.Find(x => x.Semantic.Equals(output.Semantic, StringComparison.OrdinalIgnoreCase) && x.Index == output.Index);
                if (input != null)
                    sb.Append($"    o.{elements[output].Name} = i[controlPointID].{elements[input].Name};\n");
            }
            sb.Append("    return o;\n}\n");
        }

        private void WriteImmediateConstants(StringBuilder sb)
        {
            var type = ImmediateType;
            var count = Code.ImmediateConstants.Length / 4;
            sb.Append($"static const {HlslExpression.NameOf(type, 4)} icb[{count}] =\n{{\n");
            for (var i = 0; i < count; i++)
                sb.Append($"    {HlslLiteral.Vector(type, Code.ImmediateConstants.AsSpan(i * 4, 4).ToArray())},\n");
            sb.Append("};\n");
        }

        // small integers aren't valid floats
        public HlslType ImmediateType => Array.TrueForAll(Code.ImmediateConstants, x => x == 0 || float.IsNormal(BitConverter.UInt32BitsToSingle(x))) ? HlslType.Float : HlslType.Uint;

        private void AddElements(List<DxbcSignatureElement> list)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in list)
            {
                // tessellation factors are arrays, one register for each value
                var isFactor = element.Semantic.Equals("SV_TessFactor", StringComparison.OrdinalIgnoreCase) || element.Semantic.Equals("SV_InsideTessFactor", StringComparison.OrdinalIgnoreCase);
                var name = FieldName(element.Semantic) + (isFactor || element.Index == 0 && !list.Exists(x => x.Semantic == element.Semantic && x.Index > 0) ? "" : element.Index);
                var arraySize = isFactor ? list.Count(x => x.Semantic == element.Semantic) : 0;
                if (!isFactor || element.Index == 0)
                {
                    while (!used.Add(name))
                        name += "_";
                }
                elements.Add(element, new HlslElement
                {
                    Name = name,
                    Type = element.ComponentType switch { 1 => HlslType.Uint, 2 => HlslType.Int, _ => HlslType.Float },
                    First = System.Numerics.BitOperations.TrailingZeroCount(element.Mask),
                    Size = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)element.Mask) - System.Numerics.BitOperations.TrailingZeroCount(element.Mask),
                    ArraySize = arraySize,
                    Element = element,
                });
            }
        }

        private static string FieldName(string semantic)
        {
            if (!semantic.StartsWith("SV_", StringComparison.OrdinalIgnoreCase))
            {
                var field = semantic.ToLowerInvariant();
                return ReservedNames.Contains(field) ? field + "_" : field;
            }
            var name = semantic.Substring(3);
            var known = Array.Find(SystemNames, x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
            return "sv" + (known ?? name);
        }

        private static readonly string[] SystemNames =
        {
            "Position", "Target", "VertexID", "InstanceID", "PrimitiveID", "IsFrontFace", "Depth", "Coverage", "ClipDistance", "CullDistance", "TessFactor",
            "InsideTessFactor", "RenderTargetArrayIndex", "ViewportArrayIndex", "SampleIndex", "DepthGreaterEqual", "DepthLessEqual", "StencilRef",
        };

        private void WriteStructure(StringBuilder sb, string name, List<DxbcSignatureElement> list)
        {
            sb.Append($"\nstruct {name}\n{{\n");
            foreach (var element in list)
            {
                var field = elements[element];
                if (field.ArraySize > 0 && element.Index > 0)
                    continue;
                // the primitive ID of a geometry shader is a parameter
                if (name == "Input" && Code.Stage == DxbcStage.Geometry && element.Register == -1)
                    continue;
                var modifier = name == "Input" && Code.Stage == DxbcStage.Pixel ? Interpolation(element) : "";
                sb.Append($"    {modifier}{HlslExpression.NameOf(field.Type, field.Size)} {field.Name}{(field.ArraySize > 0 ? $"[{field.ArraySize}]" : "")} : {element.Semantic}{(field.ArraySize > 0 || element.IsSystem && element.Index == 0 ? "" : element.Index)};\n");
            }
            sb.Append("};\n");
        }

        private string Interpolation(DxbcSignatureElement element)
        {
            var declaration = Code.Declarations.Find(x => x.Opcode is DxbcOpcode.DclInputPs or DxbcOpcode.DclInputPsSiv
                && x.Operands[0].Register == element.Register && (x.Operands[0].Mask & element.Mask) != 0);
            var isPosition = element.Semantic.Equals("SV_Position", StringComparison.OrdinalIgnoreCase);
            return (declaration?.Control & 0xF) switch
            {
                1 when element.ComponentType == 3 => "nointerpolation ",
                3 => "centroid ",
                4 when !isPosition => "noperspective ",
                5 => "noperspective centroid ",
                6 => "sample ",
                7 => "noperspective sample ",
                _ => "",
            };
        }

        public HlslElement ElementOf(DxbcSignatureElement element) => elements[element];

        public HlslElement FindElement(List<DxbcSignatureElement> list, int register, int component)
        {
            var element = list.Find(x => x.Register == register && (x.Mask & 1 << component) != 0)
                ?? throw new NotSupportedException($"Register {register} isn't in the signature");
            return elements[element];
        }

        public HlslElement FindElement(List<DxbcSignatureElement> list, string semantic)
        {
            var element = list.Find(x => x.Semantic.StartsWith(semantic, StringComparison.OrdinalIgnoreCase));
            return element == null ? null : elements[element];
        }

        private void DeclareResources()
        {
            foreach (var declaration in Code.Declarations)
            {
                if (declaration.Operands.Length == 0)
                    continue;
                var register = declaration.Operands[0].Register;
                switch (declaration.Opcode)
                {
                    case DxbcOpcode.DclConstantBuffer:
                        var buffer = bindings.ConstantBuffers.Find(x => x.Register == register);
                        var size = declaration.Operands[0].Indices[1].Offset;
                        constantBuffers[register] = new HlslConstantBuffer(this, register, size, buffer, unnamedBuffers.Contains(register));
                        break;
                    case DxbcOpcode.DclSampler:
                        samplers[register] = (null, (declaration.Control & 0xF) == 1);
                        break;
                    case DxbcOpcode.DclResource:
                    case DxbcOpcode.DclResourceRaw:
                    case DxbcOpcode.DclResourceStructured:
                        resources[register] = new HlslResource(declaration, 't', UniqueName(FindTexture(register) ?? $"t{register}"), Code.Instructions);
                        break;
                    case DxbcOpcode.DclUavTyped:
                    case DxbcOpcode.DclUavRaw:
                    case DxbcOpcode.DclUavStructured:
                        var name = bindings.Uavs.Find(x => x.Register == register).Name ?? bindings.Buffers.Find(x => x.Register == register).Name;
                        uavs[register] = new HlslResource(declaration, 'u', UniqueName(name ?? $"u{register}"), Code.Instructions);
                        break;
                }
            }
            foreach (var register in samplers.Keys.ToArray())
            {
                var texture = bindings.Textures.Find(x => x.Sampler == register && resources.ContainsKey(x.Register)).Name ?? bindings.Textures.Find(x => x.Sampler == register).Name;
                var name = bindings.InlineSamplers.Contains(register) ? $"sampler_inline{register}" : texture != null ? "sampler" + texture : $"s{register}";
                samplers[register] = (UniqueName(name), samplers[register].Compares);
            }
        }

        private string FindTexture(int register) => bindings.Textures.Find(x => x.Register == register).Name ?? bindings.Buffers.Find(x => x.Register == register).Name;

        public HlslResource Resource(DxbcOperand operand)
        {
            var list = operand.Type == DxbcOperandType.Uav ? uavs : resources;
            return list.TryGetValue(operand.Register, out var resource) ? resource : throw new NotSupportedException($"{operand.Type} {operand.Register} isn't declared");
        }

        public HlslExpression Sampler(DxbcOperand operand) => new HlslAccess(samplers[operand.Register].Name, HlslType.Float, 1, new[] { 0 });

        public HlslExpression Constant(int buffer, int register, HlslExpression relative, int[] components, bool isTypeOnly = false)
        {
            if (!constantBuffers.TryGetValue(buffer, out var constants))
                throw new NotSupportedException($"Constant buffer {buffer} isn't declared");
            return constants.Read(register, relative, components, isTypeOnly) ?? throw new UnnamedBufferException { Register = buffer };
        }
    }

    internal sealed class HlslElement
    {
        public string Name;
        public HlslType Type;
        public int First;
        public int Size;
        public int ArraySize;
        public DxbcSignatureElement Element;
    }

    internal sealed class HlslResource
    {
        public readonly string Name;
        public readonly DxbcDimension Dimension;
        public readonly HlslType Type = HlslType.Uint;
        public readonly int ElementSize = 4;
        public bool IsWritable => kind == 'u';

        private readonly int stride;

        private readonly char kind;
        private readonly int register;
        private readonly int samples;

        public HlslResource(DxbcInstruction declaration, char kind, string name, List<DxbcInstruction> code)
        {
            Name = name;
            this.kind = kind;
            register = declaration.Operands[0].Register;
            switch (declaration.Opcode)
            {
                case DxbcOpcode.DclResource:
                case DxbcOpcode.DclUavTyped:
                    Dimension = (DxbcDimension)(declaration.Control & 0x1F);
                    samples = declaration.Control >> 5 & 0x7F;
                    Type = (declaration.Data[0] & 0xF) switch { 3 => HlslType.Int, 4 => HlslType.Uint, _ => HlslType.Float };
                    if (kind == 'u' && Uses(IsAtomic))
                        ElementSize = 1;
                    break;
                case DxbcOpcode.DclResourceStructured:
                case DxbcOpcode.DclUavStructured:
                    Dimension = DxbcDimension.StructuredBuffer;
                    Type = kind != 'u' || !Uses(IsAtomic) ? HlslType.Float
                        : Uses(x => x is DxbcOpcode.AtomicIMax or DxbcOpcode.AtomicIMin or DxbcOpcode.ImmAtomicIMax or DxbcOpcode.ImmAtomicIMin) ? HlslType.Int : HlslType.Uint;
                    stride = (int)declaration.Data[0];
                    break;
                default:
                    Dimension = DxbcDimension.RawBuffer;
                    break;
            }

            bool Uses(Predicate<DxbcOpcode> test) => code.Exists(x => test(x.Opcode) && Array.Exists(x.Operands, o => o.Type == DxbcOperandType.Uav && o.Register == register));
        }

        private static bool IsAtomic(DxbcOpcode opcode) => opcode is >= DxbcOpcode.AtomicAnd and <= DxbcOpcode.AtomicUMin or >= DxbcOpcode.ImmAtomicIAdd and <= DxbcOpcode.ImmAtomicUMin;

        private bool IsVector => stride <= 16;

        public int CoordinateSize => Dimension switch
        {
            DxbcDimension.Texture2D or DxbcDimension.Texture2DMS or DxbcDimension.Texture1DArray => 2,
            DxbcDimension.Texture3D or DxbcDimension.TextureCube or DxbcDimension.Texture2DArray or DxbcDimension.Texture2DMSArray => 3,
            DxbcDimension.TextureCubeArray => 4,
            _ => 1,
        };

        public int OffsetSize => Dimension switch
        {
            DxbcDimension.Texture1D or DxbcDimension.Texture1DArray => 1,
            DxbcDimension.Texture3D => 3,
            _ => 2,
        };

        public int GradientSize => Dimension is DxbcDimension.TextureCube or DxbcDimension.TextureCubeArray ? 3 : OffsetSize;

        public HlslAccess Element(HlslExpression index, int[] components) => new(Name, Type, ElementSize, ElementSize == 1 ? new[] { 0 } : components, index) { IsMemory = IsWritable };

        public HlslExpression Field(HlslExpression index, HlslExpression offset, int[] components)
        {
            if (stride == 4)
                return new HlslAccess(Name, Type, 1, new[] { 0 }, index) { IsMemory = IsWritable };
            var first = offset is HlslLiteral literal ? (int)literal.Bits[0] / 4 : -1;
            if (IsVector && first >= 0)
                return new HlslAccess(Name, Type, stride / 4, Array.ConvertAll(components, x => x + first), index) { IsMemory = IsWritable };
            return HlslVector.Create(Array.ConvertAll(components, x => new HlslAccess(Name, Type, 1, new[] { 0 }, index, IsVector ? "" : ".data")
            {
                Inner = first >= 0 ? new HlslLiteral(HlslType.Int, (uint)(first + x)) : HlslConstantBuffer.Offset(HlslConstantBuffer.Divide(offset, 4), x),
                IsMemory = IsWritable,
            }));
        }

        public void Write(StringBuilder sb)
        {
            var prefix = IsWritable ? "RW" : "";
            var type = Dimension switch
            {
                DxbcDimension.RawBuffer => "ByteAddressBuffer",
                DxbcDimension.StructuredBuffer => $"StructuredBuffer<{(IsVector ? HlslExpression.NameOf(Type, stride / 4) : Name + "Element")}>",
                _ => $"{Dimension}<{HlslExpression.NameOf(Type, ElementSize)}{(Dimension is DxbcDimension.Texture2DMS or DxbcDimension.Texture2DMSArray && samples > 0 ? $", {samples}" : "")}>",
            };
            if (Dimension == DxbcDimension.StructuredBuffer && !IsVector)
                sb.Append($"struct {Name}Element\n{{\n    {HlslExpression.NameOf(Type)} data[{stride / 4}];\n}};\n");
            sb.Append($"{prefix}{type} {Name} : register({kind}{register});\n");
        }
    }
}
