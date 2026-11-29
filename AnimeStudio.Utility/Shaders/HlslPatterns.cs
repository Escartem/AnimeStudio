using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AnimeStudio.Shaders
{
    // the compiler splits the functions of HLSL into simple instructions, these put them back together
    internal static class HlslPatterns
    {
        public static HlslExpression Add(HlslExpression a, HlslExpression b)
        {
            if (a.Type == HlslType.Float)
            {
                var terms = new List<HlslExpression>();
                AddTerms(a, terms);
                AddTerms(b, terms);
                if (terms.Count is > 1 and <= 8 && terms.FindAll(IsColumn).Count > 1 && FoldProduct(terms) is { } product)
                    return product;
                if (Lerp(a, b) is { } lerp)
                    return lerp;
                if (a is HlslCall { Name: "abs" } x && b is HlslCall { Name: "abs" } y && x.Arguments[0] is HlslCall { Name: "ddx" } dx && y.Arguments[0] is HlslCall { Name: "ddy" } dy && dx.Arguments[0].IsSame(dy.Arguments[0]))
                    return new HlslCall("fwidth", HlslType.Float, true, dx.Arguments);
            }
            return HlslExpression.Binary("+", a, b);
        }

        public static HlslExpression Multiply(HlslExpression a, HlslExpression b)
        {
            if (a.Type == HlslType.Float)
            {
                if (IsInverseLengthOf(a, b))
                    return new HlslCall("normalize", HlslType.Float, b.Size, b);
                if (IsInverseLengthOf(b, a))
                    return new HlslCall("normalize", HlslType.Float, a.Size, a);
                if (a is HlslLiteral { Size: 1 } && b is not HlslLiteral)
                    (a, b) = (b, a);
            }
            return HlslExpression.Binary("*", a, b);
        }

        public static HlslExpression Exp2(HlslExpression value)
        {
            if (value is HlslBinary { Operator: "*" } product)
            {
                if (product.A is HlslCall { Name: "log2" } a)
                    return new HlslCall("pow", HlslType.Float, true, a.Arguments[0], product.B);
                if (product.B is HlslCall { Name: "log2" } b)
                    return new HlslCall("pow", HlslType.Float, true, b.Arguments[0], product.A);
            }
            return new HlslCall("exp2", HlslType.Float, true, value);
        }

        public static HlslExpression Sqrt(HlslExpression value) => value is HlslCall { Name: "dot" } dot && dot.Arguments[0].IsSame(dot.Arguments[1])
            ? new HlslCall("length", HlslType.Float, false, dot.Arguments[0])
            : new HlslCall("sqrt", HlslType.Float, true, value);

        public static HlslExpression Min(HlslExpression a, HlslExpression b) => a is HlslCall { Name: "max" } max && max.Arguments[1] is HlslLiteral && b is HlslLiteral
            ? new HlslCall("clamp", a.Type, true, max.Arguments[0], max.Arguments[1], b)
            : new HlslCall("min", a.Type, true, a, b);

        private static bool IsInverseLengthOf(HlslExpression a, HlslExpression b) => b.Size > 1 && a is HlslCall { Name: "rsqrt" } call
            && call.Arguments[0] is HlslCall { Name: "dot" } dot && dot.Arguments[0].IsSame(b) && dot.Arguments[1].IsSame(b);

        // t * (b - a) + a
        private static HlslExpression Lerp(HlslExpression product, HlslExpression start)
        {
            if (product is not HlslBinary { Operator: "*" } multiply)
                return null;
            foreach (var (t, range) in new[] { (multiply.A, multiply.B), (multiply.B, multiply.A) })
            {
                if (range is HlslBinary { Operator: "-" } difference && difference.B.IsSame(start))
                    return new HlslCall("lerp", HlslType.Float, true, start, difference.A, t);
            }
            return null;
        }

        private static void AddTerms(HlslExpression value, List<HlslExpression> terms)
        {
            if (value is HlslBinary { Operator: "+" } sum)
            {
                AddTerms(sum.A, terms);
                AddTerms(sum.B, terms);
            }
            else
            {
                terms.Add(value);
            }
        }

        private static bool IsColumn(HlslExpression term) => term is HlslProduct or HlslAccess { Column: >= 0 }
            or HlslBinary { Operator: "*", A: HlslAccess { Column: >= 0 } } or HlslBinary { Operator: "*", B: HlslAccess { Column: >= 0 } };

        // column0 * v.x + column1 * v.y + column2 * v.z + column3
        private static HlslExpression FoldProduct(List<HlslExpression> terms)
        {
            var factors = new HlslExpression[4];
            HlslAccess matrix = null;
            var used = new List<HlslExpression>();
            foreach (var term in terms.OrderBy(x => x is not HlslProduct))
            {
                HlslAccess column;
                HlslExpression factor;
                if (term is HlslProduct product)
                {
                    if (matrix != null && !IsSameMatrix(matrix, product.Matrix) || factors.Any(x => x != null))
                        continue;
                    matrix = product.Matrix;
                    product.Factors.CopyTo(factors, 0);
                    used.Add(term);
                    continue;
                }
                if (term is HlslAccess { Column: >= 0 } alone)
                    (column, factor) = (alone, new HlslLiteral(HlslType.Float, 0x3f800000));
                else if (term is HlslBinary { Operator: "*" } multiply)
                {
                    if (multiply.A is HlslAccess { Column: >= 0 } left && multiply.B.Size == 1)
                        (column, factor) = (left, multiply.B);
                    else if (multiply.B is HlslAccess { Column: >= 0 } right && multiply.A.Size == 1)
                        (column, factor) = (right, multiply.A);
                    else
                        continue;
                }
                else
                {
                    continue;
                }
                if (matrix != null && !IsSameMatrix(matrix, column) || factors[column.Column] != null)
                    continue;
                matrix ??= column;
                factors[column.Column] = factor;
                used.Add(term);
            }
            if (matrix == null || used.Count < 2 || factors.Take(3).Any(x => x == null))
                return null;

            HlslExpression result = new HlslProduct(matrix, factors);
            foreach (var term in terms)
            {
                if (!used.Contains(term))
                    result = HlslExpression.Binary("+", result, term);
            }
            return result;
        }

        private static bool IsSameMatrix(HlslAccess a, HlslAccess b) => a.IsSameBase(b) && a.Components.AsSpan().SequenceEqual(b.Components);

        // dot(v, column0), dot(v, column1), dot(v, column2)
        public static HlslExpression FoldDots(List<HlslExpression> parts)
        {
            if (parts.Count is not (3 or 4))
                return null;
            HlslExpression vector = null;
            HlslAccess matrix = null;
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i] is not HlslCall { Name: "dot" } dot)
                    return null;
                var (a, b) = (dot.Arguments[0], dot.Arguments[1]);
                if (b is not HlslAccess { Column: >= 0 })
                    (a, b) = (b, a);
                if (b is not HlslAccess column || column.Column != i || !column.Components.SequenceEqual(Enumerable.Range(0, column.Size)))
                    return null;
                if (i > 0 && (!column.IsSameBase(matrix) || column.Size != matrix.Size || !a.IsSame(vector)))
                    return null;
                vector = a;
                matrix = column;
            }
            var small = parts.Count == 3 && matrix.Size == 3;
            if (!small && matrix.Size != 4)
                return null;
            var name = new HlslAccess(small && matrix.Columns != 3 ? "(float3x3)" + matrix.Base : matrix.Base, HlslType.Float, 1, new[] { 0 });
            HlslExpression product = new HlslCall("mul", HlslType.Float, small ? 3 : 4, vector, name);
            return product.Select(Enumerable.Range(0, parts.Count).ToArray());
        }
    }

    internal sealed class HlslProduct : HlslExpression
    {
        public readonly HlslAccess Matrix;
        public readonly HlslExpression[] Factors;

        public HlslProduct(HlslAccess matrix, HlslExpression[] factors)
        {
            Matrix = matrix;
            Factors = factors;
            Type = HlslType.Float;
            Size = matrix.Size;
        }

        protected override int Precedence => Postfix;
        public override IEnumerable<HlslExpression> Children => Factors.Where(x => x != null).Prepend(Matrix);
        protected override HlslExpression SelectCore(int[] components) => new HlslProduct((HlslAccess)Matrix.Select(components), Factors);

        protected override void WriteTo(StringBuilder sb)
        {
            var rows = Matrix.Components;
            var small = Factors[3] == null && rows.All(x => x < 3);
            var vector = HlslVector.Create(small ? Factors.Take(3).ToArray() : Factors.Select(x => x ?? Zero(HlslType.Float)).ToArray());
            var size = small ? 3 : 4;
            sb.Append("mul(").Append(small && Matrix.Columns != 3 ? "(float3x3)" : "").Append(Matrix.Base).Append(", ");
            vector.Widen(size).Write(sb);
            sb.Append(')');
            HlslAccess.WriteSwizzle(sb, rows, size);
        }
    }
}
