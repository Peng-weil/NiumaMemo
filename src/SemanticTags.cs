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
        static readonly Regex QuantityPrefix = Pattern(@"(?:金额|预算|总额|成本|价格|单价|数量|总量|评分|分数|目标|指标|占比|比例|利率)$");

        internal static bool ProtectedText(string text)
        {
            return Requirement.IsMatch(text) || Metrics.IsMatch(text);
        }

        internal static bool SafeNode(string value, bool codeList = false)
        {
            if (String.IsNullOrWhiteSpace(value) || !value.Any(Char.IsLetter) || ProtectedText(value) ||
                Regex.IsMatch(value, @"[（）\[\]【】()，,。；;、：:\r\n]")) return false;
            var match = Dates.Match(value);
            if (!match.Success) return true;
            // A dotted identifier can resemble a month/day. Only accept it in
            // explicit tags or alongside another code, with no scheduling cues.
            if (!codeList || !Code.IsMatch(value) || !match.Groups["numeric"].Success ||
                !match.Value.Contains(".") || match.Index + match.Length != value.Length ||
                Candidate(value, match)) return false;
            string prefix = value.Substring(0, match.Index);
            return prefix.Length > 0 && Char.IsLetter(prefix.Last()) && !Before.IsMatch(prefix) &&
                !NonDatePrefix.IsMatch(prefix) && !QuantityPrefix.IsMatch(prefix) && !Soft.IsMatch(prefix);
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
                var parts = TagParts(match);
                bool codes = marked || (parts.Length > 1 && parts.Any(s => Code.IsMatch(s) && SafeNode(s)));
                foreach (string part in parts)
                {
                    if (tags.Count == 12) break;
                    if ((marked || Code.IsMatch(part)) && SafeNode(part, codes)) AddTag(tags, "node", part);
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
