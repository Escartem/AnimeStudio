using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.Shaders
{
    internal sealed partial class HlslFunction
    {
        private static readonly string[] Channels = { "Red", "Green", "Blue", "Alpha" };

        private HlslExpression EvaluateResource(DxbcInstruction instruction, int[] positions, List<Statement> body)
        {
            var operands = instruction.Operands;
            HlslExpression Value(int i, HlslType type) => ReadExact(instruction, i, type);
            int[] Swizzle(int i) => Array.ConvertAll(positions, x => (int)operands[i].Swizzle[x]);

            switch (instruction.Opcode)
            {
                case DxbcOpcode.Sample:
                    return Texture(2, "Sample", program.Sampler(operands[3]), Value(1, HlslType.Float));
                case DxbcOpcode.SampleB:
                    return Texture(2, "SampleBias", program.Sampler(operands[3]), Value(1, HlslType.Float), Value(4, HlslType.Float));
                case DxbcOpcode.SampleL:
                    return Texture(2, "SampleLevel", program.Sampler(operands[3]), Value(1, HlslType.Float), Value(4, HlslType.Float));
                case DxbcOpcode.SampleD:
                    return Texture(2, "SampleGrad", program.Sampler(operands[3]), Value(1, HlslType.Float), Value(4, HlslType.Float), Value(5, HlslType.Float));
                case DxbcOpcode.SampleC:
                case DxbcOpcode.SampleCLz:
                    return Texture(2, instruction.Opcode == DxbcOpcode.SampleC ? "SampleCmp" : "SampleCmpLevelZero", program.Sampler(operands[3]), Value(1, HlslType.Float), Value(4, HlslType.Float));
                case DxbcOpcode.Gather4:
                    return Texture(2, "Gather" + Channels[operands[3].Swizzle[0]], program.Sampler(operands[3]), Value(1, HlslType.Float));
                case DxbcOpcode.Gather4C:
                    return Texture(2, "GatherCmp", program.Sampler(operands[3]), Value(1, HlslType.Float), Value(4, HlslType.Float));
                case DxbcOpcode.Gather4Po:
                    return Texture(3, "Gather" + Channels[operands[4].Swizzle[0]], program.Sampler(operands[4]), Value(1, HlslType.Float), Value(2, HlslType.Int));
                case DxbcOpcode.Gather4PoC:
                    return Texture(3, "GatherCmp", program.Sampler(operands[4]), Value(1, HlslType.Float), Value(5, HlslType.Float), Value(2, HlslType.Int));
                case DxbcOpcode.Ld:
                    return program.Resource(operands[2]).Dimension == DxbcDimension.Buffer
                        ? program.Resource(operands[2]).Element(Value(1, HlslType.Int), Swizzle(2))
                        : Texture(2, "Load", Value(1, HlslType.Int));
                case DxbcOpcode.LdMs:
                    return Texture(2, "Load", Value(1, HlslType.Int), Value(3, HlslType.Int));
                case DxbcOpcode.LdUavTyped:
                    return program.Resource(operands[2]).Element(Value(1, HlslType.Int), Swizzle(2));
                case DxbcOpcode.LdRaw:
                    return LoadBytes(program.Resource(operands[2]), Value(1, HlslType.Uint), Swizzle(2));
                case DxbcOpcode.LdStructured:
                    return program.Resource(operands[3]).Field(Value(1, HlslType.Int), Value(2, HlslType.Int), Swizzle(3));
                case DxbcOpcode.Lod:
                    return HlslVector.Create(Array.ConvertAll(Swizzle(2), x => x > 1 ? HlslExpression.Zero(HlslType.Float)
                        : new HlslCall($"{program.Resource(operands[2]).Name}.CalculateLevelOfDetail{(x == 1 ? "Unclamped" : "")}", HlslType.Float, 1, program.Sampler(operands[3]), Value(1, HlslType.Float))));
                case DxbcOpcode.ResInfo:
                    return Dimensions(program.Resource(operands[2]), Value(1, HlslType.Uint), instruction.Control & 3, Swizzle(2));
                case DxbcOpcode.BufInfo:
                    var buffer = program.Resource(operands[1]);
                    var length = NewVariable(HlslType.Uint, buffer.Dimension == DxbcDimension.StructuredBuffer ? 2 : 1);
                    Add($"{buffer.Name}.GetDimensions({string.Join(", ", length.Slots.Select(x => new HlslReference(length, x)))});");
                    return new HlslReference(length, 0);
                case DxbcOpcode.SampleInfo:
                    return SampleCount(operands[1]);
                case DxbcOpcode.SamplePos:
                    var source = operands[1].Type == DxbcOperandType.Rasterizer ? "GetRenderTargetSamplePosition" : program.Resource(operands[1]).Name + ".GetSamplePosition";
                    return HlslVector.Create(Array.ConvertAll(Swizzle(1), x => x > 1 ? HlslExpression.Zero(HlslType.Float)
                        : new HlslCall(source, HlslType.Float, 2, Value(2, HlslType.Int)).Select(x)));
                case DxbcOpcode.ImmAtomicAlloc:
                case DxbcOpcode.ImmAtomicConsume:
                    return Keep(new HlslCall($"{program.Resource(operands[1]).Name}.{(instruction.Opcode == DxbcOpcode.ImmAtomicAlloc ? "Increment" : "Decrement")}Counter", HlslType.Uint, 1));
                case >= DxbcOpcode.ImmAtomicIAdd and <= DxbcOpcode.ImmAtomicUMin:
                    var before = NewVariable(instruction.Opcode is DxbcOpcode.ImmAtomicIMax or DxbcOpcode.ImmAtomicIMin ? HlslType.Int : HlslType.Uint, 1);
                    Add(Interlocked(instruction, 1, before.Type, before.Name));
                    return new HlslReference(before, 0);
                default:
                    throw new NotSupportedException($"{instruction.Opcode} isn't supported");
            }

            void Add(string text) => body.Add(new Statement { Text = text });

            HlslVariable NewVariable(HlslType type, int size)
            {
                var variable = new HlslVariable { Name = NextName(), Type = type, Slots = Enumerable.Range(0, size).ToArray() };
                Add($"{HlslExpression.NameOf(type, size)} {variable.Name};");
                return variable;
            }

            HlslExpression Keep(HlslExpression value)
            {
                var variable = new HlslVariable { Name = NextName(), Type = value.Type, Slots = Enumerable.Range(0, value.Size).ToArray() };
                Add($"{HlslExpression.NameOf(value.Type, value.Size)} {variable.Name} = {value};");
                return new HlslReference(variable, variable.Slots);
            }

            HlslExpression Texture(int resource, string method, params HlslExpression[] arguments)
            {
                var texture = program.Resource(operands[resource]);
                var isCompared = method.StartsWith("SampleCmp");
                var offset = new[] { instruction.Offset.U, instruction.Offset.V, instruction.Offset.W }[..texture.OffsetSize];
                if (Array.Exists(offset, x => x != 0))
                    arguments = arguments.Append(new HlslLiteral(HlslType.Int, Array.ConvertAll(offset, x => (uint)x)).Widen(offset.Length)).ToArray();
                var call = new HlslCall($"{texture.Name}.{method}", texture.Type, isCompared ? 1 : 4, arguments);
                return isCompared ? call : call.Select(Swizzle(resource));
            }

            HlslExpression SampleCount(DxbcOperand operand)
            {
                HlslExpression samples;
                if (operand.Type == DxbcOperandType.Rasterizer)
                {
                    samples = new HlslCall("GetRenderTargetSampleCount", HlslType.Uint, 1);
                }
                else
                {
                    var size = NewVariable(HlslType.Uint, program.Resource(operand).CoordinateSize + 1);
                    Add($"{program.Resource(operand).Name}.GetDimensions({string.Join(", ", size.Slots.Select(x => new HlslReference(size, x)))});");
                    samples = new HlslReference(size, size.Size - 1);
                }
                samples = (instruction.Control & 1) == 1 ? samples : new HlslCast(samples, HlslType.Float);
                return HlslVector.Create(Array.ConvertAll(Swizzle(1), x => x == 0 ? samples : HlslExpression.Zero(samples.Type)));
            }

            HlslExpression Dimensions(HlslResource texture, HlslExpression mip, int kind, int[] components)
            {
                var size = NewVariable(HlslType.Uint, 4);
                var isMultisampled = texture.Dimension is DxbcDimension.Texture2DMS or DxbcDimension.Texture2DMSArray;
                var isCube = texture.Dimension == DxbcDimension.TextureCube;
                var isCubeArray = texture.Dimension == DxbcDimension.TextureCubeArray;
                var axes = isCube ? 2 : isCubeArray ? 3 : texture.CoordinateSize;
                var arguments = Enumerable.Range(0, axes).Select(x => new HlslReference(size, x).ToString()).ToList();
                if (!texture.IsWritable)
                {
                    if (!isMultisampled)
                        arguments.Insert(0, mip.ToString());
                    arguments.Add(new HlslReference(size, 3).ToString());
                }
                Add($"{texture.Name}.GetDimensions({string.Join(", ", arguments)});");
                var isArray = isCubeArray || texture.Dimension is DxbcDimension.Texture1DArray or DxbcDimension.Texture2DArray or DxbcDimension.Texture2DMSArray;
                return HlslVector.Create(Array.ConvertAll(components, x =>
                {
                    if (x < 3 && x >= axes)
                        return HlslExpression.Zero(kind == 2 ? HlslType.Uint : HlslType.Float);
                    HlslExpression value = new HlslReference(size, x);
                    if (kind == 2)
                        return value;
                    value = new HlslCast(value, HlslType.Float);
                    var isLength = x < axes - (isArray ? 1 : 0);
                    return kind == 1 && isLength ? HlslExpression.Binary("/", new HlslLiteral(HlslType.Float, 0x3f800000), value) : value;
                }));
            }
        }

        // with all the components that the instruction uses, functions with several overloads need the right size
        private HlslExpression ReadExact(DxbcInstruction instruction, int index, HlslType type)
        {
            var positions = HlslFlow.PositionsRead(instruction, index, program);
            return Read(instruction, index, positions, type).Widen(positions.Length);
        }

        private static HlslExpression LoadBytes(HlslResource buffer, HlslExpression offset, int[] components)
        {
            var first = components.Min();
            var count = components.Max() - first + 1;
            var call = new HlslCall($"{buffer.Name}.Load{(count > 1 ? count : "")}", HlslType.Uint, count, HlslConstantBuffer.Offset(offset, first * 4)) { IsMemory = buffer.IsWritable };
            return call.Select(Array.ConvertAll(components, x => x - first));
        }

        private string Interlocked(DxbcInstruction instruction, int target, HlslType type, string result)
        {
            var name = instruction.Opcode switch
            {
                DxbcOpcode.AtomicAnd or DxbcOpcode.ImmAtomicAnd => "InterlockedAnd",
                DxbcOpcode.AtomicOr or DxbcOpcode.ImmAtomicOr => "InterlockedOr",
                DxbcOpcode.AtomicXor or DxbcOpcode.ImmAtomicXor => "InterlockedXor",
                DxbcOpcode.AtomicCmpStore => "InterlockedCompareStore",
                DxbcOpcode.AtomicIAdd or DxbcOpcode.ImmAtomicIAdd => "InterlockedAdd",
                DxbcOpcode.ImmAtomicExch => "InterlockedExchange",
                DxbcOpcode.ImmAtomicCmpExch => "InterlockedCompareExchange",
                DxbcOpcode.AtomicIMax or DxbcOpcode.AtomicUMax or DxbcOpcode.ImmAtomicIMax or DxbcOpcode.ImmAtomicUMax => "InterlockedMax",
                _ => "InterlockedMin",
            };
            var buffer = program.Resource(instruction.Operands[target]);
            var values = Enumerable.Range(target + 2, instruction.Operands.Length - target - 2).Select(x => ReadExact(instruction, x, type).ToString()).ToList();
            var address = ReadExact(instruction, target + 1, HlslType.Int);
            if (buffer.Dimension == DxbcDimension.RawBuffer)
            {
                name = $"{buffer.Name}.{name}";
                values.Insert(0, address.ToString());
            }
            else
            {
                values.Insert(0, (buffer.Dimension == DxbcDimension.StructuredBuffer ? buffer.Field(address.Select(0), address.Select(1), First) : buffer.Element(address, First)).ToString());
            }
            if (result != null)
                values.Add(result);
            return $"{name}({string.Join(", ", values)});";
        }

        private bool WriteWithoutResult(DxbcInstruction instruction, List<Statement> body)
        {
            var operands = instruction.Operands;
            void Add(string text) => body.Add(new Statement { Text = text });

            switch (instruction.Opcode)
            {
                case DxbcOpcode.Emit:
                case DxbcOpcode.EmitStream:
                    Add("stream.Append(o);");
                    return true;
                case DxbcOpcode.Cut:
                case DxbcOpcode.CutStream:
                    Add("stream.RestartStrip();");
                    return true;
                case DxbcOpcode.EmitThenCut:
                case DxbcOpcode.EmitThenCutStream:
                    Add("stream.Append(o);");
                    Add("stream.RestartStrip();");
                    return true;
                case DxbcOpcode.Sync:
                    Add("DeviceMemoryBarrier();");
                    return true;
                case DxbcOpcode.StoreUavTyped:
                    var texture = program.Resource(operands[0]);
                    var all = Enumerable.Range(0, texture.ElementSize).ToArray();
                    Add($"{texture.Element(ReadExact(instruction, 1, HlslType.Int), all)} = {Read(instruction, 2, all, texture.Type)};");
                    return true;
                case DxbcOpcode.StoreRaw:
                    var count = HlslFlow.PositionsOf(operands[0].Mask).Length;
                    Add($"{program.Resource(operands[0]).Name}.Store{(count > 1 ? count : "")}({ReadExact(instruction, 1, HlslType.Uint)}, {ReadExact(instruction, 2, HlslType.Uint)});");
                    return true;
                case DxbcOpcode.StoreStructured:
                    var buffer = program.Resource(operands[0]);
                    var components = HlslFlow.PositionsOf(operands[0].Mask);
                    var value = Read(instruction, 3, components, buffer.Type);
                    var (index, offset) = (ReadExact(instruction, 1, HlslType.Int), ReadExact(instruction, 2, HlslType.Int));
                    if (buffer.Field(index, offset, components) is HlslAccess target)
                    {
                        Add($"{target} = {value};");
                        return true;
                    }
                    if (components.Length > 1 && value is not (HlslReference or HlslLiteral))
                    {
                        var name = NextName();
                        Add($"{HlslExpression.NameOf(value.Type, value.Size)} {name} = {value};");
                        var slots = Enumerable.Range(0, value.Size).ToArray();
                        value = new HlslReference(new HlslVariable { Name = name, Type = value.Type, Slots = slots }, slots);
                    }
                    for (var i = 0; i < components.Length; i++)
                        Add($"{buffer.Field(index, offset, new[] { components[i] })} = {value.Select(i)};");
                    return true;
                case >= DxbcOpcode.AtomicAnd and <= DxbcOpcode.AtomicUMin:
                    var type = instruction.Opcode is DxbcOpcode.AtomicIMax or DxbcOpcode.AtomicIMin ? HlslType.Int : HlslType.Uint;
                    Add(Interlocked(instruction, 0, type, null));
                    return true;
                default:
                    if (HlslFlow.DestinationCount(instruction.Opcode) == 0)
                        throw new NotSupportedException($"{instruction.Opcode} isn't supported");
                    return false;
            }
        }
    }
}
