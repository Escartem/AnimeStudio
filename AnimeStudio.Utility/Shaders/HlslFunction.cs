using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio.Shaders
{
    internal sealed partial class HlslFunction
    {
        public bool ReturnsOutput { get; init; } = true;
        public bool IsPatchPhase { get; init; }

        private const int MaxWeight = 7;

        private readonly HlslProgram program;
        private readonly StringBuilder output;
        private readonly List<DxbcInstruction> code;
        private HlslFlow flow;
        private readonly Dictionary<int, HlslVariable> arrays = new();
        private readonly Dictionary<int, List<HlslVariable>> declared = new();
        private readonly List<(string Name, int Register, int Count)> inputArrays = new();

        private sealed class Statement
        {
            public string Text;
            public List<Statement> Body;
            public HlslExpression ExitCondition;
        }

        public HlslFunction(HlslProgram program, StringBuilder output, List<DxbcInstruction> code)
        {
            this.program = program;
            this.output = output;
            this.code = code;
        }

        private string OutputPrefix => IsPatchPhase ? "constants." : "o.";
        private List<DxbcSignatureElement> OutputElements => IsPatchPhase ? program.Code.PatchConstants : program.Code.Outputs;

        public void WriteMain(string signature)
        {
            var body = Decompile();
            if (OutputElements.Count == 0 && ReturnsOutput)
                signature = "void" + signature.Substring(signature.IndexOf(' '));
            if (program.Code.Inputs.Count == 0)
                signature = signature.Replace("(Input i, ", "(").Replace("(Input i)", "()");
            output.Append(signature).Append("\n{\n");
            if (OutputElements.Count > 0)
                output.Append(WritesEverything() ? "    Output o;\n" : "    Output o = (Output)0;\n");
            Print(body, 1);
            output.Append("}\n");
        }

        // hull shaders have parts for the whole patch, that can run several times
        public void WritePhase(uint? count)
        {
            var body = Decompile();
            if (body.Count == 0)
                return;
            output.Append(count is > 1 ? $"    for (uint phase = 0; phase < {count}; phase++)\n    {{\n" : "    {\n");
            if (count is not > 1 && code.SelectMany(x => x.Operands).SelectMany(x => x.Indices.Select(i => i.Relative).Append(x)).Any(x => x != null && IsPhaseInstance(x.Type)))
                output.Append("        uint phase = 0;\n");
            Print(body, 2);
            output.Append("    }\n");
        }

        private static bool IsPhaseInstance(DxbcOperandType type) => type is DxbcOperandType.InputForkInstanceId or DxbcOperandType.InputJoinInstanceId;

        private bool WritesEverything()
        {
            if (code.Count(x => x.Opcode is DxbcOpcode.Ret or DxbcOpcode.RetC) > 1 || !ReturnsOutput)
                return false;
            foreach (var element in OutputElements)
            {
                var written = 0;
                for (var i = 0; i < code.Count; i++)
                {
                    if (flow.Block[i] != 0)
                        continue;
                    for (var d = 0; d < HlslFlow.DestinationCount(code[i].Opcode); d++)
                    {
                        var operand = code[i].Operands[d];
                        if (operand.Type == DxbcOperandType.Output && operand.Register == element.Register)
                            written |= operand.Mask;
                        else if (operand.Type is DxbcOperandType.OutputDepth or DxbcOperandType.OutputDepthGreaterEqual or DxbcOperandType.OutputDepthLessEqual or DxbcOperandType.OutputCoverageMask && element.Register == -1)
                            written = 0xF;
                    }
                }
                var field = program.ElementOf(element);
                var all = ((1 << field.Size) - 1) << field.First;
                if ((written & all) != all)
                    return false;
            }
            return true;
        }

        private List<Statement> Decompile()
        {
            flow = new HlslFlow(code, program);
            foreach (var declaration in program.Code.Declarations.Where(x => x.Opcode == DxbcOpcode.DclIndexableTemp))
            {
                var register = (int)declaration.Data[0];
                if (code.Exists(x => x.Operands.Any(o => o.Type == DxbcOperandType.IndexableTemp && o.Register == register)))
                    arrays[register] = new HlslVariable { Id = -1 - register, Name = program.UniqueName($"x{register}"), Slots = new[] { 0, 1, 2, 3 } };
            }
            for (var i = 0; i < code.Count; i++)
            {
                foreach (var (operand, isWritten) in code[i].Operands.Select((x, n) => (x, n < HlslFlow.DestinationCount(code[i].Opcode))))
                {
                    if (operand.Type != DxbcOperandType.IndexableTemp || !arrays.TryGetValue(operand.Register, out var array))
                        continue;
                    if (!isWritten)
                        array.Uses.Add((i, operand));
                    else if (!array.Definitions.Contains(i))
                        array.Definitions.Add(i);
                }
            }
            foreach (var range in program.Code.Declarations.Where(x => x.Opcode == DxbcOpcode.DclIndexRange && x.Operands[0].Type == DxbcOperandType.Input && x.Operands[0].Indices.Length == 1))
                inputArrays.Add((program.UniqueName("inputs"), range.Operands[0].Register, (int)range.Data[0]));
            FindTypes();
            flow.Group();
            foreach (var variable in flow.Variables.Where(x => x.Start >= 0 && x.Uses.Count > 0))
            {
                if (!declared.TryGetValue(variable.Start, out var list))
                    declared.Add(variable.Start, list = new List<HlslVariable>());
                list.Add(variable);
            }

            var body = new List<Statement>();
            foreach (var (name, register, count) in inputArrays)
                body.Add(new Statement { Text = $"float4 {name}[{count}] = {{ {string.Join(", ", Enumerable.Range(register, count).Select(ReadWholeInput))} }};" });
            foreach (var (register, array) in arrays)
            {
                var count = program.Code.Declarations.Where(x => x.Opcode == DxbcOpcode.DclIndexableTemp && x.Data[0] == register).Max(x => x.Data[1]);
                body.Add(new Statement { Text = $"{HlslExpression.NameOf(array.Type, 4)} {array.Name}[{count}];" });
            }
            WriteBlock(0, code.Count, body);
            return body;
        }

        private void WriteBlock(int start, int end, List<Statement> body)
        {
            for (var i = start; i < end; i++)
            {
                var instruction = code[i];
                if (declared.TryGetValue(i, out var variables))
                {
                    foreach (var variable in variables)
                    {
                        if (IsFilledBy(i, end, variable))
                            continue;
                        variable.Name = NextName();
                        body.Add(new Statement { Text = $"{HlslExpression.NameOf(variable.Type, variable.Size)} {variable.Name}{(variable.MayBeUnset ? " = 0" : "")};" });
                    }
                }

                switch (instruction.Opcode)
                {
                    case DxbcOpcode.If:
                        var condition = Test(instruction);
                        var middle = flow.ElseOf(i);
                        var last = flow.EndOf(i);
                        var then = new List<Statement>();
                        WriteBlock(i + 1, middle >= 0 ? middle : last, then);
                        var otherwise = new List<Statement>();
                        if (middle >= 0)
                            WriteBlock(middle + 1, last, otherwise);
                        if (then.Count == 0 && otherwise.Count > 0)
                            (condition, then, otherwise) = (HlslExpression.Not(condition), otherwise, then);
                        if (then.Count > 0)
                            body.Add(new Statement { Text = $"if ({condition})", Body = then });
                        if (otherwise.Count > 0)
                            body.Add(new Statement { Text = "else", Body = otherwise });
                        i = last;
                        break;
                    case DxbcOpcode.Loop:
                        var inside = new List<Statement>();
                        WriteBlock(i + 1, flow.EndOf(i), inside);
                        var head = "while (true)";
                        if (inside.Count > 0 && inside[0].ExitCondition is { } exit)
                        {
                            head = $"while ({HlslExpression.Not(exit)})";
                            inside.RemoveAt(0);
                        }
                        // the compiler tries to unroll these without it
                        if (code.GetRange(i, flow.EndOf(i) - i).Exists(x => UsesGradients(x.Opcode)))
                            body.Add(new Statement { Text = "[loop]" });
                        body.Add(new Statement { Text = head, Body = inside });
                        i = flow.EndOf(i);
                        break;
                    case DxbcOpcode.Switch:
                        body.Add(new Statement { Text = $"switch ({Read(instruction, 0, First, HlslType.Int)})", Body = WriteCases(i) });
                        i = flow.EndOf(i);
                        break;
                    case DxbcOpcode.Break:
                        body.Add(new Statement { Text = "break;" });
                        break;
                    case DxbcOpcode.Continue:
                        body.Add(new Statement { Text = "continue;" });
                        break;
                    case DxbcOpcode.BreakC:
                        var stop = Test(instruction);
                        body.Add(new Statement { Text = $"if ({stop}) break;", ExitCondition = stop });
                        break;
                    case DxbcOpcode.ContinueC:
                        body.Add(new Statement { Text = $"if ({Test(instruction)}) continue;" });
                        break;
                    case DxbcOpcode.Discard:
                        var test = Test(instruction);
                        body.Add(new Statement { Text = test is HlslLiteral literal && literal.Bits[0] != 0 ? "discard;" : $"if ({test}) discard;" });
                        break;
                    case DxbcOpcode.Ret:
                    case DxbcOpcode.RetC:
                        var isEnd = i == code.Count - 1;
                        if (IsPatchPhase && !isEnd)
                            throw new NotSupportedException("A phase of the hull shader returns early");
                        var hasOutput = ReturnsOutput && OutputElements.Count > 0;
                        if (isEnd && !hasOutput)
                            break;
                        var text = hasOutput ? "return o;" : "return;";
                        body.Add(new Statement { Text = instruction.Opcode == DxbcOpcode.Ret ? text : $"if ({Test(instruction)}) {text}" });
                        break;
                    case DxbcOpcode.Nop:
                        break;
                    default:
                        i = WriteInstruction(i, end, body);
                        break;
                }
            }
        }

        private List<Statement> WriteCases(int start)
        {
            var cases = new List<Statement>();
            for (var i = start + 1; i < flow.EndOf(start); i++)
            {
                var next = i + 1;
                while (next < flow.EndOf(start) && !(code[next].Opcode is DxbcOpcode.Case or DxbcOpcode.Default && flow.Block[next] == flow.Block[i]))
                    next++;
                var inside = new List<Statement>();
                WriteBlock(i + 1, next, inside);
                cases.Add(new Statement { Text = code[i].Opcode == DxbcOpcode.Default ? "default:" : $"case {Read(code[i], 0, First, HlslType.Int)}:", Body = inside });
                i = next - 1;
            }
            return cases;
        }

        private static readonly int[] First = { 0 };

        private HlslExpression Test(DxbcInstruction instruction)
        {
            var value = Read(instruction, 0, First, HlslType.Bool);
            return instruction.TestNonZero ? value : HlslExpression.Not(value);
        }

        private int count;
        private string NextName() => program.UniqueName($"r{count++}");

        private void Print(List<Statement> statements, int depth)
        {
            var indent = new string(' ', depth * 4);
            for (var i = 0; i < statements.Count; i++)
            {
                var statement = statements[i];
                output.Append(indent).Append(statement.Text).Append('\n');
                if (statement.Body == null)
                    continue;
                if (statement.Text.EndsWith(':'))
                {
                    Print(statement.Body, depth + 1);
                    continue;
                }
                var body = statement.Body;
                while (statement.Text == "else" && body[0].Body != null && body[0].Text.StartsWith("if (") && (body.Count == 1 || body.Count == 2 && body[1].Text == "else"))
                {
                    output.Length--;
                    output.Append(' ').Append(body[0].Text).Append('\n');
                    if (body.Count == 1)
                    {
                        body = body[0].Body;
                        break;
                    }
                    output.Append(indent).Append("{\n");
                    Print(body[0].Body, depth + 1);
                    output.Append(indent).Append("}\n").Append(indent).Append("else\n");
                    body = body[1].Body;
                }
                output.Append(indent).Append("{\n");
                Print(body, depth + 1);
                output.Append(indent).Append("}\n");
            }
        }

        private int WriteInstruction(int i, int end, List<Statement> body)
        {
            var instruction = code[i];
            if (WriteWithoutResult(instruction, body))
                return i;

            if (FindRun(i, end) is { } run)
            {
                Assign(i, code[i].Operands[0], run.Components, run.Value, body, TargetOf(i)?.Key as HlslVariable);
                return run.End - 1;
            }

            // all values are read before any of them changes
            var results = new List<(DxbcOperand Destination, int[] Components, HlslExpression Value)>();
            for (var d = 0; d < HlslFlow.DestinationCount(instruction.Opcode); d++)
            {
                var destination = instruction.Operands[d];
                if (destination.Type == DxbcOperandType.Null)
                    continue;
                foreach (var components in Split(destination))
                {
                    if (destination.Type == DxbcOperandType.Temp && flow.VariableAt(destination, components[0]).Uses.Count == 0 && !HasEffect(instruction.Opcode))
                        continue;
                    var value = Evaluate(instruction, d, components, body);
                    if (instruction.Saturate)
                        value = new HlslCall("saturate", HlslType.Float, true, value.As(HlslType.Float));
                    results.Add((destination, components, value));
                }
            }
            while (results.Count > 0)
            {
                var next = results.FindIndex(x => results.TrueForAll(y => y.Value == x.Value || !IsRead(y.Value, x.Destination, x.Components)));
                if (next < 0)
                {
                    next = 0;
                    var (destination, components, value) = results[0];
                    var kept = new HlslVariable { Name = NextName(), Type = value.Type, Slots = Enumerable.Range(0, value.Size).ToArray() };
                    body.Add(new Statement { Text = $"{HlslExpression.NameOf(kept.Type, kept.Size)} {kept.Name} = {value};" });
                    results.RemoveAt(0);
                    results.Add((destination, components, new HlslReference(kept, kept.Slots)));
                    continue;
                }
                Assign(i, results[next].Destination, results[next].Components, results[next].Value, body);
                results.RemoveAt(next);
            }
            return i;
        }

        private IEnumerable<int[]> Split(DxbcOperand destination)
        {
            var components = HlslFlow.PositionsOf(destination.Mask);
            return destination.Type == DxbcOperandType.Temp ? components.GroupBy(x => flow.VariableAt(destination, x)).Select(x => x.ToArray()) : new[] { components };
        }

        private static bool UsesGradients(DxbcOpcode opcode) => opcode is DxbcOpcode.Sample or DxbcOpcode.SampleB or DxbcOpcode.SampleC or DxbcOpcode.Lod
            or DxbcOpcode.DerivRtx or DxbcOpcode.DerivRty or >= DxbcOpcode.DerivRtxCoarse and <= DxbcOpcode.DerivRtyFine;

        private bool IsRead(HlslExpression value, DxbcOperand destination, int[] components) => destination.Type switch
        {
            DxbcOperandType.Temp => value.All.Any(x => x is HlslReference reference && reference.Variable == flow.VariableAt(destination, components[0])),
            DxbcOperandType.IndexableTemp => value.All.Any(x => x is HlslAccess access && access.Name == arrays[destination.Register].Name),
            _ => false,
        };

        private void Assign(int i, DxbcOperand destination, int[] components, HlslExpression value, List<Statement> body, HlslVariable variable = null)
        {
            switch (destination.Type)
            {
                case DxbcOperandType.Temp:
                    variable ??= flow.VariableAt(destination, components[0]);
                    value = value.As(variable.Type);
                    if (variable.Definitions.Count == 1 && !variable.MayBeUnset)
                        variable.Definition = value;
                    var isOnly = variable.Definitions.Count == 1 && !variable.MayBeUnset && variable.Loops.Count == 0 && variable.Start == i;
                    if (isOnly && CanInline(variable, i, value))
                    {
                        variable.Value = value;
                        return;
                    }
                    if (isOnly && IsStable(value))
                        variable.Origin = value;
                    if (variable.Name == null)
                    {
                        variable.Name = NextName();
                        body.Add(new Statement { Text = $"{HlslExpression.NameOf(variable.Type, variable.Size)} {variable.Name} = {value};" });
                        return;
                    }
                    AddAssignment(new HlslReference(variable, Array.ConvertAll(components, variable.SlotOf)), value);
                    break;
                case DxbcOperandType.IndexableTemp:
                    var array = arrays[destination.Register];
                    value = value.Size == components.Length || value.Size == 1 ? value : value.Select(Enumerable.Range(0, components.Length).ToArray());
                    AddAssignment(new HlslAccess(array.Name, array.Type, 4, components, IndexOf(destination.Indices[1])), value.As(array.Type));
                    break;
                case DxbcOperandType.Output:
                    var position = destination.Indices[^1];
                    for (var c = 0; c < components.Length;)
                    {
                        var element = program.FindElement(OutputElements, position.Offset, components[c]);
                        var next = c;
                        while (next < components.Length && (element.Element.Mask & 1 << components[next]) != 0)
                            next++;
                        var target = ElementAccess(OutputPrefix + element.Name, element, components[c..next], position.Relative);
                        AddAssignment(target, value.Select(Enumerable.Range(c, next - c).ToArray()).As(element.Type));
                        c = next;
                    }
                    break;
                case DxbcOperandType.OutputDepth:
                case DxbcOperandType.OutputDepthGreaterEqual:
                case DxbcOperandType.OutputDepthLessEqual:
                case DxbcOperandType.OutputCoverageMask:
                    var isDepth = destination.Type != DxbcOperandType.OutputCoverageMask;
                    var system = program.FindElement(program.Code.Outputs, isDepth ? "SV_Depth" : "SV_Coverage") ?? throw new NotSupportedException($"{destination.Type} isn't in the signature");
                    AddAssignment(new HlslAccess("o." + system.Name, system.Type, 1, First), value.As(system.Type));
                    break;
                default:
                    throw new NotSupportedException($"Writing to {destination.Type} isn't supported");
            }

            void AddAssignment(HlslExpression target, HlslExpression result)
            {
                var name = target.ToString();
                if (result is HlslBinary { Operator: "+" or "-" or "*" or "/" or "|" or "&" } binary && binary.A.ToString() == name)
                    body.Add(new Statement { Text = $"{name} {binary.Operator}= {binary.B};" });
                else
                    body.Add(new Statement { Text = $"{name} = {result};" });
            }
        }

        private HlslExpression ElementAccess(string name, HlslElement element, int[] components, DxbcOperand relative, HlslExpression vertex = null, string prefix = null)
        {
            if (relative != null && element.ArraySize == 0)
                throw new NotSupportedException("Dynamic index in the inputs or outputs");
            if (element.ArraySize > 0)
                name += $"[{IndexOf((element.Element.Index, relative))}]";
            var values = Array.ConvertAll(components, x => x - element.First);
            return vertex == null ? new HlslAccess(name, element.Type, element.Size, values) : new HlslAccess(prefix, element.Type, element.Size, values, vertex, name);
        }

        private (int[] Components, HlslExpression Value, int End)? FindRun(int i, int end)
        {
            if (TargetOf(i) is not { } target)
                return null;
            var parts = new SortedDictionary<int, HlslExpression>();
            var next = i;
            var isLong = false;
            for (; next < end && parts.Count < target.Size; next++)
            {
                if (TargetOf(next) is not { } other || !Equals(other.Key, target.Key) || next > i && declared.ContainsKey(next))
                    break;
                var destination = code[next].Operands[0];
                var components = HlslFlow.PositionsOf(destination.Mask);
                if (components.Any(parts.ContainsKey))
                    break;
                var value = Evaluate(code[next], 0, components, null);
                if (IsRead(value, destination, components))
                    break;
                if (code[next].Saturate)
                    value = new HlslCall("saturate", HlslType.Float, true, value.As(HlslType.Float));
                isLong |= value.Weight > 3;
                for (var c = 0; c < components.Length; c++)
                    parts.Add(components[c], value.As(target.Type).Select(c));
            }
            if (next < i + 2)
                return null;
            var vector = HlslVector.Create(parts.Values.ToList());
            return isLong && vector is HlslVector ? null : (parts.Keys.ToArray(), vector, next);
        }

        private (object Key, HlslType Type, int Size)? TargetOf(int i)
        {
            var instruction = code[i];
            if (HlslFlow.DestinationCount(instruction.Opcode) != 1 || HasEffect(instruction.Opcode) || !HasOnlyValue(instruction.Opcode))
                return null;
            var destination = instruction.Operands[0];
            var components = HlslFlow.PositionsOf(destination.Mask);
            if (destination.Type == DxbcOperandType.Temp)
            {
                var variable = flow.VariableAt(destination, components[0]);
                return variable.Uses.Count > 0 && components.Length < variable.Size && Array.TrueForAll(components, x => flow.VariableAt(destination, x) == variable)
                    ? (variable, variable.Type, variable.Size) : null;
            }
            if (destination.Type != DxbcOperandType.Output || destination.Indices[^1].Relative != null)
                return null;
            var element = program.FindElement(OutputElements, destination.Indices[^1].Offset, components[0]);
            return components.Length < element.Size && Array.TrueForAll(components, x => (element.Element.Mask & 1 << x) != 0) ? (element, element.Type, element.Size) : null;
        }

        private static bool HasOnlyValue(DxbcOpcode opcode) => opcode is not (DxbcOpcode.ResInfo or DxbcOpcode.BufInfo or DxbcOpcode.SampleInfo);

        private bool IsFilledBy(int i, int end, HlslVariable variable)
        {
            if (!variable.Definitions.Contains(i) || variable.Uses.Exists(x => x.Instruction == i))
                return false;
            var written = 0;
            for (var d = 0; d < HlslFlow.DestinationCount(code[i].Opcode); d++)
            {
                var destination = code[i].Operands[d];
                if (destination.Type == DxbcOperandType.Temp)
                    written += HlslFlow.PositionsOf(destination.Mask).Count(x => flow.VariableAt(destination, x) == variable);
            }
            return written == variable.Size || TargetOf(i)?.Key == variable && FindRun(i, end)?.Components.Length == variable.Size;
        }

        private static bool HasEffect(DxbcOpcode opcode) => opcode is >= DxbcOpcode.ImmAtomicAlloc and <= DxbcOpcode.ImmAtomicUMin;

        private static bool WritesMemory(DxbcOpcode opcode) => HasEffect(opcode) || opcode is DxbcOpcode.StoreRaw or DxbcOpcode.StoreStructured or DxbcOpcode.StoreUavTyped or DxbcOpcode.Sync
            or >= DxbcOpcode.AtomicAnd and <= DxbcOpcode.AtomicUMin;

        private static bool IsStable(HlslExpression value) => value.All.All(x => x switch
        {
            HlslReference reference => reference.Variable.Definitions.Count == 1 && !reference.Variable.MayBeUnset && reference.Variable.Loops.Count == 0,
            HlslAccess access => !access.IsMemory,
            HlslCall call => !call.IsMemory,
            _ => true,
        });

        private bool CanInline(HlslVariable variable, int i, HlslExpression value)
        {
            var source = value is HlslUnary { Operator: "-" } negated ? negated.Value : value;
            var isSimple = source is HlslLiteral or HlslReference || source is HlslAccess { Index: null or HlslLiteral or HlslReference };
            if (isSimple && IsStable(value))
                return true;
            if (HasEffect(code[i].Opcode) || variable.Uses.Count != 1)
                return false;
            var (use, operand) = variable.Uses[0];
            if (flow.Region[use] != flow.Region[i] || value.Weight > MaxWeight || !isSimple && ReadsTwice(code[use], operand))
                return false;
            for (var j = i + 1; j < use; j++)
            {
                if (!WritesMemory(code[j].Opcode) && !Array.Exists(code[j].Operands, x => x.Type == DxbcOperandType.IndexableTemp))
                    continue;
                if (value.All.Any(x => x is HlslAccess { IsMemory: true } or HlslCall { IsMemory: true }))
                    return false;
            }
            return !value.All.Any(x => x is HlslReference reference && reference.Variable.Definitions.Exists(d => d >= i && d < use));
        }

        private static bool ReadsTwice(DxbcInstruction instruction, DxbcOperand operand)
        {
            switch (instruction.Opcode)
            {
                case DxbcOpcode.SwapC:
                case DxbcOpcode.UAddC:
                case DxbcOpcode.USubB:
                case DxbcOpcode.FirstBitHi:
                case DxbcOpcode.FirstBitSHi:
                case DxbcOpcode.Bfi:
                case DxbcOpcode.IBfe:
                    return true;
                case DxbcOpcode.UDiv:
                case DxbcOpcode.SinCos:
                    return instruction.Operands[0].Type != DxbcOperandType.Null && instruction.Operands[1].Type != DxbcOperandType.Null;
                case DxbcOpcode.LdStructured:
                case DxbcOpcode.StoreStructured:
                    return operand != instruction.Operands[^1] || instruction.Opcode == DxbcOpcode.LdStructured;
                default:
                    return false;
            }
        }
    }
}
