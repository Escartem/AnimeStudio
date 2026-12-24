using System;
using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.Shaders
{
    // registers are reused for unrelated values, this finds which writes each read can see and makes a variable of each group
    internal sealed class HlslFlow
    {
        private readonly List<DxbcInstruction> code;
        private readonly int size;

        public readonly int[] Block;
        public readonly int[] Region;
        public readonly List<(int Parent, int Owner)> Blocks = new() { (-1, -1) };
        private readonly int[] end;
        private readonly int[] middle;

        private readonly List<(DxbcOperand Operand, int[] Positions)>[] reads;
        private readonly List<DxbcOperand>[] writes;
        private readonly ulong[][] live;

        private readonly List<(int Instruction, int Slot)> definitions = new();
        private readonly HashSet<int> unset = new();
        private readonly List<(int Definition, int Loop)> carried = new();
        private readonly List<int> parents = new();
        private readonly int[][] seen;

        public readonly List<HlslVariable> Variables = new();
        private readonly Dictionary<int, HlslVariable> variableOf = new();

        public HlslFlow(List<DxbcInstruction> code, HlslProgram program)
        {
            this.code = code;
            Block = new int[code.Count];
            Region = new int[code.Count];
            end = new int[code.Count];
            middle = new int[code.Count];
            FindBlocks();

            seen = new int[program.Code.OperandCount][];
            reads = new List<(DxbcOperand, int[])>[code.Count];
            writes = new List<DxbcOperand>[code.Count];
            var registers = 0;
            for (var i = 0; i < code.Count; i++)
            {
                (reads[i], writes[i]) = Collect(code[i], program);
                foreach (var operand in reads[i].Select(x => x.Operand).Concat(writes[i]))
                    registers = Math.Max(registers, operand.Register + 1);
            }
            size = registers * 4;
            live = FindLive();
            FindDefinitions();
            MakeVariables();
        }

        public HlslVariable VariableAt(DxbcOperand operand, int component) => variableOf[Root(seen[operand.Id][component])];

        private void FindBlocks()
        {
            var open = new Stack<int>();
            var block = 0;
            var region = 0;
            for (var i = 0; i < code.Count; i++)
            {
                middle[i] = -1;
                Region[i] = region;
                switch (code[i].Opcode)
                {
                    case DxbcOpcode.If:
                    case DxbcOpcode.Loop:
                    case DxbcOpcode.Switch:
                        Block[i] = block;
                        open.Push(i);
                        block = Open(block, i);
                        break;
                    case DxbcOpcode.Else:
                        middle[open.Peek()] = i;
                        Block[i] = Blocks[block].Parent;
                        block = Open(Block[i], open.Peek());
                        break;
                    case DxbcOpcode.Case:
                    case DxbcOpcode.Default:
                        if (Blocks[block].Owner != open.Peek())
                            block = Blocks[block].Parent;
                        Block[i] = block;
                        if (code[i].Opcode == DxbcOpcode.Default)
                            middle[open.Peek()] = i;
                        block = Open(block, i);
                        break;
                    case DxbcOpcode.EndIf:
                    case DxbcOpcode.EndLoop:
                    case DxbcOpcode.EndSwitch:
                        var start = open.Pop();
                        block = Block[i] = Block[start];
                        end[start] = i;
                        end[i] = start;
                        if (middle[start] >= 0 && code[start].Opcode == DxbcOpcode.If)
                            end[middle[start]] = i;
                        break;
                    default:
                        Block[i] = block;
                        if (!IsControl(code[i].Opcode))
                            continue;
                        break;
                }
                region++;
            }

            int Open(int parent, int owner)
            {
                Blocks.Add((parent, owner));
                return Blocks.Count - 1;
            }
        }

        public static bool IsControl(DxbcOpcode opcode) => opcode is DxbcOpcode.If or DxbcOpcode.Else or DxbcOpcode.EndIf or DxbcOpcode.Loop or DxbcOpcode.EndLoop
            or DxbcOpcode.Switch or DxbcOpcode.Case or DxbcOpcode.Default or DxbcOpcode.EndSwitch or DxbcOpcode.Break or DxbcOpcode.BreakC
            or DxbcOpcode.Continue or DxbcOpcode.ContinueC or DxbcOpcode.Ret or DxbcOpcode.RetC;

        public int EndOf(int instruction) => end[instruction];
        public int ElseOf(int instruction) => middle[instruction];

        public int StatementIn(int block, int instruction)
        {
            while (Block[instruction] != block)
                instruction = Blocks[Block[instruction]].Owner;
            return instruction;
        }

        private bool IsInside(int block, int parent)
        {
            for (; block >= 0; block = Blocks[block].Parent)
            {
                if (block == parent)
                    return true;
            }
            return false;
        }

        private static readonly int[][] positionsOf = Enumerable.Range(0, 16).Select(mask => Enumerable.Range(0, 4).Where(x => (mask & 1 << x) != 0).ToArray()).ToArray();
        public static int[] PositionsOf(int mask) => positionsOf[mask & 0xF];
        private static int[] First(int count) => positionsOf[(1 << count) - 1];

        public static int DestinationCount(DxbcOpcode opcode)
        {
            switch (opcode)
            {
                case DxbcOpcode.SinCos:
                case DxbcOpcode.UDiv:
                case DxbcOpcode.IMul:
                case DxbcOpcode.UMul:
                case DxbcOpcode.UAddC:
                case DxbcOpcode.USubB:
                case DxbcOpcode.SwapC:
                    return 2;
                case DxbcOpcode.Discard:
                case DxbcOpcode.Call:
                case DxbcOpcode.CallC:
                case DxbcOpcode.Label:
                case DxbcOpcode.Emit:
                case DxbcOpcode.Cut:
                case DxbcOpcode.EmitThenCut:
                case DxbcOpcode.EmitStream:
                case DxbcOpcode.CutStream:
                case DxbcOpcode.EmitThenCutStream:
                case DxbcOpcode.Nop:
                case DxbcOpcode.Sync:
                case DxbcOpcode.StoreRaw:
                case DxbcOpcode.StoreStructured:
                case DxbcOpcode.StoreUavTyped:
                case >= DxbcOpcode.AtomicAnd and <= DxbcOpcode.AtomicUMin:
                    return 0;
                default:
                    return IsControl(opcode) ? 0 : 1;
            }
        }

        public static int WrittenBy(DxbcInstruction instruction)
        {
            var mask = 0;
            for (var i = 0; i < DestinationCount(instruction.Opcode); i++)
            {
                if (instruction.Operands[i].Type != DxbcOperandType.Null)
                    mask |= instruction.Operands[i].Mask;
            }
            return mask;
        }

        public static int[] PositionsRead(DxbcInstruction instruction, int index, HlslProgram program)
        {
            var written = PositionsOf(WrittenBy(instruction));
            HlslResource Resource(int operand) => program.Resource(instruction.Operands[operand]);
            switch (instruction.Opcode)
            {
                case DxbcOpcode.Dp2:
                    return First(2);
                case DxbcOpcode.Dp3:
                    return First(3);
                case DxbcOpcode.Dp4:
                    return First(4);
                case DxbcOpcode.Sample:
                case DxbcOpcode.SampleB:
                case DxbcOpcode.SampleC:
                case DxbcOpcode.SampleCLz:
                case DxbcOpcode.SampleL:
                case DxbcOpcode.Gather4:
                case DxbcOpcode.Gather4C:
                    return First(index == 1 ? Resource(2).CoordinateSize : 1);
                case DxbcOpcode.SampleD:
                    return First(index == 1 ? Resource(2).CoordinateSize : Resource(2).GradientSize);
                case DxbcOpcode.Lod:
                    return First(Resource(2).GradientSize);
                case DxbcOpcode.Gather4Po:
                case DxbcOpcode.Gather4PoC:
                    return First(index == 1 ? Resource(3).CoordinateSize : index == 2 ? 2 : 1);
                case DxbcOpcode.Ld:
                    var coordinates = Resource(2).CoordinateSize;
                    return Resource(2).Dimension == DxbcDimension.Buffer ? First(1) : First(coordinates).Append(3).ToArray();
                case DxbcOpcode.LdMs:
                    return First(index == 1 ? Resource(2).CoordinateSize : 1);
                case DxbcOpcode.LdUavTyped:
                    return First(Resource(2).CoordinateSize);
                case DxbcOpcode.StoreUavTyped:
                    return First(index == 1 ? Resource(0).CoordinateSize : 4);
                case DxbcOpcode.StoreRaw:
                case DxbcOpcode.StoreStructured:
                    return index == instruction.Operands.Length - 1 ? PositionsOf(instruction.Operands[0].Mask) : First(1);
                case >= DxbcOpcode.AtomicAnd and <= DxbcOpcode.AtomicUMin:
                    return First(index == 1 ? AddressSize(Resource(0)) : 1);
                case >= DxbcOpcode.ImmAtomicIAdd and <= DxbcOpcode.ImmAtomicUMin:
                    return First(index == 2 ? AddressSize(Resource(1)) : 1);
                case DxbcOpcode.ResInfo:
                case DxbcOpcode.LdRaw:
                case DxbcOpcode.LdStructured:
                case DxbcOpcode.SamplePos:
                case DxbcOpcode.If:
                case DxbcOpcode.BreakC:
                case DxbcOpcode.ContinueC:
                case DxbcOpcode.RetC:
                case DxbcOpcode.Switch:
                case DxbcOpcode.Discard:
                    return First(1);
                case DxbcOpcode.EvalSampleIndex when index == 2:
                    return First(1);
                case DxbcOpcode.EvalSnapped when index == 2:
                    return First(2);
                default:
                    return written;
            }
        }

        private static int AddressSize(HlslResource resource) => resource.Dimension == DxbcDimension.StructuredBuffer ? 2 : resource.CoordinateSize;

        private static (List<(DxbcOperand, int[])>, List<DxbcOperand>) Collect(DxbcInstruction instruction, HlslProgram program)
        {
            var reads = new List<(DxbcOperand, int[])>();
            var writes = new List<DxbcOperand>();
            var destinations = DestinationCount(instruction.Opcode);
            for (var i = 0; i < instruction.Operands.Length; i++)
            {
                var operand = instruction.Operands[i];
                AddIndices(operand);
                if (operand.Type != DxbcOperandType.Temp)
                    continue;
                if (i < destinations)
                    writes.Add(operand);
                else
                    reads.Add((operand, PositionsRead(instruction, i, program)));
            }
            return (reads, writes);

            void AddIndices(DxbcOperand operand)
            {
                foreach (var (_, relative) in operand.Indices)
                {
                    if (relative == null)
                        continue;
                    AddIndices(relative);
                    if (relative.Type == DxbcOperandType.Temp)
                        reads.Add((relative, First(1)));
                }
            }
        }

        // values that are still used later

        private IEnumerable<int> Next(int i)
        {
            switch (code[i].Opcode)
            {
                case DxbcOpcode.If:
                    yield return i + 1;
                    yield return (middle[i] >= 0 ? middle[i] : end[i]) + 1;
                    break;
                case DxbcOpcode.Else:
                    yield return end[i];
                    break;
                case DxbcOpcode.EndLoop:
                    yield return end[i];
                    break;
                case DxbcOpcode.Break:
                    yield return end[LoopOf(i, true)] + 1;
                    break;
                case DxbcOpcode.BreakC:
                    yield return i + 1;
                    yield return end[LoopOf(i, true)] + 1;
                    break;
                case DxbcOpcode.Continue:
                    yield return LoopOf(i, false);
                    break;
                case DxbcOpcode.ContinueC:
                    yield return i + 1;
                    yield return LoopOf(i, false);
                    break;
                case DxbcOpcode.Switch:
                    for (var j = i + 1; j < end[i]; j++)
                    {
                        if (code[j].Opcode is DxbcOpcode.Case or DxbcOpcode.Default && Blocks[Block[j]].Owner == i)
                            yield return j;
                    }
                    if (middle[i] < 0)
                        yield return end[i];
                    break;
                case DxbcOpcode.Ret:
                    break;
                default:
                    yield return i + 1;
                    break;
            }
        }

        private int LoopOf(int instruction, bool orSwitch)
        {
            for (var block = Block[instruction]; block > 0; block = Blocks[block].Parent)
            {
                var owner = Blocks[block].Owner;
                if (code[owner].Opcode == DxbcOpcode.Loop || orSwitch && code[owner].Opcode == DxbcOpcode.Switch)
                    return owner;
            }
            throw new NotSupportedException("Break outside of a loop");
        }

        private ulong[][] FindLive()
        {
            var words = (size + 63) / 64;
            var result = new ulong[code.Count + 1][];
            for (var i = 0; i <= code.Count; i++)
                result[i] = new ulong[words];
            var current = new ulong[words];
            for (var changed = true; changed;)
            {
                changed = false;
                for (var i = code.Count - 1; i >= 0; i--)
                {
                    result[i + 1].CopyTo(current, 0);
                    if (IsControl(code[i].Opcode))
                    {
                        Array.Clear(current);
                        foreach (var next in Next(i))
                        {
                            for (var w = 0; w < words; w++)
                                current[w] |= result[next][w];
                        }
                    }
                    foreach (var operand in writes[i])
                    {
                        foreach (var component in PositionsOf(operand.Mask))
                            current[Slot(operand, component) / 64] &= ~(1ul << (Slot(operand, component) % 64));
                    }
                    foreach (var (operand, positions) in reads[i])
                    {
                        foreach (var position in positions)
                            current[Slot(operand, operand.Swizzle[position]) / 64] |= 1ul << (Slot(operand, operand.Swizzle[position]) % 64);
                    }
                    if (!current.AsSpan().SequenceEqual(result[i]))
                    {
                        current.CopyTo(result[i], 0);
                        changed = true;
                    }
                }
            }
            return result;
        }

        private static int Slot(DxbcOperand operand, int component) => operand.Register * 4 + component;
        private bool IsLive(int instruction, int slot) => (live[instruction][slot / 64] & 1ul << (slot % 64)) != 0;

        // which writes reach each read

        private int Root(int definition)
        {
            while (parents[definition] != definition)
                definition = parents[definition] = parents[parents[definition]];
            return definition;
        }

        private void Join(int a, int b) => parents[Root(a)] = Root(b);

        private int Define(int instruction, int slot)
        {
            definitions.Add((instruction, slot));
            parents.Add(parents.Count);
            return parents.Count - 1;
        }

        private void FindDefinitions()
        {
            var state = NewState();
            var arriving = new Dictionary<int, int[]>();
            var starts = new Dictionary<int, int[]>();
            for (var i = 0; i < code.Count; i++)
            {
                if (arriving.Remove(i, out var other))
                    state = state == null ? other : Merge(state, other, i);
                state ??= NewState();

                var opcode = code[i].Opcode;
                if (opcode == DxbcOpcode.Loop)
                {
                    foreach (var slot in Enumerable.Range(i, end[i] - i).SelectMany(x => writes[x]).SelectMany(x => PositionsOf(x.Mask).Select(c => Slot(x, c))).Distinct())
                    {
                        if (!IsLive(i, slot))
                            continue;
                        var definition = Define(-1, slot);
                        if (state[slot] >= 0)
                            Join(definition, state[slot]);
                        else
                            unset.Add(definition);
                        state[slot] = definition;
                        carried.Add((definition, i));
                    }
                    starts[i] = (int[])state.Clone();
                }

                foreach (var (operand, positions) in reads[i])
                {
                    var found = new[] { -1, -1, -1, -1 };
                    foreach (var position in positions)
                    {
                        var component = operand.Swizzle[position];
                        var slot = Slot(operand, component);
                        if (state[slot] < 0)
                            unset.Add(state[slot] = Define(-1, slot));
                        found[component] = state[slot];
                    }
                    seen[operand.Id] = found;
                }
                foreach (var operand in writes[i])
                {
                    var found = new[] { -1, -1, -1, -1 };
                    foreach (var component in PositionsOf(operand.Mask))
                        found[component] = state[Slot(operand, component)] = Define(i, Slot(operand, component));
                    seen[operand.Id] = found;
                }

                switch (opcode)
                {
                    case DxbcOpcode.If when middle[i] >= 0:
                        starts[i] = (int[])state.Clone();
                        break;
                    case DxbcOpcode.If:
                        Arrive(end[i], state);
                        break;
                    case DxbcOpcode.Else:
                        Arrive(end[i], state);
                        state = starts[Array.IndexOf(middle, i)];
                        break;
                    case DxbcOpcode.EndLoop:
                        Repeat(end[i], state);
                        state = null;
                        break;
                    case DxbcOpcode.Break:
                        Arrive(end[LoopOf(i, true)] + 1, state);
                        state = null;
                        break;
                    case DxbcOpcode.BreakC:
                        Arrive(end[LoopOf(i, true)] + 1, state);
                        break;
                    case DxbcOpcode.Continue:
                        Repeat(LoopOf(i, false), state);
                        state = null;
                        break;
                    case DxbcOpcode.ContinueC:
                        Repeat(LoopOf(i, false), state);
                        break;
                    case DxbcOpcode.Switch:
                        foreach (var next in Next(i))
                            Arrive(next, state);
                        state = null;
                        break;
                    case DxbcOpcode.Ret:
                        state = null;
                        break;
                }
            }

            void Arrive(int target, int[] from)
            {
                var copy = (int[])from.Clone();
                arriving[target] = arriving.TryGetValue(target, out var before) ? Merge(before, copy, target) : copy;
            }

            void Repeat(int loop, int[] from)
            {
                var start = starts[loop];
                for (var slot = 0; slot < size; slot++)
                {
                    if (start[slot] < 0 || start[slot] == from[slot] || !IsLive(loop, slot))
                        continue;
                    if (from[slot] >= 0)
                        Join(start[slot], from[slot]);
                }
            }
        }

        private int[] NewState()
        {
            var state = new int[size];
            Array.Fill(state, -1);
            return state;
        }

        private int[] Merge(int[] a, int[] b, int target)
        {
            for (var slot = 0; slot < size; slot++)
            {
                if (a[slot] == b[slot])
                    continue;
                if (!IsLive(target, slot))
                    a[slot] = -1;
                else if (a[slot] >= 0 && b[slot] >= 0)
                    Join(a[slot], b[slot]);
                else
                    unset.Add(a[slot] = Math.Max(a[slot], b[slot]));
            }
            return a;
        }

        // joins the components that are used together and have the same type
        public void Group()
        {
            var types = variableOf.ToDictionary(x => x.Key, x => x.Value.Type);
            void Join(int a, int b)
            {
                var (x, y) = (Root(a), Root(b));
                if (x == y || types[x] != types[y] && types[x] != HlslType.Unknown && types[y] != HlslType.Unknown)
                    return;
                var type = types[x] == HlslType.Unknown ? types[y] : types[x];
                this.Join(x, y);
                types[Root(x)] = type;
            }

            bool IsUsedOnce(int root) => variableOf[root].Uses.Count == 1 && variableOf[root].Definitions.Count == 1;
            var together = reads.SelectMany(x => x).Select(x => seen[x.Operand.Id].Where(d => d >= 0).ToArray())
                .Where(x => x.Length > 1 && !x.Select(Root).Distinct().All(IsUsedOnce)).ToList();
            together.InsertRange(0, writes.SelectMany(x => x).Select(x => seen[x.Id].Where(d => d >= 0).ToArray()));
            foreach (var group in together)
            {
                for (var i = 0; i < group.Length; i++)
                {
                    for (var j = i + 1; j < group.Length; j++)
                        Join(group[i], group[j]);
                }
            }

            MakeVariables();
            foreach (var (root, variable) in variableOf)
                variable.Type = types[root] == HlslType.Unknown ? HlslType.Float : types[root];
            FindStarts();
        }

        private void MakeVariables()
        {
            Variables.Clear();
            variableOf.Clear();
            for (var i = 0; i < definitions.Count; i++)
            {
                var root = Root(i);
                if (!variableOf.TryGetValue(root, out var variable))
                {
                    variableOf.Add(root, variable = new HlslVariable { Id = Variables.Count, Slots = Array.Empty<int>() });
                    Variables.Add(variable);
                }
                var component = definitions[i].Slot % 4;
                if (!variable.Slots.Contains(component))
                    variable.Slots = variable.Slots.Append(component).Order().ToArray();
                variable.MayBeUnset |= unset.Contains(i);
                if (definitions[i].Instruction >= 0 && (variable.Definitions.Count == 0 || variable.Definitions[^1] != definitions[i].Instruction))
                    variable.Definitions.Add(definitions[i].Instruction);
            }
            foreach (var (definition, loop) in carried)
                variableOf[Root(definition)].Loops.Add(loop);
            for (var i = 0; i < code.Count; i++)
            {
                foreach (var (operand, _) in reads[i])
                {
                    foreach (var definition in seen[operand.Id])
                    {
                        if (definition < 0)
                            continue;
                        var uses = variableOf[Root(definition)].Uses;
                        if (uses.Count == 0 || uses[^1].Operand != operand)
                            uses.Add((i, operand));
                    }
                }
            }
        }

        private void FindStarts()
        {
            foreach (var variable in Variables)
            {
                var places = variable.Definitions.Concat(variable.Uses.Select(x => x.Instruction)).ToList();
                if (places.Count == 0)
                    continue;
                var block = Block[places[0]];
                while (!places.TrueForAll(x => IsInside(Block[x], block)) || variable.Loops.Exists(x => IsInside(block, BlockOfLoop(x))))
                    block = Blocks[block].Parent;
                while (block > 0 && code[Blocks[block].Owner].Opcode == DxbcOpcode.Switch)
                    block = Blocks[block].Parent;
                variable.Start = places.Min(x => StatementIn(block, x));
            }
        }

        private int BlockOfLoop(int loop) => Blocks.FindIndex(x => x.Owner == loop);
    }
}
