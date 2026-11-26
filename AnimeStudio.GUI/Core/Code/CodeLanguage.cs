using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Xml;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Rendering;

namespace AnimeStudio.GUI.Core
{
    public static class CodeLanguage
    {
        public const string Json = "json";
        public const string Xml = "xml";
        public const string Yaml = "yaml";
        public const string Hlsl = "hlsl";
        public const string Lua = "lua";
        public const string Dump = "dump";

        // lines are colored in one go, a minified file is a single one
        private const int MaxLineLength = 20_000;

        private static readonly ConcurrentDictionary<string, IHighlightingDefinition> definitions = new(StringComparer.OrdinalIgnoreCase);

        public static IHighlightingDefinition Find(string language, string text) =>
            string.IsNullOrEmpty(language) || HasLongLine(text) ? null : definitions.GetOrAdd(language, Load);

        public static string Detect(string name, string text)
        {
            var start = text.AsSpan(0, Math.Min(text.Length, 256)).TrimStart("\uFEFF \t\r\n");
            if (start.Length == 0)
                return null;
            if (HasExtension(name, ".lua"))
                return Lua;
            if (HasExtension(name, ".json"))
                return Json;
            if (start.StartsWith("%YAML"))
                return Yaml;
            // [Section] is an ini file
            if (start[0] == '{' || start[0] == '[' && start[1..].TrimStart() is var rest && (rest.Length == 0 || "{[\"]-0123456789".Contains(rest[0])))
                return Json;
            return start[0] == '<' && start.Length > 1 && (char.IsLetter(start[1]) || start[1] is '?' or '!') ? Xml : null;
        }

        // unity drops the last extension, x.lua.txt is named x.lua
        private static bool HasExtension(string name, string extension) =>
            name != null && (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || name.Contains(extension + ".", StringComparison.OrdinalIgnoreCase));

        private static bool HasLongLine(ReadOnlySpan<char> text)
        {
            while (text.Length > MaxLineLength)
            {
                var end = text[..MaxLineLength].LastIndexOf('\n');
                if (end < 0)
                    return true;
                text = text[(end + 1)..];
            }
            return false;
        }

        private static IHighlightingDefinition Load(string language)
        {
            using var stream = typeof(CodeLanguage).Assembly.GetManifestResourceStream($"AnimeStudio.GUI.Code.{language.ToLowerInvariant()}.xshd");
            if (stream == null)
                return null;
            using var reader = XmlReader.Create(stream);
            var syntax = HighlightingLoader.LoadXshd(reader);
            foreach (var color in syntax.Elements.OfType<XshdColor>())
                color.Foreground = new ThemeBrush($"AppCode{color.Name}Brush");
            return HighlightingLoader.Load(syntax, HighlightingManager.Instance);
        }

        private sealed class ThemeBrush : HighlightingBrush
        {
            private readonly string key;

            public ThemeBrush(string key) => this.key = key;

            public override IBrush GetBrush(ITextRunConstructionContext context) =>
                Application.Current?.TryGetResource(key, Application.Current.ActualThemeVariant, out var value) == true ? value as IBrush : null;
        }
    }
}
