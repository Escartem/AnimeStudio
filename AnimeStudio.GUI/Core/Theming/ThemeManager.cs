using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AnimeStudio.App;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AnimeStudio.GUI.Core.Theming
{
    using Color = Avalonia.Media.Color;

    // dark and light are embedded, every other theme is a file in the themes folder
    public static partial class ThemeManager
    {
        public const string SystemId = "System";
        public const string Extension = ".astheme";
        private const int MaxThemeFiles = 64;

        private static readonly string[] builtInIds = { "dark", "light" };

        private static readonly HashSet<string> colorTypedKeys = new(StringComparer.Ordinal)
        {
            "AppAccentColor", "AppCheckerLightColor", "AppCheckerDarkColor",
        };

        private static ThemeDefinition builtInDark;
        private static ThemeDefinition builtInLight;
        private static HashSet<string> colorKeys;
        private static List<ThemeDefinition> themes = new();
        private static ResourceDictionary applied;
        private static bool followsSystem;

        public static string ThemesDirectory => AppPaths.ThemesDirectory;

        public static IReadOnlyList<ThemeDefinition> Themes => themes;

        public static ThemeDefinition Current { get; private set; }

        [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9 ._()-]{0,63}$")]
        private static partial Regex ThemeId();

        private static void LoadBuiltIns()
        {
            builtInDark ??= LoadBuiltIn("dark");
            builtInLight ??= LoadBuiltIn("light");
            colorKeys ??= builtInDark.Colors.Keys.Intersect(builtInLight.Colors.Keys).ToHashSet(StringComparer.Ordinal);
        }

        public static void Load()
        {
            LoadBuiltIns();
            var found = new Dictionary<string, ThemeDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                [builtInDark.Id] = builtInDark,
                [builtInLight.Id] = builtInLight,
            };
            foreach (var theme in LoadFolder())
                found[theme.Id] = theme;

            themes = found.Values
                .OrderBy(x => x.Id.Equals("dark", StringComparison.OrdinalIgnoreCase) ? 0 : x.Id.Equals("light", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static ThemeDefinition Find(string id) =>
            themes.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));

        public static void Apply(string id)
        {
            var app = Application.Current;
            if (app == null)
                return;
            if (builtInDark == null)
                Load();

            var theme = string.Equals(id, SystemId, StringComparison.OrdinalIgnoreCase) ? null : Find(id);
            if (theme == null && !string.Equals(id, SystemId, StringComparison.OrdinalIgnoreCase))
                Logger.Warning($"Theme \"{ThemeParser.Shorten(id)}\" not found in {ThemesDirectory}, following the system theme");

            followsSystem = theme == null;
            app.ActualThemeVariantChanged -= OnSystemVariantChanged;
            if (followsSystem)
            {
                app.RequestedThemeVariant = ThemeVariant.Default;
                app.ActualThemeVariantChanged += OnSystemVariantChanged;
                ApplyFluent(app, Find("dark") ?? builtInDark);
                ApplyFluent(app, Find("light") ?? builtInLight);
                ApplyColors(app, SystemTheme(app));
            }
            else
            {
                // colors first, changing the variant makes the controls look them up
                ApplyColors(app, theme);
                app.RequestedThemeVariant = theme.Variant;
            }
        }

        private static void OnSystemVariantChanged(object sender, EventArgs e)
        {
            if (followsSystem && sender is Application app)
                ApplyColors(app, SystemTheme(app));
        }

        private static ThemeDefinition SystemTheme(Application app) =>
            app.ActualThemeVariant == ThemeVariant.Light ? Find("light") ?? builtInLight : Find("dark") ?? builtInDark;

        private static void ApplyColors(Application app, ThemeDefinition theme)
        {
            var fallback = theme.Variant == ThemeVariant.Light ? builtInLight : builtInDark;

            var resources = new ResourceDictionary();
            foreach (var key in colorKeys)
            {
                var color = theme.Colors.TryGetValue(key, out var set) ? set : fallback.Colors[key];
                resources[key] = colorTypedKeys.Contains(key) ? color : new SolidColorBrush(color);
            }
            var merged = app.Resources.MergedDictionaries;
            var index = applied == null ? -1 : merged.IndexOf(applied);
            if (index >= 0)
                merged[index] = resources;
            else
                merged.Add(resources);
            applied = resources;
            ApplyFluent(app, theme);
            Current = theme;
        }

        private static void ApplyFluent(Application app, ThemeDefinition theme)
        {
            var fallback = theme.Variant == ThemeVariant.Light ? builtInLight : builtInDark;
            var fluent = app.Styles.OfType<FluentTheme>().FirstOrDefault();
            if (fluent != null && fluent.Palettes.TryGetValue(theme.Variant, out var palette))
            {
                foreach (var key in ThemeParser.FluentKeys)
                {
                    if (theme.Fluent.TryGetValue(key, out var color) || fallback.Fluent.TryGetValue(key, out color))
                        SetFluent(palette, key, color);
                }
            }
        }

        private static void SetFluent(ColorPaletteResources palette, string key, Color color)
        {
            switch (key)
            {
                case "Accent": palette.Accent = color; break;
                case "RegionColor": palette.RegionColor = color; break;
                case "ErrorText": palette.ErrorText = color; break;
                case "ListLow": palette.ListLow = color; break;
                case "ListMedium": palette.ListMedium = color; break;
                case "AltHigh": palette.AltHigh = color; break;
                case "AltLow": palette.AltLow = color; break;
                case "AltMedium": palette.AltMedium = color; break;
                case "AltMediumHigh": palette.AltMediumHigh = color; break;
                case "AltMediumLow": palette.AltMediumLow = color; break;
                case "BaseHigh": palette.BaseHigh = color; break;
                case "BaseLow": palette.BaseLow = color; break;
                case "BaseMedium": palette.BaseMedium = color; break;
                case "BaseMediumHigh": palette.BaseMediumHigh = color; break;
                case "BaseMediumLow": palette.BaseMediumLow = color; break;
                case "ChromeAltLow": palette.ChromeAltLow = color; break;
                case "ChromeBlackHigh": palette.ChromeBlackHigh = color; break;
                case "ChromeBlackLow": palette.ChromeBlackLow = color; break;
                case "ChromeBlackMedium": palette.ChromeBlackMedium = color; break;
                case "ChromeBlackMediumLow": palette.ChromeBlackMediumLow = color; break;
                case "ChromeDisabledHigh": palette.ChromeDisabledHigh = color; break;
                case "ChromeDisabledLow": palette.ChromeDisabledLow = color; break;
                case "ChromeGray": palette.ChromeGray = color; break;
                case "ChromeHigh": palette.ChromeHigh = color; break;
                case "ChromeLow": palette.ChromeLow = color; break;
                case "ChromeMedium": palette.ChromeMedium = color; break;
                case "ChromeMediumLow": palette.ChromeMediumLow = color; break;
                case "ChromeWhite": palette.ChromeWhite = color; break;
            }
        }

        private static ThemeDefinition LoadBuiltIn(string id)
        {
            using var stream = typeof(ThemeManager).Assembly.GetManifestResourceStream($"AnimeStudio.GUI.Themes.{id}{Extension}")
                ?? throw new InvalidOperationException($"Built-in theme {id} is missing");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var warnings = new List<string>();
            var theme = ThemeParser.Parse(id, memory.ToArray(), true, null, null, warnings);
            if (warnings.Count > 0)
                throw new InvalidOperationException($"Built-in theme {id}: {string.Join(", ", warnings)}");
            return theme;
        }

        private static IEnumerable<ThemeDefinition> LoadFolder()
        {
            var directory = ThemesDirectory;
            IEnumerable<FileInfo> files;
            try
            {
                if (!Directory.Exists(directory))
                    yield break;
                files = new DirectoryInfo(directory).EnumerateFiles("*" + Extension, SearchOption.TopDirectoryOnly)
                    .Where(x => x.Extension.Equals(Extension, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(MaxThemeFiles + 1)
                    .ToList();
            }
            catch (Exception e)
            {
                Logger.Warning($"Unable to list the themes in {directory}: {e.Message}");
                yield break;
            }

            var count = 0;
            foreach (var file in files)
            {
                if (++count > MaxThemeFiles)
                {
                    Logger.Warning($"More than {MaxThemeFiles} themes in {directory}, the rest is ignored");
                    yield break;
                }
                if (IsBuiltInId(Path.GetFileNameWithoutExtension(file.Name)))
                {
                    Logger.Info($"Theme file {file.Name} skipped: this theme is part of AnimeStudio, give the file another name to use it");
                    continue;
                }
                var theme = LoadFile(file);
                if (theme != null)
                    yield return theme;
            }
        }

        private static bool IsBuiltInId(string id) => builtInIds.Contains(id, StringComparer.OrdinalIgnoreCase);

        // From the folder of an older version, where dark and light could be edited. They get another name,
        // the result is the theme to use when it was current.
        public static string CopyOldThemes(string current)
        {
            LoadBuiltIns();
            foreach (var path in AppPaths.FilesNextToExe("themes", "*" + Extension))
            {
                var id = Path.GetFileNameWithoutExtension(path);
                if (!IsBuiltInId(id))
                {
                    AppPaths.CopyOnce(path, Path.Combine(ThemesDirectory, Path.GetFileName(path)));
                    continue;
                }
                var custom = $"{id} (custom)";
                if (IsEdited(path, id) && AppPaths.CopyOnce(path, Path.Combine(ThemesDirectory, custom + Extension)) && string.Equals(current, id, StringComparison.OrdinalIgnoreCase))
                    current = custom;
            }
            return current;
        }

        private static bool IsEdited(string path, string id)
        {
            var theme = LoadFile(new FileInfo(path));
            var builtIn = id.Equals("light", StringComparison.OrdinalIgnoreCase) ? builtInLight : builtInDark;
            return theme != null && (theme.Variant != builtIn.Variant
                || theme.Colors.Any(x => builtIn.Colors[x.Key] != x.Value && (x.Key != "AppLogWarningBrush" || x.Value != Color.Parse("#DCDCAA")))
                || theme.Fluent.Any(x => !builtIn.Fluent.TryGetValue(x.Key, out var color) || color != x.Value));
        }

        private static ThemeDefinition LoadFile(FileInfo file)
        {
            var id = Path.GetFileNameWithoutExtension(file.Name);
            if (!ThemeId().IsMatch(id))
            {
                Logger.Warning($"Theme file \"{ThemeParser.Shorten(file.Name)}\" skipped: the name must be letters, digits, spaces, '.', '-', '_' or parentheses");
                return null;
            }
            // plain files only, a link could point anywhere
            if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0)
            {
                Logger.Warning($"Theme file {file.Name} skipped: links are not followed");
                return null;
            }

            var warnings = new List<string>();
            try
            {
                var theme = ThemeParser.Parse(id, ReadCapped(file.FullName), false, file.FullName, colorKeys, warnings);
                foreach (var warning in warnings)
                    Logger.Warning($"Theme {file.Name}: {warning}");
                return theme;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)
            {
                Logger.Warning($"Theme {file.Name} not loaded: {ThemeParser.Shorten(e.Message)}");
                return null;
            }
        }

        // the file can lie about its length
        private static byte[] ReadCapped(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
            var buffer = new byte[ThemeParser.MaxFileBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
                total += read;
            if (total > ThemeParser.MaxFileBytes)
                throw new FormatException($"larger than {ThemeParser.MaxFileBytes / 1024} KB");
            return buffer.AsSpan(0, total).ToArray();
        }

        public static void WriteExamples()
        {
            var directory = Directory.CreateDirectory(Path.Combine(ThemesDirectory, "examples")).FullName;
            foreach (var id in builtInIds)
            {
                using var stream = typeof(ThemeManager).Assembly.GetManifestResourceStream($"AnimeStudio.GUI.Themes.{id}{Extension}");
                using var file = File.Create(Path.Combine(directory, id + Extension));
                stream.CopyTo(file);
            }
        }
    }
}
