using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AnimeStudio.Shaders
{
    internal enum HlslType
    {
        Unknown, Bool, Int, Uint, Float
    }

    internal sealed class HlslVariable
    {
        public int Id;
        public string Name;
        public HlslType Type;
        public int[] Slots;
        public readonly List<int> Definitions = new();
        public readonly List<(int Instruction, DxbcOperand Operand)> Uses = new();
        public readonly List<int> Loops = new();
        public int Start = -1;
        public bool MayBeUnset;
        // goes in place of the variable when it's only read once
        public HlslExpression Value;
        public HlslExpression Origin;
        // the only value it gets, what it reads can have changed since
        public HlslExpression Definition;

        public int Size => Slots.Length;
        public int SlotOf(int component) => Array.IndexOf(Slots, component);
    }

    internal abstract class HlslExpression
    {
        // a size of 1 fits any size, like in HLSL
        public HlslType Type;
        public int Size;

        public const int Conditional = 1, Unary = 12, Postfix = 13;

        protected abstract int Precedence { get; }
        protected abstract void WriteTo(StringBuilder sb);
        public abstract IEnumerable<HlslExpression> Children { get; }
        protected abstract HlslExpression SelectCore(int[] components);

        public HlslExpression Select(params int[] components)
        {
            if (Size == 1)
                return this;
            if (components.Length > 1 && Array.TrueForAll(components, x => x == components[0]))
                components = new[] { components[0] };
            if (components.Length == Size && components.Select((x, i) => x == i).All(x => x))
                return this;
            return SelectCore(components);
        }

        public void Write(StringBuilder sb, int precedence = 0)
        {
            var parentheses = Precedence < precedence;
            if (parentheses)
                sb.Append('(');
            WriteTo(sb);
            if (parentheses)
                sb.Append(')');
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            Write(sb);
            return sb.ToString();
        }

        public int Weight => this is HlslLiteral ? 0 : Children.Any() ? Children.Sum(x => x.Weight) + (this is HlslCall ? 1 : 0) : 1;

        public IEnumerable<HlslExpression> All => Children.SelectMany(x => x.All).Prepend(this);

        public HlslExpression Widen(int size)
        {
            if (Size == size)
                return this;
            if (Size != 1)
                throw new InvalidOperationException($"{this} has {Size} values, not {size}");
            if (this is HlslLiteral literal)
                return literal.Repeat(size);
            return new HlslSwizzle(this, new int[size]);
        }

        public bool IsSame(HlslExpression other) => ReferenceEquals(this, other)
            || GetType() == other.GetType() && Type == other.Type && Size == other.Size && IsSameCore(other);

        protected virtual bool IsSameCore(HlslExpression other) => ToString() == other.ToString();

        public static string NameOf(HlslType type, int size = 1) => (type switch
        {
            HlslType.Bool => "bool",
            HlslType.Int => "int",
            HlslType.Uint => "uint",
            _ => "float",
        }) + (size > 1 ? size : "");

        public static HlslExpression Zero(HlslType type) => new HlslLiteral(type, 0);

        public HlslExpression As(HlslType type)
        {
            if (Type == type || type == HlslType.Unknown)
                return this;
            if (this is HlslLiteral literal && type != HlslType.Bool)
                return literal.Convert(type, x => literal.Type != HlslType.Bool ? x : x != 0 ? uint.MaxValue : 0);
            if (type == HlslType.Bool)
            {
                if (this is HlslLiteral bits)
                    return bits.Convert(type, x => x != 0 ? 1u : 0);
                return Binary("!=", Type == HlslType.Float ? As(HlslType.Int) : this, new HlslLiteral(Type == HlslType.Uint ? HlslType.Uint : HlslType.Int, 0));
            }
            if (Type == HlslType.Bool)
                return Choose(this, new HlslLiteral(type, uint.MaxValue), Zero(type));
            // an integer among floats would become 0 on the way
            if (Type == HlslType.Float && this is HlslVector vector && Array.Exists(vector.Parts, x => x is HlslLiteral))
                return HlslVector.Create(Array.ConvertAll(vector.Parts, x => x.As(type)));
            if (type == HlslType.Float)
                return new HlslCall("asfloat", type, true, this);
            if (Type == HlslType.Float)
                return new HlslCall(type == HlslType.Int ? "asint" : "asuint", type, true, this);
            return new HlslCast(this, type);
        }

        public static HlslExpression Choose(HlslExpression condition, HlslExpression a, HlslExpression b) => new HlslConditional(condition, a, b);

        public static HlslExpression Not(HlslExpression value)
        {
            if (value is HlslUnary { Operator: "!" } not)
                return not.Value;
            if (value is HlslBinary { Operator: "==" or "!=" } equality)
                return new HlslBinary(equality.Operator == "==" ? "!=" : "==", equality.A, equality.B, HlslType.Bool);
            // the others aren't the opposite of each other with NaN
            if (value is HlslBinary { A.Type: not HlslType.Float } compare)
            {
                var opposite = compare.Operator switch { "<" => ">=", ">=" => "<", ">" => "<=", "<=" => ">", _ => null };
                if (opposite != null)
                    return new HlslBinary(opposite, compare.A, compare.B, HlslType.Bool);
            }
            return new HlslUnary("!", value);
        }

        public static HlslExpression Negate(HlslExpression value) => value switch
        {
            HlslUnary { Operator: "-" } negated => negated.Value,
            HlslLiteral { Type: HlslType.Float } literal => literal.Convert(HlslType.Float, x => x ^ 0x80000000),
            HlslLiteral literal => literal.Convert(literal.Type, x => (uint)-(int)x),
            HlslConditional { A: HlslLiteral, B: HlslLiteral } choice => Choose(choice.Condition, Negate(choice.A), Negate(choice.B)),
            _ => new HlslUnary("-", value),
        };

        public static HlslExpression Binary(string op, HlslExpression a, HlslExpression b)
        {
            var type = op is "==" or "!=" or "<" or ">" or "<=" or ">=" or "&&" or "||" ? HlslType.Bool : a.Type;
            if (op == "+")
            {
                if (b is HlslUnary { Operator: "-" } negated)
                    return new HlslBinary("-", a, negated.Value, type);
                if (b is HlslLiteral literal && Array.TrueForAll(literal.Bits, IsNegative(literal.Type)))
                    return new HlslBinary("-", a, Negate(literal), type);
                if (a is HlslUnary { Operator: "-" } first)
                    return new HlslBinary("-", b, first.Value, type);
                if (a is HlslBinary { Operator: "*", A: HlslUnary { Operator: "-" } factor } product)
                    return new HlslBinary("-", b, Binary("*", factor.Value, product.B), type);
            }
            return new HlslBinary(op, a, b, type);
        }

        private static Predicate<uint> IsNegative(HlslType type) => x => (x & 0x80000000) != 0
            && (type == HlslType.Float ? !float.IsNaN(BitConverter.UInt32BitsToSingle(x)) : x != 0x80000000);
    }

    internal sealed class HlslLiteral : HlslExpression
    {
        public readonly uint[] Bits;

        public HlslLiteral(HlslType type, params uint[] bits)
        {
            Type = type;
            Bits = Array.TrueForAll(bits, x => x == bits[0]) ? new[] { bits[0] } : bits;
            Size = Bits.Length;
        }

        private HlslLiteral(uint[] bits, HlslType type)
        {
            Type = type;
            Bits = bits;
            Size = bits.Length;
        }

        public HlslLiteral Repeat(int size) => new(Enumerable.Repeat(Bits[0], size).ToArray(), Type);
        public HlslLiteral Convert(HlslType type, Converter<uint, uint> convert) => new(Array.ConvertAll(Bits, convert), type);

        public bool Is(uint bits) => Array.TrueForAll(Bits, x => x == bits);

        protected override int Precedence => Size > 1 || !Format(Bits[0], Type).StartsWith('-') ? Postfix : Unary;
        public override IEnumerable<HlslExpression> Children => Array.Empty<HlslExpression>();
        protected override HlslExpression SelectCore(int[] components) => new HlslLiteral(Type, Array.ConvertAll(components, x => Bits[x]));
        protected override bool IsSameCore(HlslExpression other) => Bits.AsSpan().SequenceEqual(((HlslLiteral)other).Bits);

        public static string Vector(HlslType type, IReadOnlyList<uint> bits) => $"{NameOf(type, bits.Count)}({string.Join(", ", bits.Select(x => Format(x, type)))})";

        protected override void WriteTo(StringBuilder sb) => sb.Append(Size == 1 ? Format(Bits[0], Type) : Vector(Type, Bits));

        public static string Format(uint bits, HlslType type)
        {
            switch (type)
            {
                case HlslType.Bool:
                    return bits != 0 ? "true" : "false";
                case HlslType.Int:
                    return (int)bits is > -100000 and < 100000 ? ((int)bits).ToString(CultureInfo.InvariantCulture)
                        : bits > int.MaxValue ? $"(int)0x{bits:x}" : $"0x{bits:x}";
                case HlslType.Uint:
                    return bits < 100000 ? bits.ToString(CultureInfo.InvariantCulture) : $"0x{bits:x}";
            }
            var value = BitConverter.UInt32BitsToSingle(bits);
            if (!float.IsNormal(value) && value != 0)
                return $"asfloat(0x{bits:x})";
            var text = value.ToString("R", CultureInfo.InvariantCulture).ToLowerInvariant();
            return text.Contains('.') || text.Contains('e') ? text : text + ".0";
        }
    }

    internal sealed class HlslReference : HlslExpression
    {
        public readonly HlslVariable Variable;
        public readonly int[] Components;

        public HlslReference(HlslVariable variable, params int[] components)
        {
            Variable = variable;
            Components = components;
            Type = variable.Type;
            Size = components.Length;
        }

        protected override int Precedence => Postfix;
        public override IEnumerable<HlslExpression> Children => Array.Empty<HlslExpression>();
        protected override HlslExpression SelectCore(int[] components) => new HlslReference(Variable, Array.ConvertAll(components, x => Components[x]));
        protected override bool IsSameCore(HlslExpression other) => other is HlslReference x && Variable == x.Variable && Components.AsSpan().SequenceEqual(x.Components);

        protected override void WriteTo(StringBuilder sb)
        {
            sb.Append(Variable.Name);
            HlslAccess.WriteSwizzle(sb, Components, Variable.Size);
        }
    }

    internal sealed class HlslAccess : HlslExpression
    {
        private readonly string name;
        private readonly string[] letters;
        private readonly int fullSize;
        private readonly int[] components;
        private readonly HlslExpression index;
        private readonly string suffix;

        public string Name => name;
        public int[] Components => components;
        public HlslExpression Index => index;
        public int Column = -1;
        public int Columns;
        public bool IsMemory;
        public HlslExpression Inner;

        public HlslAccess(string name, HlslType type, int fullSize, int[] components, HlslExpression index = null, string suffix = "", string[] letters = null)
        {
            this.name = name;
            this.letters = letters;
            this.fullSize = fullSize;
            this.components = components;
            this.index = index;
            this.suffix = suffix;
            Type = type;
            Size = components.Length;
        }

        protected override int Precedence => Postfix;
        public override IEnumerable<HlslExpression> Children => new[] { index, Inner }.Where(x => x != null);

        protected override HlslExpression SelectCore(int[] selected) => WithComponents(Array.ConvertAll(selected, x => components[x]));

        public HlslAccess WithComponents(int[] list) => new(name, Type, fullSize, list, index, suffix, letters) { Column = Column, Columns = Columns, IsMemory = IsMemory, Inner = Inner };

        protected override bool IsSameCore(HlslExpression other) => other is HlslAccess x && components.AsSpan().SequenceEqual(x.components) && letters.AsSpan().SequenceEqual(x.letters) && IsSameBase(x);

        public bool IsSameBase(HlslAccess other) => name == other.name && suffix == other.suffix && AreSame(index, other.index) && AreSame(Inner, other.Inner);

        private static bool AreSame(HlslExpression a, HlslExpression b) => a == null || b == null ? a == b : a.IsSame(b);

        public string Base
        {
            get
            {
                var sb = new StringBuilder(name);
                if (index != null)
                {
                    sb.Append('[');
                    index.Write(sb);
                    sb.Append(']');
                }
                sb.Append(suffix);
                if (Inner != null)
                {
                    sb.Append('[');
                    Inner.Write(sb);
                    sb.Append(']');
                }
                return sb.ToString();
            }
        }

        protected override void WriteTo(StringBuilder sb)
        {
            sb.Append(Base);
            if (letters != null)
            {
                sb.Append('.');
                foreach (var component in components)
                    sb.Append(letters[component]);
                return;
            }
            WriteSwizzle(sb, components, fullSize);
        }

        public static void WriteSwizzle(StringBuilder sb, int[] components, int size)
        {
            if (size == 1 && components.Length == 1 || components.Length == size && components.Select((x, i) => x == i).All(x => x))
                return;
            sb.Append('.');
            foreach (var component in components)
                sb.Append("xyzw"[component]);
        }
    }

    internal sealed class HlslUnary : HlslExpression
    {
        public readonly string Operator;
        public readonly HlslExpression Value;

        public HlslUnary(string op, HlslExpression value)
        {
            Operator = op;
            Value = value;
            Type = value.Type;
            Size = value.Size;
        }

        protected override int Precedence => Unary;
        public override IEnumerable<HlslExpression> Children => new[] { Value };
        protected override HlslExpression SelectCore(int[] components) => new HlslUnary(Operator, Value.Select(components));
        protected override bool IsSameCore(HlslExpression other) => other is HlslUnary x && Operator == x.Operator && Value.IsSame(x.Value);

        protected override void WriteTo(StringBuilder sb)
        {
            sb.Append(Operator);
            Value.Write(sb, Postfix);
        }
    }

    internal sealed class HlslCast : HlslExpression
    {
        public readonly HlslExpression Value;

        public HlslCast(HlslExpression value, HlslType type)
        {
            Value = value;
            Type = type;
            Size = value.Size;
        }

        protected override int Precedence => Unary;
        public override IEnumerable<HlslExpression> Children => new[] { Value };
        protected override HlslExpression SelectCore(int[] components) => new HlslCast(Value.Select(components), Type);
        protected override bool IsSameCore(HlslExpression other) => other is HlslCast x && Value.IsSame(x.Value);

        protected override void WriteTo(StringBuilder sb)
        {
            sb.Append('(').Append(NameOf(Type, Size)).Append(')');
            Value.Write(sb, Unary);
        }
    }

    internal sealed class HlslBinary : HlslExpression
    {
        public readonly string Operator;
        public readonly HlslExpression A;
        public readonly HlslExpression B;

        public HlslBinary(string op, HlslExpression a, HlslExpression b, HlslType type)
        {
            Operator = op;
            A = a;
            B = b;
            Type = type;
            Size = Math.Max(a.Size, b.Size);
        }

        protected override int Precedence => Operator switch
        {
            "||" => 2,
            "&&" => 3,
            "|" => 4,
            "^" => 5,
            "&" => 6,
            "==" or "!=" => 7,
            "<" or ">" or "<=" or ">=" => 8,
            "<<" or ">>" => 9,
            "+" or "-" => 10,
            _ => 11,
        };

        public override IEnumerable<HlslExpression> Children => new[] { A, B };
        protected override HlslExpression SelectCore(int[] components) => new HlslBinary(Operator, A.Select(components), B.Select(components), Type);
        protected override bool IsSameCore(HlslExpression other) => other is HlslBinary x && Operator == x.Operator && A.IsSame(x.A) && B.IsSame(x.B);

        protected override void WriteTo(StringBuilder sb)
        {
            var bits = Precedence is 4 or 5 or 6 or 9;
            var chains = Operator is "+" or "&&" or "||" or "|" or "&" or "^" or "*" && Type is not HlslType.Float || Operator is "+" or "-" or "*";
            A.Write(sb, bits && !(A is HlslBinary same && same.Operator == Operator) ? Unary : chains ? Precedence : Precedence + 1);
            sb.Append(' ').Append(Operator).Append(' ');
            B.Write(sb, bits ? Unary : Precedence + 1);
        }
    }

    internal sealed class HlslConditional : HlslExpression
    {
        public readonly HlslExpression Condition;
        public readonly HlslExpression A;
        public readonly HlslExpression B;

        public HlslConditional(HlslExpression condition, HlslExpression a, HlslExpression b)
        {
            Condition = condition;
            A = a;
            B = b;
            Type = a.Type;
            Size = Math.Max(condition.Size, Math.Max(a.Size, b.Size));
        }

        protected override int Precedence => Conditional;
        public override IEnumerable<HlslExpression> Children => new[] { Condition, A, B };
        protected override HlslExpression SelectCore(int[] components) => new HlslConditional(Condition.Select(components), A.Select(components), B.Select(components));

        protected override void WriteTo(StringBuilder sb)
        {
            Condition.Write(sb, Conditional + 1);
            sb.Append(" ? ");
            A.Write(sb, Conditional + 1);
            sb.Append(" : ");
            B.Write(sb, Conditional + 1);
        }
    }

    internal sealed class HlslCall : HlslExpression
    {
        public readonly string Name;
        public readonly HlslExpression[] Arguments;
        private readonly bool perComponent;
        public bool IsMemory;

        public HlslCall(string name, HlslType type, bool perComponent, params HlslExpression[] arguments)
        {
            Name = name;
            Arguments = arguments;
            this.perComponent = perComponent;
            Type = type;
            Size = perComponent ? arguments.Max(x => x.Size) : 1;
        }

        public HlslCall(string name, HlslType type, int size, params HlslExpression[] arguments) : this(name, type, false, arguments)
        {
            Size = size;
        }

        protected override int Precedence => Postfix;
        public override IEnumerable<HlslExpression> Children => Arguments;

        protected override HlslExpression SelectCore(int[] components) => perComponent
            ? new HlslCall(Name, Type, true, Array.ConvertAll(Arguments, x => x.Select(components)))
            : new HlslSwizzle(this, components);

        protected override bool IsSameCore(HlslExpression other)
        {
            if (other is not HlslCall x || Name != x.Name || Arguments.Length != x.Arguments.Length)
                return false;
            for (var i = 0; i < Arguments.Length; i++)
            {
                if (!Arguments[i].IsSame(x.Arguments[i]))
                    return false;
            }
            return true;
        }

        protected override void WriteTo(StringBuilder sb)
        {
            sb.Append(Name).Append('(');
            for (var i = 0; i < Arguments.Length; i++)
            {
                if (i > 0)
                    sb.Append(", ");
                Arguments[i].Write(sb);
            }
            sb.Append(')');
        }
    }

    internal sealed class HlslSwizzle : HlslExpression
    {
        private readonly HlslExpression value;
        private readonly int[] components;

        public HlslSwizzle(HlslExpression value, int[] components)
        {
            this.value = value;
            this.components = components;
            Type = value.Type;
            Size = components.Length;
        }

        protected override int Precedence => Postfix;
        public override IEnumerable<HlslExpression> Children => new[] { value };
        protected override HlslExpression SelectCore(int[] selected) => new HlslSwizzle(value, Array.ConvertAll(selected, x => components[x]));

        protected override void WriteTo(StringBuilder sb)
        {
            value.Write(sb, value is HlslLiteral ? 14 : Postfix);
            sb.Append('.');
            foreach (var component in components)
                sb.Append("xyzw"[component]);
        }
    }

    internal sealed class HlslVector : HlslExpression
    {
        public readonly HlslExpression[] Parts;

        private HlslVector(HlslExpression[] parts, int size)
        {
            Parts = parts;
            Type = parts[0].Type;
            Size = size;
        }

        public static HlslExpression Create(IReadOnlyList<HlslExpression> list)
        {
            var parts = new List<HlslExpression>();
            foreach (var part in list)
            {
                if (parts.Count > 0 && Merge(parts[^1], part) is { } merged)
                    parts[^1] = merged;
                else
                    parts.Add(part);
            }
            if (parts.Count == 1)
                return parts[0];
            if (HlslPatterns.FoldDots(parts) is { } product)
                return product;
            if (parts.All(x => x is HlslLiteral))
                return new HlslLiteral(parts[0].Type, parts.SelectMany(x => ((HlslLiteral)x).Bits).ToArray());
            var first = parts[0];
            if (first.Size == 1 && parts.All(x => x.IsSame(first)))
                return first;
            return new HlslVector(parts.ToArray(), parts.Sum(x => x.Size));
        }

        private static HlslExpression Merge(HlslExpression a, HlslExpression b)
        {
            if (a.Type != b.Type)
                return null;
            if (a is HlslReference x && b is HlslReference y && x.Variable == y.Variable)
                return new HlslReference(x.Variable, x.Components.Concat(y.Components).ToArray());
            if (a is HlslAccess c && b is HlslAccess d && c.Column == d.Column && c.IsSameBase(d))
                return c.WithComponents(c.Components.Concat(d.Components).ToArray());
            return null;
        }

        protected override int Precedence => Postfix;
        public override IEnumerable<HlslExpression> Children => Parts;

        protected override HlslExpression SelectCore(int[] components)
        {
            var parts = new List<HlslExpression>();
            foreach (var component in components)
            {
                var at = component;
                foreach (var part in Parts)
                {
                    if (at < part.Size)
                    {
                        parts.Add(part.Select(at));
                        break;
                    }
                    at -= part.Size;
                }
            }
            return Create(parts);
        }

        protected override void WriteTo(StringBuilder sb)
        {
            sb.Append(NameOf(Type, Size)).Append('(');
            for (var i = 0; i < Parts.Length; i++)
            {
                if (i > 0)
                    sb.Append(", ");
                Parts[i].Write(sb);
            }
            sb.Append(')');
        }
    }
}
