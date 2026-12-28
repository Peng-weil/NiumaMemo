using System;
using System.Text.RegularExpressions;

namespace LightNote
{
    // A user-authored heading and its notes are two paragraphs of the same task.
    // Keep them together in plain text for search, undo and older sync clients.
    // A visual split on an existing sentence never rewrites the stored text.
    internal sealed class TaskCaption
    {
        internal readonly string Title, Detail;
        internal readonly bool Suggested;
        readonly string source;

        TaskCaption(string source, string title, string detail, bool suggested = false)
        {
            this.source = source;
            Title = title; Detail = detail; Suggested = suggested;
        }

        internal static TaskCaption Read(string text, string proposal = null)
        {
            text = (text ?? "").Trim();
            int newline = text.IndexOfAny(new[] { '\r', '\n' });
            if (newline > 0)
                return new TaskCaption(text, text.Substring(0, newline).TrimEnd(), text.Substring(newline).TrimStart());

            // Only use a proposed headline at confirmation time. It is never a
            // substitute for the verified body, even if the model omits a clause.
            int split = Separator(text);
            if (CanSuggest(text, proposal))
            {
                if (split > 0 && text.Substring(0, split).TrimEnd() == proposal)
                    return new TaskCaption(text, proposal, text.Substring(split + 1).TrimStart());
                return new TaskCaption(text, proposal, text, true);
            }
            if (split < 0) return new TaskCaption(text, text, "");
            return new TaskCaption(text, text.Substring(0, split).TrimEnd(), text.Substring(split + 1).TrimStart());
        }

        static int Separator(string text)
        {
            if (text.Length < 10) return -1;
            int depth = 0;
            for (int i = 0; i < text.Length - 1; i++)
            {
                char c = text[i];
                if ("（(【[「《“".IndexOf(c) >= 0) { depth++; continue; }
                if ("）)】]」》”".IndexOf(c) >= 0) { if (depth > 0) depth--; continue; }
                if (depth > 0 || "，,；;。！：".IndexOf(c) < 0 || i < 3) continue;
                if (c == ',' && Char.IsDigit(text[i-1]) && Char.IsDigit(text[i+1])) continue;
                if (c != '：' && text.Length < 13) continue;
                var first = text.Substring(0, i).TrimEnd();
                if (first.Length < 3 || text.Substring(i + 1).Trim().Length < 3) continue;
                // A condition on its own is not a useful heading.
                if (Regex.IsMatch(first, @"^(若|如果|除非|只要|为了|因为|考虑到|由于|请注意|假如|等到|在.+之前|当.+时)")) return -1;
                return i;
            }
            return -1;
        }

        static bool CanSuggest(string body, string proposal)
        {
            if (body.Length < 18 || String.IsNullOrWhiteSpace(proposal) || proposal.Length < 4 ||
                proposal.Length > 20 || proposal.Length * 4 > body.Length * 3 ||
                Regex.IsMatch(proposal, @"[，,。；;：:！？!?\p{C}]")) return false;
            // Permit compression, but no invented words, dates, codes or numbers.
            int offset = 0;
            foreach (char c in proposal)
            {
                if (Char.IsWhiteSpace(c)) continue;
                int next = body.IndexOf(c, offset);
                if (next < 0) return false;
                offset = next + 1;
            }
            foreach (Match token in Regex.Matches(proposal, @"[A-Za-z0-9]+(?:[.\-][A-Za-z0-9]+)*"))
                if (!Regex.IsMatch(body, @"(?<![A-Za-z0-9])" + Regex.Escape(token.Value) + @"(?![A-Za-z0-9])")) return false;
            foreach (var word in new[] { "不", "未", "禁止", "勿", "暂缓", "取消", "无需", "避免" })
                if (body.Contains(word) && !proposal.Contains(word)) return false;
            return true;
        }

        internal string Compose(string title, string detail)
        {
            title = title.Trim();
            detail = detail.Trim().Replace("\r\n", "\n").Replace('\r', '\n');
            if (!Suggested && title == Title && detail == Detail.Replace("\r\n", "\n").Replace('\r', '\n'))
                return source;
            return detail == "" || title == detail ? title : title + "\n" + detail;
        }
    }
}
