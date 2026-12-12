using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio.Shaders
{
    internal sealed class HlslConstantBuffer
    {
        private const int RegisterSize = 16;

        private readonly HlslProgram program;
        private readonly string name;
        private readonly int register;
        private readonly int size;
        private readonly bool isArray;
        private readonly List<(ShaderVariable Variable, string Name)> variables = new();
        private readonly List<(ShaderStructure Structure, string Name)> structures = new();
        private readonly SortedDictionary<int, (string Name, int Size)> others = new();

        public HlslConstantBuffer(HlslProgram program, int register, int size, ShaderConstantBuffer buffer, bool isArray)
        {
            this.program = program;
            this.register = register;
            this.size = size;
            this.isArray = isArray || buffer == null;
            name = program.UniqueName(buffer?.Name.TrimStart('$') ?? $"cb{register}");
            if (this.isArray)
                return;
            foreach (var variable in buffer.Variables.GroupBy(x => (x.Name, x.Offset)).Select(x => x.First()).OrderBy(x => x.Offset))
            {
                if (variable.Size is >= 1 and <= 4 && variable.Offset < size * RegisterSize)
                    variables.Add((variable, program.UniqueName(variable.Name)));
            }
            foreach (var structure in buffer.Structures.GroupBy(x => x.Name).Select(x => x.First()).OrderBy(x => x.Offset))
            {
                if (structure.Size > 0 && structure.Offset < size * RegisterSize)
                    structures.Add((structure, program.UniqueName(structure.Name)));
            }
        }

        // isTypeOnly: before the variables have their values, an index can't be checked yet
        public HlslExpression Read(int index, HlslExpression relative, int[] components, bool isTypeOnly = false)
        {
            if (isArray)
                return new HlslAccess(name, HlslType.Float, 4, components, Offset(relative, index));
            var parts = new List<HlslExpression>();
            foreach (var component in components)
            {
                var part = Find(index * RegisterSize + component * 4, relative, isTypeOnly);
                if (part == null && relative != null)
                    return null;
                parts.Add(part ?? AddOther(index, component));
            }
            var type = parts.TrueForAll(x => x.Type == parts[0].Type) ? parts[0].Type : HlslType.Float;
            return HlslVector.Create(parts.ConvertAll(x => x.As(type)));
        }

        private HlslExpression Find(int offset, HlslExpression relative, bool isTypeOnly = false)
        {
            foreach (var (variable, text) in variables)
            {
                if (Find(variable, text, offset - variable.Offset, offset, relative, isTypeOnly) is { } value)
                    return value;
            }
            foreach (var (structure, text) in structures)
            {
                var inside = offset - structure.Offset;
                if (inside < 0 || inside >= structure.Size * Math.Max(structure.ArraySize, 1))
                    continue;
                if (relative != null && structure.ArraySize == 0)
                    return null;
                if (relative != null && !isTypeOnly && structure.Members.Exists(x => x.ArraySize > 0 || x.Columns > 1) && !IsMultiple(relative, structure.Size / RegisterSize))
                    return null;
                var index = structure.ArraySize > 0 ? Offset(Divide(relative, structure.Size / RegisterSize), inside / structure.Size) : null;
                inside %= structure.Size;
                foreach (var member in structure.Members)
                {
                    if (Find(member, text, inside - member.Offset, inside, null, isTypeOnly, index, ".") is { } value)
                        return value;
                }
            }
            return null;
        }

        private static HlslExpression Find(ShaderVariable variable, string text, int inside, int offset, HlslExpression relative, bool isTypeOnly, HlslExpression parentIndex = null, string separator = null)
        {
            var isSimple = variable.Columns == 0 && variable.ArraySize == 0;
            if (inside < 0 || inside >= (isSimple ? variable.Size * 4 : variable.Registers * RegisterSize))
                return null;
            var component = (offset % RegisterSize - variable.Offset % RegisterSize) / 4;
            if (component < 0 || component >= variable.Size || relative != null && variable.ArraySize == 0)
                return null;
            var type = variable.Type switch
            {
                ShaderVariableType.Int or ShaderVariableType.Short or ShaderVariableType.Bool => HlslType.Int,
                ShaderVariableType.UInt => HlslType.Uint,
                _ => HlslType.Float,
            };

            var columns = Math.Max(variable.Columns, 1);
            var row = inside / RegisterSize;
            if (relative != null && !isTypeOnly && columns > 1 && !IsMultiple(relative, columns))
                return null;
            var index = variable.ArraySize > 0 ? Offset(Divide(relative, columns), row / columns) : null;
            var suffix = "";
            if (separator != null)
            {
                suffix = separator + Clean(variable.Name) + (index != null ? $"[{index}]" : "");
                index = parentIndex;
            }
            if (variable.Columns == 0)
                return new HlslAccess(text, type, variable.Size, new[] { component }, index, suffix);
            var column = row % columns;
            var letters = Enumerable.Range(0, 4).Select(x => $"_m{x}{column}").ToArray();
            return new HlslAccess(text, type, variable.Size, new[] { component }, index, suffix, letters) { Column = variable.Columns > 2 ? column : -1, Columns = variable.Columns };
        }

        private static string Clean(string text) => string.Concat(text.Substring(text.LastIndexOf('.') + 1).Select(x => char.IsAsciiLetterOrDigit(x) ? x : '_'));

        private HlslExpression AddOther(int index, int component)
        {
            var offset = index * RegisterSize + component * 4;
            foreach (var (start, (text, count)) in others)
            {
                if (offset >= start && offset < start + count * 4)
                    return new HlslAccess(text, HlslType.Float, count, new[] { (offset - start) / 4 });
            }
            var first = component;
            while (first > 0 && Find(index * RegisterSize + (first - 1) * 4, null) == null)
                first--;
            var last = component;
            while (last < 3 && Find(index * RegisterSize + (last + 1) * 4, null) == null)
                last++;
            var added = program.UniqueName($"{name}_c{index}{(first > 0 ? "_" + "xyzw"[first] : "")}");
            others.Add(index * RegisterSize + first * 4, (added, last - first + 1));
            return new HlslAccess(added, HlslType.Float, last - first + 1, new[] { component - first });
        }

        public static HlslExpression Offset(HlslExpression index, int offset)
        {
            if (index == null)
                return new HlslLiteral(HlslType.Int, (uint)offset);
            return offset == 0 ? index : HlslExpression.Binary("+", index, new HlslLiteral(index.Type, (uint)offset));
        }

        public static HlslExpression Divide(HlslExpression value, int divisor)
        {
            if (value == null || divisor <= 1)
                return value;
            return DivideExactly(value, divisor) ?? HlslExpression.Binary("/", value, new HlslLiteral(value.Type, (uint)divisor));
        }

        private static bool IsMultiple(HlslExpression value, int divisor, int depth = 8) => divisor <= 1 || value switch
        {
            HlslLiteral literal => literal.Bits[0] % divisor == 0,
            HlslReference { Size: 1, Variable.Definition: { } definition } reference => depth > 0 && IsMultiple(definition.Select(reference.Components), divisor, depth - 1),
            HlslCast cast => IsMultiple(cast.Value, divisor, depth),
            HlslConditional choice => IsMultiple(choice.A, divisor, depth) && IsMultiple(choice.B, divisor, depth),
            HlslBinary { Operator: "+" or "-" } sum => IsMultiple(sum.A, divisor, depth) && IsMultiple(sum.B, divisor, depth),
            HlslBinary { Operator: "*", B: HlslLiteral factor } => factor.Bits[0] % divisor == 0,
            HlslBinary { Operator: "<<", B: HlslLiteral shift } => (1L << (int)(shift.Bits[0] & 31)) % divisor == 0,
            _ => false,
        };

        private static HlslExpression DivideExactly(HlslExpression value, int divisor)
        {
            switch (value)
            {
                case HlslLiteral literal when literal.Bits[0] % divisor == 0:
                    return new HlslLiteral(literal.Type, literal.Bits[0] / (uint)divisor);
                case HlslReference { Size: 1, Variable.Origin: { } origin } reference:
                    return DivideExactly(origin.Select(reference.Components).As(value.Type), divisor);
                case HlslCast cast:
                    return DivideExactly(cast.Value, divisor)?.As(cast.Type);
                case HlslBinary { Operator: "+" } sum:
                    return DivideExactly(sum.A, divisor) is { } a && DivideExactly(sum.B, divisor) is { } b ? HlslExpression.Binary("+", a, b) : null;
                case HlslBinary { Operator: "*" or "<<", B: HlslLiteral factor } product:
                    var times = product.Operator == "*" ? (int)factor.Bits[0] : 1 << (int)factor.Bits[0];
                    if (times % divisor != 0)
                        return null;
                    return times == divisor ? product.A : HlslExpression.Binary("*", product.A, new HlslLiteral(product.A.Type, (uint)(times / divisor)));
                default:
                    return null;
            }
        }

        public void Write(StringBuilder sb)
        {
            foreach (var (structure, text) in structures)
                WriteStructure(sb, structure, text);
            sb.Append($"cbuffer {(isArray ? name + "Buffer" : name)} : register(b{register})\n{{\n");
            if (isArray)
                sb.Append($"    float4 {name}[{size}];\n");
            var lines = variables.Select(x => (x.Variable.Offset, Declare(x.Variable, x.Name)))
                .Concat(structures.Select(x => (x.Structure.Offset, $"{x.Name}Type {x.Name}{ArrayText(x.Structure.ArraySize)}")))
                .Concat(others.Select(x => (x.Key, $"{HlslExpression.NameOf(HlslType.Float, x.Value.Size)} {x.Value.Name}")));
            foreach (var (offset, text) in lines.OrderBy(x => x.Item1))
                sb.Append($"    {text} : packoffset(c{offset / RegisterSize}{(offset % RegisterSize > 0 ? "." + "xyzw"[offset % RegisterSize / 4] : "")});\n");
            sb.Append("};\n");
        }

        private static string ArrayText(int arraySize) => arraySize > 0 ? $"[{arraySize}]" : "";

        private static string Declare(ShaderVariable variable, string text)
        {
            var type = variable.Type switch
            {
                ShaderVariableType.Int or ShaderVariableType.Short or ShaderVariableType.Bool => "int",
                ShaderVariableType.UInt => "uint",
                _ => "float",
            };
            var shape = variable.Columns > 0 ? $"{variable.Size}x{variable.Columns}" : variable.Size > 1 ? variable.Size.ToString() : "";
            return $"{type}{shape} {text}{ArrayText(variable.ArraySize)}";
        }

        private static void WriteStructure(StringBuilder sb, ShaderStructure structure, string text)
        {
            sb.Append($"struct {text}Type\n{{\n");
            var at = 0;
            var gaps = 0;
            foreach (var member in structure.Members.OrderBy(x => x.Offset))
            {
                Fill(member.Offset);
                sb.Append($"    {Declare(member, Clean(member.Name))};\n");
                var isSimple = member.Columns == 0 && member.ArraySize == 0;
                at = member.Offset + (isSimple ? member.Size * 4 : (member.Registers - 1) * RegisterSize + member.Size * 4);
            }
            Fill(structure.Size);
            sb.Append("};\n");

            void Fill(int end)
            {
                while (at < end)
                {
                    var count = Math.Min((RegisterSize - at % RegisterSize) / 4, (end - at) / 4);
                    if (count == 0)
                        break;
                    sb.Append($"    {HlslExpression.NameOf(HlslType.Float, count)} unused{gaps++};\n");
                    at += count * 4;
                }
            }
        }
    }
}
