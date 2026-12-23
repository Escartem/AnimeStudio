using System;
using System.Collections.Generic;

namespace AnimeStudio.FbxExport
{
    // "name<NUL><0x01>Class" in binary, "Class::name" in ASCII
    public readonly record struct FbxName(string Name, string Class);

    // type code C, like the 'Y' and 'T' shading flags
    public readonly record struct FbxChar(char Value);

    // bool C, short Y, int I, float F, double D, long L, string and FbxName S, byte[] R, bool[] b, int[] i, long[] l, float[] f, double[] d
    public sealed class FbxRecord
    {
        public string Name { get; }
        public List<object> Values { get; } = new();
        public List<FbxRecord> Children { get; } = new();

        // objects have a child block even when it is empty
        public bool AlwaysBlock { get; set; }

        public bool IsText { get; private set; }

        public static FbxRecord Text(string line) => new(line) { IsText = true };

        public FbxRecord(string name, params object[] values)
        {
            Name = name;
            foreach (var value in values)
                Add(value);
        }

        public FbxRecord Add(object value)
        {
            if (value is null)
                throw new ArgumentNullException(nameof(value), $"null value in {Name}");
            Values.Add(value);
            return this;
        }

        public FbxRecord Child(string name, params object[] values)
        {
            var child = new FbxRecord(name, values);
            Children.Add(child);
            return child;
        }

        public bool NeverBlock { get; set; }

        public string Comment { get; set; }
        public bool BlankLineBefore { get; set; }
        public int ArrayGroup { get; set; } = 1;
        public bool AsciiFloatBits { get; set; }

        public bool HasBlock => Children.Count > 0 || (Values.Count == 0 && !NeverBlock) || AlwaysBlock;
    }
}
