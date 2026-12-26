using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LightNote
{
    internal static partial class LocalTaskParser
    {
        static readonly char[] RepeatSeparators = " \t，,；;：:。！!".ToCharArray();
        const string WeekName = @"(?:周|星期|礼拜)";
        // Capture each selected weekday separately. A count in "每周一次" or
        // "每周三次" is not a weekday, and counts in the action stay untouched.
        const string WeekdayToken = @"(?:" + WeekName + @"\s*)?(?![0-9]+\s*[次遍回趟]|(?:[0-9]+|[一二三四五六七八九十]+)\s*[号月点时分秒])" +
            @"(?<dow>[一二三四五六七日天1-7])(?!\s*[次遍回趟])";
        const string IntervalNumber = @"[0-9零〇一二两三四五六七八九十百千万半几]+";
        const string CalendarNumber = @"(?:[0-9]{1,2}|" + ChineseNumber + @")";
        static readonly Regex Frequency = Pattern(
            @"(?:(?<weekdays>(?:每(?:一个|个|周|逢)?)?工作日(?![志报程历])|(?:每个?)?" + WeekName + @"一\s*(?:至|到|[-~～])\s*" + WeekName + @"?五)" +
            @"|(?:每(?:隔?\s*(?<interval>" + IntervalNumber + @")\s*个?|隔个|个)?|按)\s*(?:" +
            @"(?<daily>天|日)|(?<weekdays>工作日(?![志报程历]))" +
            @"|(?<weekly>" + WeekName + @")(?:的?\s*(?:(?<weekend>周?末)|" + WeekdayToken +
                @"(?:\s*(?:[、，,和与及]\s*(?:每(?=" + WeekName + @"))?)?" + WeekdayToken + @"){0,6}))?" +
            @"|(?<monthly>月)(?:的?\s*(?:第?(?<dom>" + CalendarNumber + @")\s*[号日]|(?<first>月?初|第一天)))?" +
            @"|(?<yearly>年)(?:的?\s*(?<annualMonth>" + CalendarNumber + @")\s*月\s*" +
                @"(?:(?<dom>" + CalendarNumber + @")\s*[号日]|(?<dom>[0-9]{1,2})(?![0-9次遍回])))?" +
            @"))(?:重复|循环)?(?:\s*[一1]\s*次(?!性))?");
        static readonly Regex UnsupportedRule = Pattern(
            @"^(?:的?月?(?:底|末|中旬|上旬|下旬|最后一)|第[一二三四五六七0-9]个|" + IntervalNumber + @"\s*(?:[号日月遍回趟]|次(?!性)|[、和与])|多次|" +
            @"(?:[和及与或、至到~～-]\s*" + WeekName + @"?|[，,]\s*" + WeekName + @")[一二三四五六七八九十日天0-9])");
        static readonly Regex AnnualEvent = Pattern(@"^(?:农历|阴历|" + HolidayCalendar.Pattern + @")");
        static readonly Regex StartMarker = Pattern(@"^(?:开始|起)(?![床身草飞步动])");
        // Match a separate scheduling clause only. "按完成日算工资" and
        // "换完后清洗猫砂盆" describe the task itself.
        const string CompletionBasis = @"(?:下次)?(?:按|从)我?(?:实际)?完成的?(?:日期?|当天|那天)(?:开始算|起算|算起|计算|算)?";
        static readonly Regex CompletionSuffix = Pattern(
            @"(?:[，,；;\s]" + CompletionBasis + @"|（" + CompletionBasis + @"）|\(" + CompletionBasis + @"\))$");
        static readonly Regex CompletionPrefix = Pattern(
            @"^(?:" + CompletionBasis + @"|(?:每次)?(?:完成|换完)后)[，,；;\s]*(?=每)");

        // Start dates can be outside the frequency ("明天开始，每月…") or
        // inside it ("每月，从明天起…"). Only consume a complete date at an
        // edge. A date in the middle may be part of the task's subject.
        static bool TakeStart(ref string text, DateTime day, ref DateTime? start)
        {
            foreach (Match date in Dates.Matches(text))
            {
                string left = text.Substring(0, date.Index).TrimEnd();
                bool from = left.EndsWith("从") || left.EndsWith("自");
                if (from) left = left.Substring(0, left.Length - 1);
                string right = text.Substring(date.Index + date.Length).TrimStart();
                var marker = StartMarker.Match(right);
                right = right.Substring(marker.Length).TrimStart(RepeatSeparators);
                if (left.Length > 0 && (right.Length > 0 || !RepeatSeparators.Contains(left.Last()))) continue;
                if (!marker.Success)
                {
                    var following = Frequency.Match(right);
                    if (left.Length != 0 || !following.Success || following.Index != 0) continue;
                }
                DateTime resolved;
                string ignored;
                if (date.Groups["monthOnly"].Success || date.Groups["before"].Success ||
                    !Resolve(date, day, false, out resolved, out ignored) || resolved < day) return false;
                start = resolved;
                text = left.Length == 0 ? right : left.TrimEnd(RepeatSeparators);
                break;
            }
            return true;
        }

        static int RepeatInterval(string text)
        {
            if (text.Length == 0) return 1;
            int numeric;
            if (Int32.TryParse(text, out numeric)) return numeric;
            text = text.Replace('两', '二').Replace('〇', '零');
            if (text.Any(c => !"零一二三四五六七八九十百".Contains(c))) return 0;
            var parts = text.Split('百');
            if (parts.Length == 1) return ParseNumber(text);
            if (parts.Length != 2 || parts[0].Length != 1) return 0;
            int rest = parts[1] == "" ? 0 : ParseNumber(parts[1].TrimStart('零'));
            return rest < 0 ? 0 : ParseNumber(parts[0]) * 100 + rest;
        }

        static string WeekSelection(Match match)
        {
            if (match.Groups["weekend"].Success) return "67";
            string days = "";
            foreach (Capture capture in match.Groups["dow"].Captures)
            {
                char day = capture.Value[0];
                days += Char.IsDigit(day) ? day : (char)('1' + "一二三四五六七".IndexOf(day == '天' || day == '日' ? '七' : day));
            }
            return days;
        }

        static DateTime Anchor(Match match, DateTime from, string days)
        {
            if (days.Length == 1) return from.AddDays((days[0] - '0' - (int)from.DayOfWeek + 7) % 7);
            int number = match.Groups["first"].Success ? 1 : ParseNumber(match.Groups["dom"].Value);
            if (number < 1 || number > 31) throw new ArgumentOutOfRangeException("number");
            if (match.Groups["annualMonth"].Success)
            {
                var date = new DateTime(2000, ParseNumber(match.Groups["annualMonth"].Value), number);
                var next = TaskRecognition.NextOccurrence(date, from, false);
                if (!next.HasValue) throw new ArgumentOutOfRangeException("date");
                return next.Value;
            }
            var month = new DateTime(from.Year, from.Month, 1);
            if (from.Day > number) month = month.AddMonths(1);
            // Keep day 29/30/31 as the original monthly anchor. A short month
            // must not permanently change all later dates to its last day.
            while (DateTime.DaysInMonth(month.Year, month.Month) < number) month = month.AddMonths(1);
            return month.AddDays(number - 1);
        }

        internal static bool TryRepeat(string text, DateTime day, string manual,
            out string title, out string rule, out string begins, out bool unsupported)
        {
            title = rule = begins = null;
            unsupported = false;
            if (String.IsNullOrWhiteSpace(text)) return false;
            bool hasFrequency = Frequency.IsMatch(text);
            if (manual == null && !hasFrequency) return false;
            string rest = text.Trim(RepeatSeparators);
            var suffix = hasFrequency ? CompletionSuffix.Match(rest) : Match.Empty;
            if (suffix.Success) rest = rest.Substring(0, suffix.Index).TrimEnd(RepeatSeparators);
            DateTime? start = null;
            if (!TakeStart(ref rest, day, ref start)) { unsupported = true; return false; }
            var prefix = hasFrequency ? CompletionPrefix.Match(rest) : Match.Empty;
            if (prefix.Success) rest = rest.Substring(prefix.Length);
            bool afterCompletion = prefix.Success || suffix.Success;
            var match = Frequency.Match(rest);
            string detected = null;
            if (match.Success)
            {
                string left = rest.Substring(0, match.Index);
                string right = rest.Substring(match.Index + match.Length);
                bool parenthesized = (left.EndsWith("（") && right == "）") || (left.EndsWith("(") && right == ")");
                if (parenthesized)
                { left = left.Substring(0, left.Length - 1); right = ""; }
                // If we cannot express the whole pattern, keep the text and
                // prevent a partial match from turning into a one-off deadline.
                if ((left.Length == 0 || RepeatSeparators.Contains(left.Last())) &&
                    (match.NextMatch().Success || UnsupportedRule.IsMatch(right.TrimStart()) ||
                    (match.Groups["yearly"].Success && !match.Groups["annualMonth"].Success && AnnualEvent.IsMatch(right.TrimStart()))))
                { unsupported = true; return false; }
                if ((left.Length > 0 && right.Length > 0) || right.StartsWith("的")) return false;
                if (!parenthesized && left.Length > 0 && !RepeatSeparators.Contains(left.Last()) && !match.Value.Contains("一次") &&
                    !match.Value.EndsWith("重复") && !match.Value.EndsWith("循环")) return false;
                string days = WeekSelection(match);
                int interval = RepeatInterval(match.Groups["interval"].Value);
                string unit = match.Groups["daily"].Success ? "daily" : match.Groups["weekly"].Success ? "weekly" :
                    match.Groups["monthly"].Success ? "monthly" : "yearly";
                if (afterCompletion && (days.Length != 0 || match.Groups["weekdays"].Success ||
                    match.Groups["dom"].Success || match.Groups["first"].Success))
                { unsupported = true; return false; }
                // Keep the old single-weekday representation: the start date
                // identifies that weekday. A set of weekdays uses a start bound.
                bool single = days.Length == 1 && interval == 1;
                detected = match.Groups["weekdays"].Success ? (interval == 1 ? "weekdays" : null) :
                    RepeatRule.Make(unit, interval, single ? "" : days, afterCompletion);
                if (detected == null) { unsupported = true; return false; }
                rest = (left.Length == 0 ? right : left).Trim(RepeatSeparators);
                if (left.Length == 0 && match.Groups["dom"].Success)
                    rest = BeforeMonth.Replace(rest, "").TrimStart(RepeatSeparators);
                if (match.Groups["dow"].Success || match.Groups["dom"].Success)
                    rest = StartMarker.Replace(rest, "").TrimStart(RepeatSeparators);
                if (!start.HasValue && !TakeStart(ref rest, day, ref start)) { unsupported = true; return false; }
                if ((manual == null || manual == detected) &&
                    (single || match.Groups["dom"].Success || match.Groups["first"].Success))
                {
                    try { start = Anchor(match, start ?? day, days); }
                    catch (ArgumentOutOfRangeException) { unsupported = true; return false; }
                }
            }
            else if (manual == null || !start.HasValue) return false;
            if (!rest.Any(Char.IsLetterOrDigit)) return false;
            title = rest;
            rule = detected ?? manual;
            begins = start.HasValue ? Planner.DateKey(start.Value) : null;
            return true;
        }

        // Routine text bypasses single-deadline recognition. Keep the same
        // explicit node tags as ordinary entries, without inventing a due date.
        internal static void RepeatTags(TaskDraft draft, string original)
        {
            if (String.IsNullOrWhiteSpace(draft.Text) || draft.Text.Length > 3000) return;
            var tags = new List<MemoTag>();
            FindNodes(draft.Text, tags);
            if (tags.Count == 0) return;
            draft.Text = TaggedTitle(draft.Text, tags);
            draft.OriginalText = original;
            draft.Insight = new TaskInsight { Tags = tags, Title = draft.Text };
        }
    }
}
