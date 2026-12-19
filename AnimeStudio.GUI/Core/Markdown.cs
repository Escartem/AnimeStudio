using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeStudio.GUI.Core
{
    public abstract record MarkdownBlock;
    // Level is 0 for a paragraph
    public sealed record MarkdownText(int Level, IReadOnlyList<MarkdownSpan> Spans) : MarkdownBlock;
    public sealed record MarkdownCode(string Text) : MarkdownBlock;
    public sealed record MarkdownQuote(IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock;
    public sealed record MarkdownList(IReadOnlyList<MarkdownItem> Items) : MarkdownBlock;
    public sealed record MarkdownTable(IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownSpan>>> Rows) : MarkdownBlock;
    public sealed record MarkdownRule : MarkdownBlock;

    public sealed record MarkdownItem(string Marker, IReadOnlyList<MarkdownBlock> Blocks);
    public sealed record MarkdownSpan(string Text, bool Bold = false, bool Italic = false, bool Code = false, string Url = null);

    // The common part of Markdown, the rest stays as plain text.
    public static partial class Markdown
    {
        private const int MaxDepth = 16;

        [GeneratedRegex(@"^ *(?<fence>`{3,}|~{3,})[^`]*$")]
        private static partial Regex Fence();

        [GeneratedRegex(@"^ *(?<level>#{1,6}) +(?<text>.*?[^ ].*?)(?: +#+)? *$")]
        private static partial Regex Heading();

        [GeneratedRegex(@"^ *(?:={2,}|(?<second>-{2,})) *$")]
        private static partial Regex Underline();

        [GeneratedRegex(@"^ *(?:(?:- *){3,}|(?:\* *){3,}|(?:_ *){3,})$")]
        private static partial Regex Rule();

        [GeneratedRegex(@"^ *(?:(?<bullet>[-*+])|(?<number>\d{1,9})(?<end>[.)]))(?:(?<space> +)(?<text>[^ ].*)| *$)")]
        private static partial Regex Item();

        [GeneratedRegex(@"^ *\|? *:?-+:? *(?:\| *:?-+:? *)*\|? *$")]
        private static partial Regex TableLine();

        [GeneratedRegex(@"(?<!\\)\|")]
        private static partial Regex CellEnd();

        [GeneratedRegex(@"( *|\\)\n")]
        private static partial Regex LineEnd();

        [GeneratedRegex(@"\G\(\s*(?:<(?<url>[^<>]*)>|(?<url>(?:[^\s()]|\([^\s()]*\))*))(?:\s+(?:""[^""]*""|'[^']*'))?\s*\)")]
        private static partial Regex Target();

        [GeneratedRegex(@"\G<(?<url>https?://[^\s<>]+)>", RegexOptions.IgnoreCase)]
        private static partial Regex AngleUrl();

        [GeneratedRegex(@"\Ghttps?://[^\s<>`]+", RegexOptions.IgnoreCase)]
        private static partial Regex BareUrl();

        public static IReadOnlyList<MarkdownBlock> Parse(string text) =>
            ParseBlocks((text ?? string.Empty).ReplaceLineEndings("\n").Replace("\t", "    ").Split('\n'), 0);

        private static List<MarkdownBlock> ParseBlocks(IReadOnlyList<string> lines, int depth)
        {
            var blocks = new List<MarkdownBlock>();
            var paragraph = new List<string>();
            for (var i = 0; i < lines.Count;)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    EndParagraph(0);
                    i++;
                }
                else if (paragraph.Count > 0 && Underline().Match(line) is { Success: true } underline)
                {
                    EndParagraph(underline.Groups["second"].Success ? 2 : 1);
                    i++;
                }
                else if (Indent(line) >= 4)
                {
                    if (paragraph.Count > 0)
                    {
                        paragraph.Add(line);
                        i++;
                        continue;
                    }
                    var code = new List<string>();
                    for (; i < lines.Count && (Indent(lines[i]) >= 4 || string.IsNullOrWhiteSpace(lines[i])); i++)
                        code.Add(Unindent(lines[i], 4));
                    blocks.Add(new MarkdownCode(string.Join('\n', code).TrimEnd()));
                }
                else if (Fence().Match(line) is { Success: true } fence)
                {
                    EndParagraph(0);
                    var mark = fence.Groups["fence"].Value;
                    var code = new List<string>();
                    for (i++; i < lines.Count && !IsFenceEnd(lines[i], mark); i++)
                        code.Add(Unindent(lines[i], Indent(line)));
                    i++;
                    blocks.Add(new MarkdownCode(string.Join('\n', code)));
                }
                else if (Heading().Match(line) is { Success: true } heading)
                {
                    EndParagraph(0);
                    blocks.Add(new MarkdownText(heading.Groups["level"].Length, ParseSpans(heading.Groups["text"].Value)));
                    i++;
                }
                else if (Rule().IsMatch(line))
                {
                    EndParagraph(0);
                    blocks.Add(new MarkdownRule());
                    i++;
                }
                else if (depth < MaxDepth && IsQuote(line))
                {
                    EndParagraph(0);
                    var quoted = new List<string>();
                    for (; i < lines.Count && IsQuote(lines[i]); i++)
                        quoted.Add(Unindent(lines[i].TrimStart()[1..], 1));
                    blocks.Add(new MarkdownQuote(ParseBlocks(quoted, depth + 1)));
                }
                else if (depth < MaxDepth && IsItem(line, paragraph.Count > 0))
                {
                    EndParagraph(0);
                    blocks.Add(ParseList(lines, ref i, depth));
                }
                else if (IsTable(lines, i))
                {
                    EndParagraph(0);
                    var rows = new List<IReadOnlyList<IReadOnlyList<MarkdownSpan>>> { Cells(line).ConvertAll(ParseSpans) };
                    for (i += 2; i < lines.Count && lines[i].Contains('|'); i++)
                        rows.Add(Cells(lines[i]).ConvertAll(ParseSpans));
                    blocks.Add(new MarkdownTable(rows));
                }
                else
                {
                    paragraph.Add(line);
                    i++;
                }
            }
            EndParagraph(0);
            return blocks;

            void EndParagraph(int level)
            {
                if (paragraph.Count == 0)
                    return;
                var text = string.Join('\n', paragraph.Select(x => x.TrimStart())).TrimEnd();
                // two spaces or a backslash at the end keep the line break
                blocks.Add(new MarkdownText(level, ParseSpans(LineEnd().Replace(text, x => x.Length > 2 || x.Value[0] == '\\' ? "\n" : " "))));
                paragraph.Clear();
            }
        }

        private static MarkdownList ParseList(IReadOnlyList<string> lines, ref int i, int depth)
        {
            var items = new List<MarkdownItem>();
            var first = Item().Match(lines[i]);
            var ordered = first.Groups["number"].Success;
            var number = ordered ? int.Parse(first.Groups["number"].Value) : 0;
            while (i < lines.Count && Item().Match(lines[i]) is { Success: true } item && !Rule().IsMatch(lines[i])
                && item.Groups["bullet"].Value == first.Groups["bullet"].Value && item.Groups["end"].Value == first.Groups["end"].Value)
            {
                var indent = Indent(lines[i]);
                var marker = item.Groups["bullet"].Length + item.Groups["number"].Length + item.Groups["end"].Length;
                var content = indent + marker + (item.Groups["space"].Length is > 0 and <= 4 and var space ? space : 1);
                var inner = new List<string> { lines[i][Math.Min(content, lines[i].Length)..] };
                for (i++; i < lines.Count; i++)
                {
                    var line = lines[i];
                    if (string.IsNullOrWhiteSpace(line))
                        inner.Add(string.Empty);
                    // two spaces are enough to nest under a number
                    else if (Indent(line) >= Math.Min(content, indent + 2))
                        inner.Add(Unindent(line, content));
                    else if (inner[^1].Length > 0 && !StartsBlock(line))
                        inner.Add(line);
                    else
                        break;
                }
                items.Add(new MarkdownItem(ordered ? $"{number++}{first.Groups["end"].Value}" : "\u2022", ParseBlocks(inner, depth + 1)));
            }
            return new MarkdownList(items);
        }

        private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

        private static string Unindent(string line, int count) => line[Math.Min(Indent(line), count)..];

        private static bool IsQuote(string line) => line.TrimStart().StartsWith('>');

        private static bool IsFenceEnd(string line, string mark) => line.Trim() is var text && text.Length >= mark.Length && text.All(x => x == mark[0]);

        // a wrapped line can start with a number and a dot
        private static bool IsItem(string line, bool inParagraph) =>
            Item().Match(line) is { Success: true } item && (!inParagraph || item.Groups["text"].Success && item.Groups["number"].Value is "" or "1");

        private static bool StartsBlock(string line) => Fence().IsMatch(line) || Heading().IsMatch(line) || Rule().IsMatch(line) || IsQuote(line) || Item().IsMatch(line);

        private static bool IsTable(IReadOnlyList<string> lines, int i) =>
            i + 1 < lines.Count && lines[i].Contains('|') && TableLine().IsMatch(lines[i + 1]) && Cells(lines[i]).Count == Cells(lines[i + 1]).Count;

        private static List<string> Cells(string line)
        {
            var cells = CellEnd().Split(line).Select(x => x.Trim().Replace("\\|", "|")).ToList();
            if (cells[0].Length == 0)
                cells.RemoveAt(0);
            if (cells.Count > 0 && cells[^1].Length == 0)
                cells.RemoveAt(cells.Count - 1);
            return cells;
        }

        private sealed class Token
        {
            public string Text;
            public bool Bold;
            public bool Italic;
            public bool Code;
            public string Url;

            public char Mark;
            public int Length;
            public int Count;
            public bool Opens;
            public bool Closes;
        }

        private static IReadOnlyList<MarkdownSpan> ParseSpans(string text)
        {
            var spans = new List<MarkdownSpan>();
            foreach (var token in Tokenize(text, true))
            {
                var span = new MarkdownSpan(token.Text, token.Bold, token.Italic, token.Code, token.Url);
                if (spans.Count > 0 && spans[^1] with { Text = span.Text } == span)
                    spans[^1] = span with { Text = spans[^1].Text + span.Text };
                else if (span.Text.Length > 0)
                    spans.Add(span);
            }
            return spans;
        }

        private static List<Token> Tokenize(string text, bool links)
        {
            var tokens = new List<Token>();
            var plain = new StringBuilder();
            for (var i = 0; i < text.Length;)
            {
                var c = text[i];
                if (c == '\\' && i + 1 < text.Length && char.IsAscii(text[i + 1]) && IsMark(text[i + 1]))
                {
                    plain.Append(text[i + 1]);
                    i += 2;
                }
                else if (c == '`')
                {
                    var end = CodeEnd(text, i, out var length);
                    if (end > 0)
                    {
                        var code = text[(i + length)..(end - length)];
                        if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0)
                            code = code[1..^1];
                        Add(new Token { Text = code, Code = true });
                        i = end;
                    }
                    else
                    {
                        plain.Append(c, length);
                        i += length;
                    }
                }
                else if (c is '*' or '_')
                {
                    var length = RunLength(text, i);
                    var before = i > 0 ? text[i - 1] : ' ';
                    var after = i + length < text.Length ? text[i + length] : ' ';
                    var opens = !char.IsWhiteSpace(after) && (!IsMark(after) || char.IsWhiteSpace(before) || IsMark(before));
                    var closes = !char.IsWhiteSpace(before) && (!IsMark(before) || char.IsWhiteSpace(after) || IsMark(after));
                    // not inside of a word, for snake_case
                    if (c == '_')
                        (opens, closes) = (opens && (!closes || IsMark(before)), closes && (!opens || IsMark(after)));
                    Add(new Token { Mark = c, Length = length, Count = length, Opens = opens, Closes = closes });
                    i += length;
                }
                else if (c == '!' && i + 1 < text.Length && text[i + 1] == '[')
                {
                    plain.Append("![");
                    i += 2;
                }
                else if (links && FindLink(text, i, out var label, out var url) is var end && end > 0)
                {
                    if (label == null)
                        Add(new Token { Text = url, Url = url });
                    else
                    {
                        foreach (var token in Tokenize(label, false))
                        {
                            token.Url = IsWeb(url) ? url : null;
                            Add(token);
                        }
                    }
                    i = end;
                }
                else
                {
                    plain.Append(c);
                    i++;
                }
            }
            Flush();
            Emphasize(tokens);
            return tokens;

            void Add(Token token)
            {
                Flush();
                tokens.Add(token);
            }

            void Flush()
            {
                if (plain.Length > 0)
                    tokens.Add(new Token { Text = plain.ToString() });
                plain.Clear();
            }
        }

        // Pairs the runs of * and _ like CommonMark, the ones left alone become text.
        private static void Emphasize(List<Token> tokens)
        {
            for (var i = 0; i < tokens.Count; i++)
            {
                var closer = tokens[i];
                for (var j = i - 1; j >= 0 && closer.Closes && closer.Count > 0; j--)
                {
                    var opener = tokens[j];
                    if (!opener.Opens || opener.Mark != closer.Mark || opener.Count == 0)
                        continue;
                    // *a**b**c* is one pair around another
                    if ((opener.Closes || closer.Opens) && (opener.Length + closer.Length) % 3 == 0 && opener.Length % 3 != 0)
                        continue;
                    var used = Math.Min(2, Math.Min(opener.Count, closer.Count));
                    foreach (var token in tokens.Skip(j + 1).Take(i - j - 1))
                    {
                        token.Bold |= used == 2;
                        token.Italic |= used == 1;
                        token.Opens = token.Closes = false;
                    }
                    opener.Count -= used;
                    closer.Count -= used;
                    j++;
                }
            }
            foreach (var token in tokens.Where(x => x.Mark != 0))
            {
                token.Text = new string(token.Mark, token.Count);
                token.Mark = '\0';
                token.Opens = token.Closes = false;
            }
        }

        private static int RunLength(string text, int start)
        {
            var end = start;
            while (end < text.Length && text[end] == text[start])
                end++;
            return end - start;
        }

        private static int CodeEnd(string text, int start, out int length)
        {
            length = RunLength(text, start);
            for (var i = start + length; (i = text.IndexOf('`', i)) >= 0;)
            {
                var run = RunLength(text, i);
                i += run;
                if (run == length)
                    return i;
            }
            return -1;
        }

        // The end of the link that starts here or -1, the label is null for an address alone.
        private static int FindLink(string text, int start, out string label, out string url)
        {
            label = null;
            url = null;
            if (text[start] == '[')
            {
                var end = LabelEnd(text, start);
                if (end < 0 || Target().Match(text, end + 1) is not { Success: true } target)
                    return -1;
                label = text[(start + 1)..end];
                url = target.Groups["url"].Value;
                return string.IsNullOrWhiteSpace(label) ? -1 : target.Index + target.Length;
            }
            if (AngleUrl().Match(text, start) is { Success: true } angle && IsWeb(angle.Groups["url"].Value))
            {
                url = angle.Groups["url"].Value;
                return start + angle.Length;
            }
            if (start > 0 && char.IsLetterOrDigit(text[start - 1]) || BareUrl().Match(text, start) is not { Success: true } bare)
                return -1;
            url = bare.Value;
            while (url.Length > 0 && (".,;:!?'\"*_|]".Contains(url[^1]) || url[^1] == ')' && url.Count(x => x == ')') > url.Count(x => x == '(')))
                url = url[..^1];
            return IsWeb(url) ? start + url.Length : -1;
        }

        private static int LabelEnd(string text, int start)
        {
            var depth = 0;
            for (var i = start; i < text.Length; i++)
            {
                if (text[i] == '\\')
                    i++;
                else if (text[i] == '`')
                    i = CodeEnd(text, i, out var length) is var end && end > 0 ? end - 1 : i + length - 1;
                else if (text[i] == '[')
                    depth++;
                else if (text[i] == ']' && --depth == 0)
                    return i;
            }
            return -1;
        }

        private static bool IsMark(char c) => char.IsPunctuation(c) || char.IsSymbol(c);

        private static bool IsWeb(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
