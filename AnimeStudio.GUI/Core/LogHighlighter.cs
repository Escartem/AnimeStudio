using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnimeStudio.GUI.Core
{
    public enum LogTokenKind
    {
        Text,
        Path,
        Url,
        Number,
        Quoted,
        Type,
        Good,
        Bad,
    }

    public readonly record struct LogToken(int Start, int Length, LogTokenKind Kind);

    public static class LogHighlighter
    {
        private static readonly Regex pattern = new(
            @"(?<url>https?://[^\s""'<>]+)" +
            @"|(?<quoted>""[^""\r\n]*""|(?<!\w)'[^'\r\n]{1,80}'(?!\w))" +
            // folders can have spaces, the last part only with an extension or at the end of a Loading line
            @"|(?<path>(?:[A-Za-z]:[\\/]|\\\\)(?:[^\\/:*?""<>|\r\n]+[\\/])*" +
            @"(?:[^\\/:*?""<>|\r\n,]*?\.[A-Za-z0-9]{1,10}(?=[\s,;:)]|$)|(?<=^Loading .*)[^\\/:*?""<>|\r\n]+$|[^\s\\/:*?""'<>|,]*)" +
            @"|(?:[\w.\-]+[\\/])+[\w.\-]+)" +
            @"|(?<number>\b0x[0-9A-Fa-f]+\b|(?<![\w.])\d+(?:\.\d+)*(?:\s?(?:%|B|KB|MB|GB|TB|ms|s)\b)?)" +
            @"|(?<word>\b[A-Za-z_][\w]*\b)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly HashSet<string> types = new(Enum.GetNames<ClassIDType>().Where(x => x.Length > 3), StringComparer.Ordinal);

        private static readonly HashSet<string> good = new(StringComparer.OrdinalIgnoreCase)
        {
            "done", "success", "successfully", "finished", "loaded", "exported", "saved", "restored", "ready", "ok",
        };

        private static readonly HashSet<string> bad = new(StringComparer.OrdinalIgnoreCase)
        {
            "error", "errors", "failed", "fail", "unable", "invalid", "cancelled", "aborted", "missing", "skipped", "corrupt",
        };

        public static List<LogToken> Tokenize(string text)
        {
            var tokens = new List<LogToken>();
            if (string.IsNullOrEmpty(text))
                return tokens;
            var position = 0;
            foreach (Match match in pattern.Matches(text))
            {
                var kind = KindOf(match);
                if (kind == LogTokenKind.Text)
                    continue;
                if (match.Index > position)
                    tokens.Add(new LogToken(position, match.Index - position, LogTokenKind.Text));
                tokens.Add(new LogToken(match.Index, match.Length, kind));
                position = match.Index + match.Length;
            }
            if (position < text.Length)
                tokens.Add(new LogToken(position, text.Length - position, LogTokenKind.Text));
            return tokens;
        }

        private static LogTokenKind KindOf(Match match)
        {
            if (match.Groups["url"].Success)
                return LogTokenKind.Url;
            if (match.Groups["quoted"].Success)
                return LogTokenKind.Quoted;
            if (match.Groups["path"].Success)
                return LogTokenKind.Path;
            if (match.Groups["number"].Success)
                return LogTokenKind.Number;
            var word = match.Value;
            if (types.Contains(word) || (word.Length > 9 && word.EndsWith("Exception", StringComparison.Ordinal)))
                return LogTokenKind.Type;
            if (good.Contains(word))
                return LogTokenKind.Good;
            if (bad.Contains(word))
                return LogTokenKind.Bad;
            return LogTokenKind.Text;
        }
    }
}
