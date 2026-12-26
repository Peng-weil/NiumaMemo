using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LightNote
{
    internal static partial class LocalTaskParser
    {
        // Parentheses are also used for requirements. Without a semantic model,
        // accept only code-shaped annotations or explicitly marked labels.
        static readonly Regex Annotation = Pattern(
            @"(?:（(?<value>[^（）\[\]【】()]+)）|\((?<value>[^（）\[\]【】()]+)\)|" +
            @"【(?<value>[^（）\[\]【】()]+)】|\[(?<value>[^（）\[\]【】()]+)\])");
        static readonly Regex Code = Pattern(
            @"^[\p{L}]{1,20}[\s_-]?[a-z]?[0-9]{1,6}(?:[-.][a-z0-9]{1,6})*$");
        static readonly Regex Requirement = Pattern(
            @"不(?!晚于)|勿|禁止|严禁|切勿|务必|须|不能|无需|未完成|避免|至少|至多|超过|含税|[<>≤≥=%％]");

        internal static bool ProtectedText(string text)
        {
            return Requirement.IsMatch(text) || Metrics.IsMatch(text);
        }

        internal static bool SafeNode(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Any(Char.IsLetter) &&
                !ProtectedText(value) && !Dates.IsMatch(value) &&
                !Regex.IsMatch(value, @"[（）\[\]【】()，,。；;、：:\r\n]");
        }

        internal static void AddTag(List<MemoTag> tags, string kind, string text)
        {
            if (tags.Count >= 12 || String.IsNullOrWhiteSpace(text)) return;
            tags.Add(new MemoTag(kind, text));
            if (!MemoTag.Valid(tags)) tags.RemoveAt(tags.Count - 1);
        }

        static string[] TagParts(Match match)
        {
            return match.Groups["value"].Value.Split('、', '，', ',', ';', '；')
                .Select(x => x.Trim()).ToArray();
        }

        static void FindNodes(string text, List<MemoTag> tags)
        {
            // Keep existing free-standing milestones and work events as a
            // compatibility path. Delimited IDs need no project vocabulary.
            int covered = 0;
            foreach (Match match in Annotation.Matches(text).Cast<Match>().Concat(Numbered.Matches(text).Cast<Match>())
                .Concat(WorkEvent.Matches(text).Cast<Match>()).OrderBy(m => m.Index))
            {
                if (tags.Count == 12) break;
                if (match.Index < covered) continue;
                if (!match.Groups["value"].Success)
                {
                    AddTag(tags, "node", match.Value);
                    continue;
                }
                bool marked = match.Value[0] == '【' || match.Value[0] == '[';
                bool complete = true;
                foreach (string part in TagParts(match))
                {
                    if (tags.Count == 12) break;
                    if ((marked || Code.IsMatch(part)) && SafeNode(part)) AddTag(tags, "node", part);
                    else complete = false;
                }
                if (complete) covered = match.Index + match.Length;
            }
        }

        internal static string TaggedTitle(string title, List<MemoTag> tags)
        {
            var nodes = tags.Where(t => t.Kind == "node").Select(t => t.Text).ToList();
            if (nodes.Count == 0) return title;
            // Only remove a wrapper when every part has its own retained tag.
            // Keep unknown notes and mixed content intact, even at the tag limit.
            string result = Annotation.Replace(title, m => {
                // A code between words can be part of the sentence itself,
                // e.g. the object in “核对（A1）的尺寸”.
                int end = m.Index + m.Length;
                if (m.Index > 0 && end < title.Length && Char.IsLetterOrDigit(title[m.Index - 1]) &&
                    Char.IsLetterOrDigit(title[end])) return m.Value;
                return TagParts(m).All(s => nodes.Contains(s, StringComparer.OrdinalIgnoreCase)) ? "" : m.Value;
            });
            result = result.Trim(' ', '，', ',', '；', ';', '：', ':');
            foreach (string node in nodes) result = WithoutMilestone(result, node);
            return result.Any(Char.IsLetterOrDigit) ? result : title;
        }
    }
}
