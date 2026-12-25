using System;
using System.Text.RegularExpressions;

namespace LightNote
{
    internal static class PlanDates
    {
        // Only normalize explicit deadline phrases. Keep the decimal form so the
        // shared parser can still rule out versions, measurements and thresholds.
        static readonly Regex ExtraCue = new Regex(
            @"(?<![0-9./-])(?<date>(?:[0-9]{4}(?<sep>[./-]))?[0-9]{1,2}(?(sep)\k<sep>|[./-])[0-9]{1,2})\s*[号日]\s*(?:[之以]?前(?![往进后台瞻沿期任景端置])|截止|到期)" +
            @"|(?<![上下每])(?<week>下下|下)个?(?:周|星期|礼拜)\s*[之以]?前(?![往进后台瞻沿期任景端置])",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

        public static bool TryExtract(string text, DateTime day, out string title, out DateTime due)
        {
            string ignored;
            return TryExtract(text, day, out title, out due, out ignored);
        }

        internal static bool TryExtract(string text, DateTime day, out string title, out DateTime due, out string dateLabel)
        {
            title = text;
            due = default(DateTime);
            dateLabel = null;
            if (String.IsNullOrWhiteSpace(text) || text.Length > 3000) return false;
            string source = text.Trim();
            if (source.Contains("\r") || source.Contains("\n")) return false;
            string normalized = null;
            try
            {
                // A leading “我计划” introduces the whole plan. Do not strip
                // “计划” from a title such as “工作计划” or “计划书”.
                source = Regex.Replace(source, @"^我?计划\s*(?=[0-9]{1,4}[./年月-]|(?:这|本|下下?)个?(?:周|星期|礼拜)|[今明后]天)", "");
                Match cue = ExtraCue.Match(source);
                if (cue.Success)
                {
                    if (cue.NextMatch().Success) return false;
                    // Before the start of next week means the Sunday of this week.
                    normalized = cue.Groups["week"].Success
                        ? (cue.Groups["week"].Value == "下下" ? "下周日之前" : "这周日之前")
                        : cue.Groups["date"].Value + "之前";
                    source = source.Remove(cue.Index, cue.Length).Insert(cue.Index, normalized);
                }
            }
            catch (RegexMatchTimeoutException) { return false; }

            TaskInsight parsed = LocalTaskParser.ParsePlan(source, day);
            DateTime date;
            // 上/中/下旬 have an editable day (5, 15, 25) at both levels of a plan.
            if (parsed == null || (parsed.Tentative && !parsed.MonthPeriod && parsed.DateLabel == null) || parsed.MonthOnly || parsed.NeedsDate ||
                !Planner.TryDate(parsed.DueOn, day, out date) || date < day.Date ||
                String.IsNullOrWhiteSpace(parsed.Title) || parsed.Title == source) return false;
            // Never silently discard a time-of-day or an unrelated normalized cue.
            if (source.Contains("明早") || source.Contains("明晚") || source.Contains("今晚") ||
                (normalized != null && parsed.Title.Contains(normalized))) return false;
            title = parsed.Title.Trim();
            due = date;
            dateLabel = parsed.DateLabel;
            return true;
        }
    }
}
