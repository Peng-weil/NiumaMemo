using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LightNote
{
    public sealed class MdSpan
    {
        public int Start, Length;
        public string Kind;
        public MdSpan(int start, int length, string kind) { Start = start; Length = length; Kind = kind; }
    }
    public sealed class MdLine
    {
        public string Raw, Continuation = "", Number = "";
        public int Start, Prefix, Heading, CheckPosition = -1;
        public bool Task, Checked, Bullet, Quote, Code, Fence, Rule;
        public List<MdSpan> Spans = new List<MdSpan>();
    }
    public static class MarkdownSyntax
    {
        static Match Match(string text, string pattern) { return Regex.Match(text, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(80)); }
        public static List<MdLine> Parse(string source)
        {
            source = (source ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            List<MdLine> lines = new List<MdLine>(); bool code = false; char fence = '\0'; int fenceLength = 0, offset = 0;
            foreach (string raw in source.Split('\n'))
            {
                MdLine line = new MdLine { Raw = raw, Start = offset }; offset += raw.Length + 1; lines.Add(line);
                try
                {
                    Match f = Match(raw, @"^\s{0,3}(`{3,}|~{3,})(.*)$");
                    if (f.Success && (!code || (f.Groups[1].Value[0] == fence && f.Groups[1].Length >= fenceLength && String.IsNullOrWhiteSpace(f.Groups[2].Value))))
                    {
                        line.Fence = true; line.Code = true;
                        if (!code) { fence = f.Groups[1].Value[0]; fenceLength = f.Groups[1].Length; }
                        code = !code; continue;
                    }
                    if (code) { line.Code = true; continue; }
                    Match heading = Match(raw, @"^(#{1,6})\s+(.*)$");
                    Match task = Match(raw, @"^(\s*)([-+*])\s+\[([ xX])\]\s?(.*)$");
                    Match bullet = Match(raw, @"^(\s*)([-+*])\s+(.*)$");
                    Match number = Match(raw, @"^(\s*)(\d+)\.\s+(.*)$");
                    Match quote = Match(raw, @"^(\s*)>\s?(.*)$");
                    if (Match(raw, @"^\s{0,3}(?:-{3,}|\*{3,}|_{3,})\s*$").Success) { line.Rule = true; continue; }
                    if (heading.Success) { line.Heading = heading.Groups[1].Length; line.Prefix = heading.Groups[2].Index; }
                    else if (task.Success)
                    {
                        line.Task = true; line.Checked = task.Groups[3].Value != " "; line.CheckPosition = task.Groups[3].Index; line.Prefix = task.Groups[4].Index;
                        line.Continuation = task.Groups[1].Value + task.Groups[2].Value + " [ ] ";
                    }
                    else if (bullet.Success) { line.Bullet = true; line.Prefix = bullet.Groups[3].Index; line.Continuation = bullet.Groups[1].Value + bullet.Groups[2].Value + " "; }
                    else if (number.Success)
                    {
                        line.Number = number.Groups[2].Value + "."; line.Prefix = number.Groups[3].Index;
                        long n; if (!Int64.TryParse(number.Groups[2].Value, out n) || n >= Int64.MaxValue - 1) n = 0;
                        line.Continuation = number.Groups[1].Value + (n + 1).ToString() + ". ";
                    }
                    else if (quote.Success) { line.Quote = true; line.Prefix = quote.Groups[2].Index; line.Continuation = quote.Groups[1].Value + "> "; }
                    Inline(line);
                }
                catch (RegexMatchTimeoutException) { line.Spans.Clear(); }
            }
            return lines;
        }
        static void Inline(MdLine line)
        {
            string raw = line.Raw;
            List<Tuple<int, int>> codeRanges = new List<Tuple<int, int>>();
            foreach (Match m in Regex.Matches(raw, @"(?<![\\`])`([^`\n]+)`", RegexOptions.None, TimeSpan.FromMilliseconds(80)))
            {
                line.Spans.Add(new MdSpan(m.Index, 1, "marker")); line.Spans.Add(new MdSpan(m.Index + 1, m.Length - 2, "code")); line.Spans.Add(new MdSpan(m.Index + m.Length - 1, 1, "marker"));
                codeRanges.Add(Tuple.Create(m.Index, m.Index + m.Length));
            }
            string[] patterns = { @"(?<![\\*])\*\*\*(?=\S)(.+?)(?<=\S)\*\*\*(?!\*)", @"(?<![\\*])\*\*(?=\S)(.+?)(?<=\S)\*\*(?!\*)", @"(?<![\\_])__(?=\S)(.+?)(?<=\S)__(?!_)", @"(?<![\\*])\*(?!\*)(?=\S)(.+?)(?<=\S)\*(?!\*)", @"(?<![\\\w_])_(?!_)(?=\S)(.+?)(?<=\S)_(?![\w_])", @"(?<![\\~])~~(?=\S)(.+?)(?<=\S)~~" };
            string[] kinds = { "bolditalic", "bold", "bold", "italic", "italic", "strike" };
            int[] widths = { 3, 2, 2, 1, 1, 2 };
            for (int i = 0; i < patterns.Length; i++)
            {
                foreach (Match m in Regex.Matches(raw, patterns[i], RegexOptions.None, TimeSpan.FromMilliseconds(80)))
                {
                    if (Inside(m.Index, codeRanges) || m.Index < line.Prefix) continue;
                    line.Spans.Add(new MdSpan(m.Index, widths[i], "marker")); line.Spans.Add(new MdSpan(m.Groups[1].Index, m.Groups[1].Length, kinds[i])); line.Spans.Add(new MdSpan(m.Index + m.Length - widths[i], widths[i], "marker"));
                }
            }
            foreach (Match m in Regex.Matches(raw, @"(?<![\\!])\[([^\]\n]+)\]\(([^)\n]+)\)", RegexOptions.None, TimeSpan.FromMilliseconds(80)))
            {
                if (Inside(m.Index, codeRanges)) continue;
                line.Spans.Add(new MdSpan(m.Index, 1, "marker")); line.Spans.Add(new MdSpan(m.Groups[1].Index, m.Groups[1].Length, "link")); line.Spans.Add(new MdSpan(m.Groups[1].Index + m.Groups[1].Length, m.Length - m.Groups[1].Length - 1, "marker"));
            }
            foreach (Match m in Regex.Matches(raw, @"\\([`*_\[\]#>~\\])", RegexOptions.None, TimeSpan.FromMilliseconds(80)))
                if (!Inside(m.Index, codeRanges)) line.Spans.Add(new MdSpan(m.Index, 1, "marker"));
        }
        static bool Inside(int position, List<Tuple<int, int>> ranges)
        { foreach (Tuple<int, int> r in ranges) if (position >= r.Item1 && position < r.Item2) return true; return false; }
    }
}
