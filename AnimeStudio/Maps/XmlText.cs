using System.Xml;

namespace AnimeStudio
{
    public static class XmlText
    {
        // names can have control characters, XmlWriter throws on them
        public static string Clean(string value)
        {
            if (value == null)
                return null;
            for (int i = 0; i < value.Length; i++)
            {
                if (!IsValid(value, i))
                    return Replace(value);
            }
            return value;
        }

        private static string Replace(string value)
        {
            var chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!IsValid(value, i))
                    chars[i] = '_';
            }
            return new string(chars);
        }

        private static bool IsValid(string value, int i)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c))
                return i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]);
            if (char.IsLowSurrogate(c))
                return i > 0 && char.IsHighSurrogate(value[i - 1]);
            return XmlConvert.IsXmlChar(c);
        }
    }
}
