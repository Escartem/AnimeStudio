using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AnimeStudio.FbxExport
{
    // number formats, wrapping and comments like the FBX SDK 2020
    public static class FbxAsciiWriter
    {
        private const string Dashes52 = "----------------------------------------------------";
        private const string Dashes66 = "------------------------------------------------------------------";

        private static readonly Dictionary<string, string> Banners = new()
        {
            ["Documents"] = "Documents Description",
            ["References"] = "Document References",
            ["Definitions"] = "Object definitions",
            ["Objects"] = "Object properties",
            ["Connections"] = "Object connections",
        };

        public static void Write(Stream output, IReadOnlyList<FbxRecord> records, int version)
        {
            var v6 = version < 7000;
            var sb = new StringBuilder();
            sb.Append($"; FBX {version / 1000}.{version % 1000 / 100}.{version % 100 / 10} project file\n");
            sb.Append("; ").Append(Dashes52).Append("\n\n");
            foreach (var record in records)
            {
                // FileId, CreationTime and Creator only exist in binary files
                if (record.Name is "FileId" or "CreationTime" or "Creator")
                    continue;
                if (record.Name == "Document")
                    sb.Append("\n; Document Description\n;").Append(Dashes66).Append("\n\n");
                else if (Banners.TryGetValue(record.Name, out var banner))
                    sb.Append("\n; ").Append(banner).Append('\n').Append(';').Append(Dashes66).Append("\n\n");
                else if (record.Name == "Takes")
                    sb.Append(v6 ? ";Takes and animation section\n;" : ";Takes section\n;").Append(Dashes52).Append("\n\n");
                else if (record.Name == "Version5")
                    sb.Append(";Version 5 settings\n;").Append(Dashes66).Append("\n\n");
                WriteRecord(sb, record, 0, v6);
            }
            var bytes = Encoding.UTF8.GetBytes(sb.ToString());
            output.Write(bytes, 0, bytes.Length);
        }

        private static void WriteRecord(StringBuilder sb, FbxRecord record, int depth, bool v6)
        {
            if (depth == 1 && record.Name == "EncryptionType")
                return;
            var indent = new string('\t', depth);
            if (record.IsText)
            {
                sb.Append(indent).Append(record.Name).Append('\n');
                return;
            }
            if (record.Comment != null)
            {
                if (record.BlankLineBefore)
                    sb.Append(indent).Append('\n');
                sb.Append(indent).Append(record.Comment).Append('\n');
            }
            sb.Append(indent).Append(record.Name).Append(':');

            if (record.Values.Count == 1 && record.Values[0] is Array array && record.Values[0] is not byte[])
            {
                WriteArray(sb, record, array, depth);
                return;
            }

            sb.Append(' ');
            // 6.1 wraps after 120 columns, counted from depth^2 + 4 over the values and separators
            var wrap = v6;
            var counter = depth * depth + 4;
            for (var i = 0; i < record.Values.Count; i++)
            {
                var value = record.Values[i];
                var text = Format(value);
                if (i > 0)
                {
                    sb.Append(value is string or FbxName ? ", " : ",");
                    counter++;
                }
                sb.Append(text);
                counter += text.Length;
                if (wrap && counter > 120)
                {
                    sb.Append('\n').Append(' ', depth * depth + 4);
                    counter = depth * depth + 4;
                }
            }

            if (record.HasBlock)
            {
                sb.Append(" {\n");
                foreach (var child in record.Children)
                    WriteRecord(sb, child, depth + 1, v6);
                sb.Append(indent).Append("}\n");
            }
            else
            {
                sb.Append('\n');
            }
        }

        // "Name: *count {" then "a: " and the values, wrapped after a whole element past 2048 columns
        private static void WriteArray(StringBuilder sb, FbxRecord record, Array array, int depth)
        {
            var count = array.Length;
            var countText = count.ToString(CultureInfo.InvariantCulture);
            sb.Append(" *").Append(countText).Append(" {\n");
            sb.Append('\t', depth + 1).Append("a: ");
            var group = Math.Max(1, record.ArrayGroup);
            var counter = 5 * (depth + 1) + countText.Length;
            for (var i = 0; i < count; i++)
            {
                var text = record.AsciiFloatBits && array is float[] f
                    ? BitConverter.SingleToInt32Bits(f[i]).ToString(CultureInfo.InvariantCulture)
                    : FormatElement(array.GetValue(i));
                sb.Append(text);
                counter += text.Length;
                if (i < count - 1)
                {
                    sb.Append(',');
                    counter++;
                    if ((i + 1) % group == 0 && counter > 2048)
                    {
                        sb.Append('\n');
                        counter = 0;
                    }
                }
            }
            sb.Append('\n').Append('\t', depth).Append("} \n");
        }

        private static string FormatElement(object value) => value switch
        {
            bool b => b ? "1" : "0",
            float f => FormatG(f, 7),
            double d => FormatG(d, 15),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };

        private static string Format(object value) => value switch
        {
            string s => "\"" + Escape(s) + "\"",
            FbxName n => "\"" + Escape(n.Class + "::" + n.Name) + "\"",
            FbxChar c => c.Value.ToString(),
            bool b => b ? "T" : "F",
            float f => FormatG(f, 7),
            double d => FormatG(d, 15),
            byte[] raw => "\"" + Convert.ToBase64String(raw) + "\"",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };

        private static string Escape(string s) => s.Replace("\"", "&quot;").Replace("\r", "&cr;").Replace("\n", "&lf;");

        // like printf("%.{precision}g")
        internal static string FormatG(double value, int precision)
        {
            var s = value.ToString("G" + precision, CultureInfo.InvariantCulture);
            var e = s.IndexOf('E');
            if (e < 0)
                return s;
            var mantissa = s[..e];
            var exponent = int.Parse(s[(e + 1)..], CultureInfo.InvariantCulture);
            return mantissa + "e" + (exponent < 0 ? "-" : "+") + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
