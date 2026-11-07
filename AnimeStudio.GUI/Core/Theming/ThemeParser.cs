using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Styling;

namespace AnimeStudio.GUI.Core.Theming
{
    using Color = Avalonia.Media.Color;

    public sealed class ThemeDefinition
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public ThemeVariant Variant { get; init; }
        public bool BuiltIn { get; init; }
        public string Path { get; init; }
        public Dictionary<string, Color> Colors { get; init; } = new(StringComparer.Ordinal);
        public Dictionary<string, Color> Fluent { get; init; } = new(StringComparer.Ordinal);
    }

    // json with comments and trailing commas, only known keys and colors are read
    public static partial class ThemeParser
    {
        public const int MaxFileBytes = 512 * 1024;
        private const int MaxPaletteEntries = 256;
        private const int MaxNameLength = 64;
        private const int MaxWarnings = 20;

        public static readonly IReadOnlyList<string> FluentKeys = new[]
        {
            "Accent", "RegionColor", "ErrorText", "ListLow", "ListMedium",
            "AltHigh", "AltLow", "AltMedium", "AltMediumHigh", "AltMediumLow",
            "BaseHigh", "BaseLow", "BaseMedium", "BaseMediumHigh", "BaseMediumLow",
            "ChromeAltLow", "ChromeBlackHigh", "ChromeBlackLow", "ChromeBlackMedium", "ChromeBlackMediumLow",
            "ChromeDisabledHigh", "ChromeDisabledLow", "ChromeGray", "ChromeHigh", "ChromeLow", "ChromeMedium",
            "ChromeMediumLow", "ChromeWhite",
        };
        private static readonly HashSet<string> fluentKeySet = new(FluentKeys, StringComparer.Ordinal);

        private static readonly JsonDocumentOptions jsonOptions = new()
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = 4,
        };

        [GeneratedRegex("^#(?:[0-9A-Fa-f]{3}|[0-9A-Fa-f]{4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
        private static partial Regex HexColor();

        [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_-]{0,63}$")]
        private static partial Regex PaletteName();

        [GeneratedRegex("^[A-Za-z][A-Za-z0-9]{0,127}$")]
        private static partial Regex ResourceKey();

        public static ThemeDefinition Parse(string id, ReadOnlySpan<byte> json, bool builtIn, string path,
            IReadOnlySet<string> colorKeys, List<string> warnings)
        {
            if (json.Length > MaxFileBytes)
                throw new FormatException($"larger than {MaxFileBytes / 1024} KB");

            using var document = JsonDocument.Parse(json.ToArray(), jsonOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FormatException("the file must hold one JSON object");

            string name = null;
            ThemeVariant variant = null;
            var palette = new Dictionary<string, Color>(StringComparer.Ordinal);
            JsonElement? colors = null, fluent = null;

            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "name":
                        name = property.Value.ValueKind == JsonValueKind.String ? CleanName(property.Value.GetString()) : null;
                        if (name == null)
                            Warn(warnings, "\"name\" is not a usable string");
                        break;
                    case "base":
                        var value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                        variant = string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase) ? ThemeVariant.Dark
                            : string.Equals(value, "light", StringComparison.OrdinalIgnoreCase) ? ThemeVariant.Light
                            : null;
                        if (variant == null)
                            Warn(warnings, "\"base\" must be \"dark\" or \"light\"");
                        break;
                    case "palette":
                        ReadPalette(property.Value, palette, warnings);
                        break;
                    case "colors":
                        colors = property.Value;
                        break;
                    case "fluent":
                        fluent = property.Value;
                        break;
                    default:
                        Warn(warnings, $"unknown section \"{Shorten(property.Name)}\"");
                        break;
                }
            }

            var theme = new ThemeDefinition
            {
                Id = id,
                Name = name ?? id,
                Variant = variant ?? (id.Contains("light", StringComparison.OrdinalIgnoreCase) ? ThemeVariant.Light : ThemeVariant.Dark),
                BuiltIn = builtIn,
                Path = path,
            };
            if (variant == null && builtIn)
                throw new FormatException("built-in theme without a base");

            if (colors is { } c)
                ReadColors(c, "colors", palette, theme.Colors, key => colorKeys == null ? ResourceKey().IsMatch(key) : colorKeys.Contains(key), warnings);
            if (fluent is { } f)
                ReadColors(f, "fluent", palette, theme.Fluent, fluentKeySet.Contains, warnings);
            return theme;
        }

        private static void ReadPalette(JsonElement element, Dictionary<string, Color> palette, List<string> warnings)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                Warn(warnings, "\"palette\" must be an object");
                return;
            }
            foreach (var entry in element.EnumerateObject())
            {
                if (palette.Count >= MaxPaletteEntries)
                {
                    Warn(warnings, $"\"palette\" has more than {MaxPaletteEntries} entries, the rest is ignored");
                    return;
                }
                if (!PaletteName().IsMatch(entry.Name))
                {
                    Warn(warnings, $"palette name \"{Shorten(entry.Name)}\" must be letters, digits, - or _");
                    continue;
                }
                if (entry.Value.ValueKind == JsonValueKind.String && TryParseHex(entry.Value.GetString(), out var color))
                    palette[entry.Name] = color;
                else
                    Warn(warnings, $"palette \"{entry.Name}\" is not a #hex color");
            }
        }

        private static void ReadColors(JsonElement element, string section, Dictionary<string, Color> palette,
            Dictionary<string, Color> target, Func<string, bool> allowed, List<string> warnings)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                Warn(warnings, $"\"{section}\" must be an object");
                return;
            }
            foreach (var entry in element.EnumerateObject())
            {
                if (!allowed(entry.Name))
                {
                    Warn(warnings, $"unknown {section} key \"{Shorten(entry.Name)}\"");
                    continue;
                }
                var text = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() : null;
                if (text != null && text.StartsWith('$'))
                {
                    if (palette.TryGetValue(text[1..], out var named))
                        target[entry.Name] = named;
                    else
                        Warn(warnings, $"{entry.Name}: no palette color \"{Shorten(text)}\"");
                }
                else if (TryParseHex(text, out var color))
                    target[entry.Name] = color;
                else
                    Warn(warnings, text == null
                        ? $"{entry.Name}: must be a string, not {entry.Value.ValueKind.ToString().ToLowerInvariant()}"
                        : $"{entry.Name}: \"{Shorten(text)}\" is not a #hex color or $palette name");
            }
        }

        public static bool TryParseHex(string text, out Color color)
        {
            color = default;
            if (text == null || !HexColor().IsMatch(text))
                return false;
            var hex = text.AsSpan(1);
            if (hex.Length <= 4)
            {
                Span<char> wide = stackalloc char[hex.Length * 2];
                for (var i = 0; i < hex.Length; i++)
                    wide[i * 2] = wide[i * 2 + 1] = hex[i];
                return TryParseHex("#" + new string(wide), out color);
            }
            var value = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (hex.Length == 6)
                value |= 0xFF000000;
            color = Color.FromUInt32(value);
            return true;
        }

        private static string CleanName(string name)
        {
            if (name == null)
                return null;
            var sb = new StringBuilder(Math.Min(name.Length, MaxNameLength));
            foreach (var ch in name)
            {
                if (sb.Length >= MaxNameLength)
                    break;
                // format characters include the bidi overrides
                if (!char.IsControl(ch) && !char.IsSurrogate(ch) && CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.Format)
                    sb.Append(ch);
            }
            var clean = sb.ToString().Trim();
            return clean.Length == 0 ? null : clean;
        }

        internal static string Shorten(string text)
        {
            if (text == null)
                return "null";
            var sb = new StringBuilder();
            foreach (var ch in text)
            {
                if (sb.Length >= 40)
                {
                    sb.Append("...");
                    break;
                }
                sb.Append(char.IsControl(ch) ? '?' : ch);
            }
            return sb.ToString();
        }

        private static void Warn(List<string> warnings, string message)
        {
            if (warnings.Count < MaxWarnings)
                warnings.Add(message);
            else if (warnings.Count == MaxWarnings)
                warnings.Add("more problems not listed");
        }
    }
}
