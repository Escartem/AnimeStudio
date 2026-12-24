using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.Shaders
{
    internal sealed partial class HlslFunction
    {
        private bool isTyping;

        private void FindTypes()
        {
            isTyping = true;
            var all = flow.Variables.Concat(arrays.Values).ToList();
            for (var changed = true; changed;)
            {
                changed = false;
                foreach (var variable in all)
                {
                    var type = variable.Type;
                    foreach (var definition in variable.Definitions)
                        type = Join(type, ResultType(code[definition], variable.Slots));
                    if (type == HlslType.Bool && variable.Definitions.Exists(x => HoldsNumber(code[x], variable.Slots)))
                        type = HlslType.Int;
                    if (type is HlslType.Float or HlslType.Unknown && variable.Definitions.Exists(x => HoldsSmall(code[x], variable.Slots)))
                        type = HlslType.Int;
                    changed |= Set(variable, type);
                }
                if (changed)
                    continue;
                foreach (var variable in all.Where(x => x.Type == HlslType.Unknown))
                {
                    var type = HlslType.Unknown;
                    foreach (var (instruction, operand) in variable.Uses)
                        type = Join(type, TypeRead(code[instruction], operand, variable.Slots));
                    changed |= Set(variable, type);
                }
            }
            // without a type they would take the one of a bool they are used with
            foreach (var variable in flow.Variables.Where(x => x.Type == HlslType.Unknown && x.Definitions.Exists(d => HoldsNumber(code[d], x.Slots))))
                variable.Type = HlslType.Float;
            foreach (var array in arrays.Values.Where(x => x.Type == HlslType.Unknown))
                array.Type = HlslType.Float;
            isTyping = false;

            static bool Set(HlslVariable variable, HlslType type)
            {
                if (variable.Type == type)
                    return false;
                variable.Type = type;
                return true;
            }
        }

        private static HlslType Join(HlslType a, HlslType b)
        {
            if (a == b || b == HlslType.Unknown)
                return a;
            if (a == HlslType.Unknown)
                return b;
            if (a is HlslType.Int or HlslType.Uint && b is HlslType.Bool or HlslType.Int or HlslType.Uint)
                return a;
            return a == HlslType.Bool && b is HlslType.Int or HlslType.Uint ? b : HlslType.Float;
        }

        private static bool HoldsNumber(DxbcInstruction instruction, int[] positions) => instruction.Opcode is DxbcOpcode.Mov or DxbcOpcode.MovC
            && instruction.Operands.Skip(1).Any(x => x.Type == DxbcOperandType.Immediate32 && Array.Exists(positions, p => ValueAt(x, p) is not (0 or uint.MaxValue)));

        // small integers, as floats they would become 0
        private static bool HoldsSmall(DxbcInstruction instruction, int[] positions) => instruction.Opcode is DxbcOpcode.Mov or DxbcOpcode.MovC
            && instruction.Operands.Skip(1).Any(x => x.Type == DxbcOperandType.Immediate32 && Array.Exists(positions, p => ValueAt(x, p) is > 0 and < 0x800000));

        private static uint ValueAt(DxbcOperand operand, int position) => operand.Values[operand.Values.Length == 1 ? 0 : operand.Swizzle[position]];

        private HlslType ResultType(DxbcInstruction instruction, int[] positions)
        {
            HlslType OperandType(DxbcInstruction instruction, int index) => this.OperandType(instruction, index, positions);
            switch (instruction.Opcode)
            {
                case DxbcOpcode.Mov:
                    return OperandType(instruction, 1);
                case DxbcOpcode.MovC:
                    return Join(OperandType(instruction, 2), OperandType(instruction, 3));
                case DxbcOpcode.SwapC:
                    return Join(OperandType(instruction, 3), OperandType(instruction, 4));
                case DxbcOpcode.Eq:
                case DxbcOpcode.Ne:
                case DxbcOpcode.Lt:
                case DxbcOpcode.Ge:
                case DxbcOpcode.IEq:
                case DxbcOpcode.INe:
                case DxbcOpcode.ILt:
                case DxbcOpcode.IGe:
                case DxbcOpcode.ULt:
                case DxbcOpcode.UGe:
                    return HlslType.Bool;
                case DxbcOpcode.And:
                case DxbcOpcode.Or:
                case DxbcOpcode.Xor:
                    var (a, b) = (OperandType(instruction, 1), OperandType(instruction, 2));
                    if (a == HlslType.Bool && b == HlslType.Bool)
                        return HlslType.Bool;
                    if (instruction.Opcode == DxbcOpcode.And && a == HlslType.Bool)
                        return b == HlslType.Unknown ? GuessType(instruction.Operands[2], positions) : b;
                    if (instruction.Opcode == DxbcOpcode.And && b == HlslType.Bool)
                        return a == HlslType.Unknown ? GuessType(instruction.Operands[1], positions) : a;
                    return a == HlslType.Int || b == HlslType.Int ? HlslType.Int : HlslType.Uint;
                case DxbcOpcode.Not:
                    var value = OperandType(instruction, 1);
                    return value is HlslType.Bool or HlslType.Int ? value : HlslType.Uint;
                case DxbcOpcode.IAdd:
                case DxbcOpcode.IMad:
                case DxbcOpcode.IMul:
                case DxbcOpcode.IShl:
                case DxbcOpcode.Bfi:
                case DxbcOpcode.BfRev:
                    return SignOf(instruction, positions);
                case DxbcOpcode.FtoI:
                case DxbcOpcode.IMax:
                case DxbcOpcode.IMin:
                case DxbcOpcode.INeg:
                case DxbcOpcode.IShr:
                case DxbcOpcode.IBfe:
                case DxbcOpcode.FirstBitSHi:
                    return HlslType.Int;
                case DxbcOpcode.FtoU:
                case DxbcOpcode.UDiv:
                case DxbcOpcode.UMul:
                case DxbcOpcode.UMad:
                case DxbcOpcode.UMax:
                case DxbcOpcode.UMin:
                case DxbcOpcode.UShr:
                case DxbcOpcode.UBfe:
                case DxbcOpcode.UAddC:
                case DxbcOpcode.USubB:
                case DxbcOpcode.CountBits:
                case DxbcOpcode.FirstBitHi:
                case DxbcOpcode.FirstBitLo:
                case DxbcOpcode.F32ToF16:
                case DxbcOpcode.LdRaw:
                case DxbcOpcode.BufInfo:
                case >= DxbcOpcode.ImmAtomicAlloc and <= DxbcOpcode.ImmAtomicUMin:
                    return HlslType.Uint;
                case DxbcOpcode.LdStructured:
                    return HlslType.Unknown;
                case DxbcOpcode.Ld:
                case DxbcOpcode.LdMs:
                case DxbcOpcode.LdUavTyped:
                case DxbcOpcode.Sample:
                case DxbcOpcode.SampleB:
                case DxbcOpcode.SampleD:
                case DxbcOpcode.SampleL:
                case DxbcOpcode.Gather4:
                case DxbcOpcode.Gather4Po:
                    return program.Resource(Array.Find(instruction.Operands, x => x.Type is DxbcOperandType.Resource or DxbcOperandType.Uav)).Type;
                case DxbcOpcode.ResInfo:
                    return (instruction.Control & 3) == 2 ? HlslType.Uint : HlslType.Float;
                case DxbcOpcode.SampleInfo:
                    return (instruction.Control & 1) == 1 ? HlslType.Uint : HlslType.Float;
                default:
                    return HlslType.Float;
            }
        }

        private HlslType SignOf(DxbcInstruction instruction, int[] positions)
        {
            var isUnsigned = false;
            for (var i = HlslFlow.DestinationCount(instruction.Opcode); i < instruction.Operands.Length; i++)
            {
                var type = instruction.Operands[i].Negative ? HlslType.Int : OperandType(instruction, i, positions);
                if (type == HlslType.Int)
                    return type;
                isUnsigned |= type == HlslType.Uint;
            }
            return isUnsigned ? HlslType.Uint : HlslType.Int;
        }

        private static HlslType GuessType(DxbcOperand operand, int[] positions)
        {
            if (operand.Type != DxbcOperandType.Immediate32)
                return HlslType.Unknown;
            var values = Array.ConvertAll(positions, x => ValueAt(operand, x));
            foreach (var bits in values)
            {
                var value = Math.Abs(BitConverter.UInt32BitsToSingle(bits));
                if (bits != 0 && !(value is > 1e-9f and < 1e9f))
                    return HlslType.Int;
            }
            return Array.TrueForAll(values, x => x == 0) ? HlslType.Unknown : HlslType.Float;
        }

        private HlslType OperandType(DxbcInstruction instruction, int index, int[] positions)
        {
            var operand = instruction.Operands[index];
            if (operand.Negative || operand.Absolute)
                return instruction.Opcode is DxbcOpcode.Mov or DxbcOpcode.MovC or DxbcOpcode.SwapC ? HlslType.Float : HlslType.Int;
            switch (operand.Type)
            {
                case DxbcOperandType.Temp:
                    var type = HlslType.Unknown;
                    foreach (var position in positions)
                        type = Join(type, flow.VariableAt(operand, operand.Swizzle[position]).Type);
                    return type;
                case DxbcOperandType.IndexableTemp:
                    return arrays[operand.Register].Type;
                case DxbcOperandType.Immediate32:
                    return HlslType.Unknown;
                default:
                    return ReadRegister(operand, positions).Type;
            }
        }

        private HlslType TypeRead(DxbcInstruction instruction, DxbcOperand operand, int[] components)
        {
            var index = Array.IndexOf(instruction.Operands, operand);
            if (index < 0)
                return HlslType.Int;
            if (instruction.Opcode is DxbcOpcode.Mov or DxbcOpcode.MovC or DxbcOpcode.SwapC)
            {
                if (instruction.Opcode != DxbcOpcode.Mov && index == HlslFlow.DestinationCount(instruction.Opcode))
                    return HlslType.Bool;
                var written = HlslFlow.PositionsOf(instruction.Operands[0].Mask).Where(x => components.Contains(operand.Swizzle[x])).ToArray();
                return written.Length > 0 ? TypeOfResult(instruction.Operands[0], written) : HlslType.Unknown;
            }
            return instruction.Opcode switch
            {
                DxbcOpcode.If or DxbcOpcode.BreakC or DxbcOpcode.ContinueC or DxbcOpcode.RetC or DxbcOpcode.Discard => HlslType.Bool,
                DxbcOpcode.Switch or DxbcOpcode.IEq or DxbcOpcode.INe or DxbcOpcode.ILt or DxbcOpcode.IGe or DxbcOpcode.ItoF or DxbcOpcode.Ld or DxbcOpcode.LdMs or DxbcOpcode.LdStructured or DxbcOpcode.LdUavTyped => HlslType.Int,
                DxbcOpcode.StoreStructured or DxbcOpcode.StoreUavTyped when index < instruction.Operands.Length - 1 => HlslType.Int,
                DxbcOpcode.ULt or DxbcOpcode.UGe or DxbcOpcode.UtoF or DxbcOpcode.F16ToF32 or DxbcOpcode.LdRaw or DxbcOpcode.StoreRaw => HlslType.Uint,
                DxbcOpcode.Eq or DxbcOpcode.Ne or DxbcOpcode.Lt or DxbcOpcode.Ge => HlslType.Float,
                _ => ResultType(instruction, HlslFlow.PositionsOf(HlslFlow.WrittenBy(instruction))) is var type && type != HlslType.Bool ? type : HlslType.Unknown,
            };
        }

        private HlslExpression Read(DxbcInstruction instruction, int index, int[] positions, HlslType type)
        {
            var operand = instruction.Operands[index];
            HlslExpression value;
            if (operand.Type == DxbcOperandType.Immediate32)
            {
                var bits = Array.ConvertAll(positions, x => ValueAt(operand, x));
                value = new HlslLiteral(type is HlslType.Unknown or HlslType.Bool ? operand.Negative || operand.Absolute ? HlslType.Float : HlslType.Uint : type, bits);
            }
            else
            {
                value = ReadRegister(operand, positions);
            }
            if (operand.Negative || operand.Absolute)
            {
                value = value.As(type is HlslType.Int or HlslType.Uint ? HlslType.Int : HlslType.Float);
                if (operand.Absolute)
                    value = new HlslCall("abs", value.Type, true, value);
                if (operand.Negative)
                    value = HlslExpression.Negate(value);
            }
            return value.As(type);
        }

        private HlslExpression IndexOf((int Offset, DxbcOperand Relative) index)
        {
            if (index.Relative == null)
                return new HlslLiteral(HlslType.Int, (uint)index.Offset);
            var value = ReadRegister(index.Relative, First);
            return HlslConstantBuffer.Offset(value.Type is HlslType.Int or HlslType.Uint ? value : value.As(HlslType.Int), index.Offset);
        }

        private HlslExpression RelativeOf((int Offset, DxbcOperand Relative) index) => index.Relative == null ? null : IndexOf((0, index.Relative));

        private HlslExpression ReadRegister(DxbcOperand operand, int[] positions)
        {
            var components = Array.ConvertAll(positions, x => (int)operand.Swizzle[x]);
            switch (operand.Type)
            {
                case DxbcOperandType.Temp:
                    return ReadTemp(operand, components);
                case DxbcOperandType.IndexableTemp:
                    var array = arrays[operand.Register];
                    return new HlslAccess(array.Name, array.Type, 4, Reduce(components), IndexOf(operand.Indices[1])) { IsMemory = true };
                case DxbcOperandType.ConstantBuffer:
                    return program.Constant(operand.Register, operand.Indices[1].Offset, RelativeOf(operand.Indices[1]), Reduce(components), isTyping);
                case DxbcOperandType.ImmediateConstantBuffer:
                    return new HlslAccess("icb", program.ImmediateType, 4, Reduce(components), IndexOf(operand.Indices[0]));
                case DxbcOperandType.Input:
                case DxbcOperandType.InputControlPoint:
                    return operand.Indices.Length > 1
                        ? ReadElements(program.Code.Inputs, "", operand.Indices[1], components, "i", IndexOf(operand.Indices[0]))
                        : ReadElements(program.Code.Inputs, "i.", operand.Indices[0], components);
                case DxbcOperandType.OutputControlPoint:
                    return ReadElements(program.Code.Outputs, "", operand.Indices[1], components, "patch", IndexOf(operand.Indices[0]));
                case DxbcOperandType.InputPatchConstant:
                    return ReadElements(program.Code.PatchConstants, "constants.", operand.Indices[0], components);
                case DxbcOperandType.Output:
                    return ReadElements(OutputElements, OutputPrefix, operand.Indices[^1], components);
                case DxbcOperandType.InputForkInstanceId:
                case DxbcOperandType.InputJoinInstanceId:
                    return new HlslAccess("phase", HlslType.Uint, 1, First);
            }
            if (HlslProgram.SystemInput(operand.Type) is not { } input)
                throw new NotSupportedException($"Reading {operand.Type} isn't supported");
            return new HlslAccess(input.Name, input.Type, input.Size, input.Size == 1 ? First : Reduce(components));
        }

        private static int[] Reduce(int[] components) => Array.TrueForAll(components, x => x == components[0]) ? new[] { components[0] } : components;

        private HlslExpression ReadTemp(DxbcOperand operand, int[] components)
        {
            components = Reduce(components);
            var parts = new List<HlslExpression>();
            for (var c = 0; c < components.Length;)
            {
                var variable = flow.VariableAt(operand, components[c]);
                var next = c;
                while (next < components.Length && flow.VariableAt(operand, components[next]) == variable)
                    next++;
                var slots = Array.ConvertAll(components[c..next], variable.SlotOf);
                HlslExpression value = variable.Value != null ? variable.Value.Select(slots) : new HlslReference(variable, Reduce(slots));
                if (next - c < components.Length)
                    value = value.Widen(next - c);
                parts.Add(value);
                c = next;
            }
            return Combine(parts);
        }

        private HlslExpression ReadElements(List<DxbcSignatureElement> list, string prefix, (int Offset, DxbcOperand Relative) register, int[] components, string array = null, HlslExpression vertex = null)
        {
            if (register.Relative != null && prefix == "i.")
            {
                var (name, first, _) = inputArrays.Find(x => register.Offset >= x.Register && register.Offset < x.Register + x.Count);
                if (name != null)
                    return new HlslAccess(name, HlslType.Float, 4, Reduce(components), IndexOf((register.Offset - first, register.Relative)));
            }
            var parts = new List<HlslExpression>();
            foreach (var component in Reduce(components))
            {
                var element = program.FindElement(list, register.Offset, component);
                parts.Add(ElementAccess(array == null ? prefix + element.Name : "." + element.Name, element, new[] { component }, register.Relative, vertex, array));
            }
            return Combine(parts);
        }

        private HlslExpression ReadWholeInput(int register) => HlslVector.Create(Enumerable.Range(0, 4)
            .Select(x => program.Code.Inputs.Exists(y => y.Register == register && (y.Mask & 1 << x) != 0) ? ReadElements(program.Code.Inputs, "i.", (register, null), new[] { x }).As(HlslType.Float) : HlslExpression.Zero(HlslType.Float))
            .ToList()).Widen(4);

        private static HlslExpression Combine(List<HlslExpression> parts)
        {
            var type = parts[0].Type;
            foreach (var part in parts)
                type = Join(type, part.Type);
            return HlslVector.Create(parts.ConvertAll(x => x.As(type)));
        }

        private HlslExpression Evaluate(DxbcInstruction instruction, int result, int[] positions, List<Statement> body)
        {
            var opcode = instruction.Opcode;
            var first = HlslFlow.DestinationCount(opcode);
            HlslExpression F(int i) => Read(instruction, first + i, HlslFlow.PositionsRead(instruction, first + i, program) is var p && IsFixed(opcode) ? p : positions, HlslType.Float);
            HlslExpression V(int i, HlslType type) => Read(instruction, first + i, positions, type);
            HlslExpression Call(string name, HlslType type, params HlslExpression[] arguments) => new HlslCall(name, type, true, arguments);
            HlslExpression Compare(string op, HlslType type) => HlslExpression.Binary(op, V(0, type), V(1, type));
            HlslType OperandType(int i) => this.OperandType(instruction, i, positions);

            switch (opcode)
            {
                case DxbcOpcode.Mov:
                    var copied = OperandType(first);
                    return V(0, copied == HlslType.Unknown ? TypeOfResult(instruction.Operands[0], positions) : copied);
                case DxbcOpcode.MovC:
                    return Choose(V(0, HlslType.Bool), 1, 2);
                case DxbcOpcode.SwapC:
                    return result == 0 ? Choose(V(0, HlslType.Bool), 2, 1) : Choose(V(0, HlslType.Bool), 1, 2);

                case DxbcOpcode.Add:
                    return HlslPatterns.Add(F(0), F(1));
                case DxbcOpcode.Mul:
                    return HlslPatterns.Multiply(F(0), F(1));
                case DxbcOpcode.Mad:
                    return HlslPatterns.Add(HlslPatterns.Multiply(F(0), F(1)), F(2));
                case DxbcOpcode.Div:
                    return HlslExpression.Binary("/", F(0), F(1));
                case DxbcOpcode.Dp2:
                case DxbcOpcode.Dp3:
                case DxbcOpcode.Dp4:
                    var size = 2 + (opcode - DxbcOpcode.Dp2);
                    return new HlslCall("dot", HlslType.Float, false, F(0).Widen(size), F(1).Widen(size));
                case DxbcOpcode.Exp:
                    return HlslPatterns.Exp2(F(0));
                case DxbcOpcode.Log:
                    return Call("log2", HlslType.Float, F(0));
                case DxbcOpcode.Sqrt:
                    return HlslPatterns.Sqrt(F(0));
                case DxbcOpcode.Rsq:
                    return Call("rsqrt", HlslType.Float, F(0));
                case DxbcOpcode.Rcp:
                    return Call("rcp", HlslType.Float, F(0));
                case DxbcOpcode.Frc:
                    return Call("frac", HlslType.Float, F(0));
                case DxbcOpcode.RoundNe:
                    return Call("round", HlslType.Float, F(0));
                case DxbcOpcode.RoundNi:
                    return Call("floor", HlslType.Float, F(0));
                case DxbcOpcode.RoundPi:
                    return Call("ceil", HlslType.Float, F(0));
                case DxbcOpcode.RoundZ:
                    return Call("trunc", HlslType.Float, F(0));
                case DxbcOpcode.SinCos:
                    return Call(result == 0 ? "sin" : "cos", HlslType.Float, F(0));
                case DxbcOpcode.Min:
                    return HlslPatterns.Min(F(0), F(1));
                case DxbcOpcode.Max:
                    return Call("max", HlslType.Float, F(0), F(1));
                case DxbcOpcode.DerivRtx:
                    return Call("ddx", HlslType.Float, F(0));
                case DxbcOpcode.DerivRty:
                    return Call("ddy", HlslType.Float, F(0));
                case DxbcOpcode.DerivRtxCoarse:
                    return Call("ddx_coarse", HlslType.Float, F(0));
                case DxbcOpcode.DerivRtyCoarse:
                    return Call("ddy_coarse", HlslType.Float, F(0));
                case DxbcOpcode.DerivRtxFine:
                    return Call("ddx_fine", HlslType.Float, F(0));
                case DxbcOpcode.DerivRtyFine:
                    return Call("ddy_fine", HlslType.Float, F(0));
                case DxbcOpcode.EvalCentroid:
                    return Call("EvaluateAttributeCentroid", HlslType.Float, F(0));
                case DxbcOpcode.EvalSampleIndex:
                    return new HlslCall("EvaluateAttributeAtSample", HlslType.Float, positions.Length, F(0), Read(instruction, 2, First, HlslType.Uint));
                case DxbcOpcode.EvalSnapped:
                    return new HlslCall("EvaluateAttributeSnapped", HlslType.Float, positions.Length, F(0), Read(instruction, 2, new[] { 0, 1 }, HlslType.Int).Widen(2));

                case DxbcOpcode.Eq:
                    return Compare("==", HlslType.Float);
                case DxbcOpcode.Ne:
                    return Compare("!=", HlslType.Float);
                case DxbcOpcode.Lt:
                    return Compare("<", HlslType.Float);
                case DxbcOpcode.Ge:
                    return Compare(">=", HlslType.Float);
                case DxbcOpcode.ILt:
                    return Compare("<", HlslType.Int);
                case DxbcOpcode.IGe:
                    return Compare(">=", HlslType.Int);
                case DxbcOpcode.ULt:
                    return Compare("<", HlslType.Uint);
                case DxbcOpcode.UGe:
                    return Compare(">=", HlslType.Uint);
                case DxbcOpcode.IEq:
                case DxbcOpcode.INe:
                    return Equal(opcode == DxbcOpcode.IEq);

                case DxbcOpcode.And:
                case DxbcOpcode.Or:
                case DxbcOpcode.Xor:
                    return Combine();
                case DxbcOpcode.Not:
                    var type = ResultType(instruction, positions);
                    return type == HlslType.Bool ? HlslExpression.Not(V(0, type)) : new HlslUnary("~", V(0, type));
                case DxbcOpcode.IAdd:
                    return HlslPatterns.Add(V(0, SignOf(instruction, positions)), V(1, SignOf(instruction, positions)));
                case DxbcOpcode.IMul:
                case DxbcOpcode.UMul:
                    if (result == 0)
                        throw new NotSupportedException("High half of a multiplication");
                    var sign = opcode == DxbcOpcode.UMul ? HlslType.Uint : SignOf(instruction, positions);
                    return HlslPatterns.Multiply(V(0, sign), V(1, sign));
                case DxbcOpcode.IMad:
                case DxbcOpcode.UMad:
                    var integer = opcode == DxbcOpcode.UMad ? HlslType.Uint : SignOf(instruction, positions);
                    return HlslPatterns.Add(HlslPatterns.Multiply(V(0, integer), V(1, integer)), V(2, integer));
                case DxbcOpcode.UDiv:
                    return HlslExpression.Binary(result == 0 ? "/" : "%", V(0, HlslType.Uint), V(1, HlslType.Uint));
                case DxbcOpcode.INeg:
                    return HlslExpression.Negate(V(0, HlslType.Int));
                case DxbcOpcode.IMax:
                    return Call("max", HlslType.Int, V(0, HlslType.Int), V(1, HlslType.Int));
                case DxbcOpcode.IMin:
                    return HlslPatterns.Min(V(0, HlslType.Int), V(1, HlslType.Int));
                case DxbcOpcode.UMax:
                    return Call("max", HlslType.Uint, V(0, HlslType.Uint), V(1, HlslType.Uint));
                case DxbcOpcode.UMin:
                    return HlslPatterns.Min(V(0, HlslType.Uint), V(1, HlslType.Uint));
                case DxbcOpcode.IShl:
                    return HlslExpression.Binary("<<", V(0, SignOf(instruction, positions)), V(1, SignOf(instruction, positions)));
                case DxbcOpcode.IShr:
                    return HlslExpression.Binary(">>", V(0, HlslType.Int), V(1, HlslType.Int));
                case DxbcOpcode.UShr:
                    return HlslExpression.Binary(">>", V(0, HlslType.Uint), V(1, HlslType.Uint));
                case DxbcOpcode.UAddC:
                case DxbcOpcode.USubB:
                    var (x, y) = (V(0, HlslType.Uint), V(1, HlslType.Uint));
                    var isAdd = opcode == DxbcOpcode.UAddC;
                    if (result == 0)
                        return HlslExpression.Binary(isAdd ? "+" : "-", x, y);
                    return HlslExpression.Choose(isAdd ? HlslExpression.Binary("<", HlslExpression.Binary("+", x, y), x) : HlslExpression.Binary("<", x, y),
                        new HlslLiteral(HlslType.Uint, 1), new HlslLiteral(HlslType.Uint, 0));

                case DxbcOpcode.ItoF:
                    return Number(V(0, HlslType.Int));
                case DxbcOpcode.UtoF:
                    return Number(V(0, HlslType.Uint));
                case DxbcOpcode.FtoI:
                    return new HlslCast(F(0), HlslType.Int);
                case DxbcOpcode.FtoU:
                    return new HlslCast(F(0), HlslType.Uint);
                case DxbcOpcode.F16ToF32:
                    return Call("f16tof32", HlslType.Float, V(0, HlslType.Uint));
                case DxbcOpcode.F32ToF16:
                    return Call("f32tof16", HlslType.Uint, F(0));
                case DxbcOpcode.CountBits:
                    return Call("countbits", HlslType.Uint, V(0, HlslType.Uint));
                case DxbcOpcode.BfRev:
                    return Call("reversebits", HlslType.Uint, V(0, HlslType.Uint));
                case DxbcOpcode.FirstBitLo:
                    return Call("firstbitlow", HlslType.Uint, V(0, HlslType.Uint));
                case DxbcOpcode.FirstBitHi:
                case DxbcOpcode.FirstBitSHi:
                    // counted from the other side in HLSL
                    var from = opcode == DxbcOpcode.FirstBitHi ? HlslType.Uint : HlslType.Int;
                    var found = Call("firstbithigh", from, V(0, from));
                    return HlslExpression.Choose(HlslExpression.Binary("!=", found, new HlslLiteral(from, uint.MaxValue)),
                        HlslExpression.Binary("-", new HlslLiteral(from, 31), found), new HlslLiteral(from, uint.MaxValue));
                case DxbcOpcode.UBfe:
                case DxbcOpcode.IBfe:
                case DxbcOpcode.Bfi:
                    return Bits();
            }
            return EvaluateResource(instruction, positions, body);

            HlslExpression Choose(HlslExpression condition, int a, int b)
            {
                var type = Join(OperandType(first + a), OperandType(first + b));
                if (type == HlslType.Unknown)
                    type = TypeOfResult(instruction.Operands[result], positions);
                if (type == HlslType.Bool && (HoldsNumber(instruction, positions) || TypeOfResult(instruction.Operands[result], positions) != HlslType.Bool))
                    type = HlslType.Int;
                if (type == HlslType.Float && HoldsSmall(instruction, positions))
                    type = HlslType.Int;
                return HlslExpression.Choose(condition, V(a, type), V(b, type));
            }

            HlslExpression Equal(bool isEqual)
            {
                for (var i = 0; i < 2; i++)
                {
                    if (OperandType(first + i) == HlslType.Bool && instruction.Operands[first + 1 - i].Type == DxbcOperandType.Immediate32 && V(1 - i, HlslType.Uint) is HlslLiteral literal && literal.Is(0))
                        return isEqual ? HlslExpression.Not(V(i, HlslType.Bool)) : V(i, HlslType.Bool);
                }
                return HlslExpression.Binary(isEqual ? "==" : "!=", V(0, SignOf(instruction, positions)), V(1, SignOf(instruction, positions)));
            }

            HlslExpression Combine()
            {
                var (a, b) = (OperandType(1), OperandType(2));
                var type = ResultType(instruction, positions);
                if (a == HlslType.Bool && b == HlslType.Bool)
                    return HlslExpression.Binary(opcode switch { DxbcOpcode.And => "&&", DxbcOpcode.Or => "||", _ => "!=" }, V(0, HlslType.Bool), V(1, HlslType.Bool));
                if (opcode == DxbcOpcode.And && (a == HlslType.Bool || b == HlslType.Bool))
                {
                    if (type == HlslType.Unknown)
                        type = HlslType.Int;
                    return HlslExpression.Choose(V(a == HlslType.Bool ? 0 : 1, HlslType.Bool), V(a == HlslType.Bool ? 1 : 0, type), HlslExpression.Zero(type));
                }
                if (type is not (HlslType.Int or HlslType.Uint))
                    type = HlslType.Uint;
                return HlslExpression.Binary(opcode switch { DxbcOpcode.And => "&", DxbcOpcode.Or => "|", _ => "^" }, V(0, type), V(1, type));
            }

            HlslExpression Bits()
            {
                var type = opcode == DxbcOpcode.IBfe ? HlslType.Int : HlslType.Uint;
                var value = V(2, type);
                if (V(0, HlslType.Uint) is not HlslLiteral widths || V(1, HlslType.Uint) is not HlslLiteral offsets)
                {
                    HlslExpression One() => new HlslLiteral(HlslType.Uint, 1);
                    var limit = HlslExpression.Binary("-", HlslExpression.Binary("<<", One(), HlslExpression.Binary("&", V(0, HlslType.Uint), new HlslLiteral(HlslType.Uint, 31))), One());
                    if (opcode == DxbcOpcode.UBfe)
                        return HlslExpression.Binary("&", HlslExpression.Binary(">>", value, V(1, HlslType.Uint)), limit);
                    if (opcode == DxbcOpcode.IBfe)
                    {
                        var space = HlslExpression.Binary("-", new HlslLiteral(HlslType.Int, 32), V(0, HlslType.Int));
                        return HlslExpression.Binary(">>", HlslExpression.Binary("<<", value, HlslExpression.Binary("-", space, V(1, HlslType.Int))), space);
                    }
                    var moved = HlslExpression.Binary("<<", limit, V(1, HlslType.Uint));
                    return HlslExpression.Binary("|", HlslExpression.Binary("&", HlslExpression.Binary("<<", value, V(1, HlslType.Uint)), moved),
                        HlslExpression.Binary("&", V(3, HlslType.Uint), new HlslUnary("~", moved)));
                }

                var count = Math.Max(widths.Size, offsets.Size);
                HlslLiteral Each(Func<int, int, uint> compute) => new(type, Enumerable.Range(0, count)
                    .Select(x => compute((int)widths.Bits[x % widths.Size] & 31, (int)offsets.Bits[x % offsets.Size] & 31)).ToArray());
                HlslExpression Apply(string op, HlslExpression source, HlslLiteral with) => with.Is(op == "&" ? uint.MaxValue : 0) ? source : HlslExpression.Binary(op, source, with);
                switch (opcode)
                {
                    case DxbcOpcode.Bfi:
                        var mask = Each((w, o) => ((1u << w) - 1) << o);
                        var inserted = Apply("&", Apply("<<", value, Each((_, o) => (uint)o)), mask);
                        var kept = V(3, type);
                        return kept is HlslLiteral zero && zero.Is(0) ? inserted : HlslExpression.Binary("|", inserted, Apply("&", kept, Each((w, o) => ~(((1u << w) - 1) << o))));
                    case DxbcOpcode.UBfe:
                        return Apply("&", Apply(">>", value, Each((_, o) => (uint)o)), Each((w, o) => w + o >= 32 ? uint.MaxValue : (1u << w) - 1));
                    default:
                        return Apply(">>", Apply("<<", value, Each((w, o) => (uint)Math.Max(32 - w - o, 0))), Each((w, o) => (uint)(w + o >= 32 ? o : 32 - w)));
                }
            }
        }

        private static bool IsFixed(DxbcOpcode opcode) => opcode is DxbcOpcode.Dp2 or DxbcOpcode.Dp3 or DxbcOpcode.Dp4;

        private static HlslExpression Number(HlslExpression value) => value is HlslConditional { A: HlslLiteral a, B: HlslLiteral b } choice
            ? HlslExpression.Choose(choice.Condition, ToFloat(a), ToFloat(b))
            : new HlslCast(value, HlslType.Float);

        private static HlslLiteral ToFloat(HlslLiteral literal) => new(HlslType.Float,
            Array.ConvertAll(literal.Bits, x => BitConverter.SingleToUInt32Bits(literal.Type == HlslType.Int ? (int)x : x)));

        private HlslType TypeOfResult(DxbcOperand destination, int[] components) => destination.Type switch
        {
            DxbcOperandType.Temp => components.Aggregate(HlslType.Unknown, (type, x) => Join(type, flow.VariableAt(destination, x).Type)),
            DxbcOperandType.IndexableTemp => arrays[destination.Register].Type,
            DxbcOperandType.Output => program.FindElement(OutputElements, destination.Indices[^1].Offset, components[0]).Type,
            _ => HlslType.Float,
        };
    }
}
