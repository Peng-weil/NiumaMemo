using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LightNote
{
    internal static partial class LocalTaskParser
    {
        // Match whole date expressions first. An invalid date must not fall back
        // to a shorter, valid-looking month/day inside the same expression.
        const string Scope = @"(?:(?<year>[0-9]{4})年|(?<scope>今年|明年|去年))?";
        const string Period = @"(?<period>上旬|中旬|下旬|底|末)";
        const string ChineseNumber = @"[一二三四五六七八九十]{1,3}";
        const string DayOfMonth = @"(?<date>[0-9]{1,2}|" + ChineseNumber + @")[日号]";
        static readonly Regex WorkEvent = Pattern(
            @"(?:开题|答辩|评审|验收|立项|结题|结项|上线|发布会|年会|中期检查|开学|放假|考试)(?:(?:之|以)?前(?![往进后台瞻沿期任景端置])|当天)");
        // A numbered project milestone is distinct from its optional calendar date.
        // Do not identify a bare number or a product code as a milestone.
        const string MilestoneNumber = @"(?:[a-z]?[0-9]{1,5}(?:[.-][0-9]{1,3})?|[一二三四五六七八九十百]{1,5})(?![a-z0-9一二三四五六七八九十百])";
        static readonly Regex Numbered = Pattern(@"(?:(?:里程碑|节点|(?<![a-z])milestone)\s*[-#]?\s*" + MilestoneNumber +
            @"|第\s*" + MilestoneNumber + @"\s*个?\s*里程碑)");
        internal static string NumberedLabel(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 3000) return null;
            Match m = Numbered.Match(text);
            return m.Success && !m.NextMatch().Success ? m.Value : null;
        }

        internal static string WorkLabel(string text)
        {
            if (String.IsNullOrEmpty(text) || text.Length > 3000) return null;
            string numbered = NumberedLabel(text);
            if (numbered != null) return numbered;
            var events = WorkEvent.Matches(text).Cast<Match>().Take(2).ToList();
            return events.Count == 1 ? events[0].Value : null;
        }
        static readonly Regex Dates = Pattern(
            @"(?<offset>今天|今日|今晚|明天|明日|明早|明晚|大后天|后天)" +
            @"|(?:(?<week>下下|下|本|这|上)个?)?(?:周|星期|礼拜)(?<weekday>[一二三四五六日天])" +
            @"|(?<![0-9一二三四五六七八九十上])(?<relativeMonth>下个月|下月|本月|这个月|这月)\s*(?:" + DayOfMonth + "|" + Period + ")" +
            @"|(?<![0-9一二三四五六七八九十上个])(?<relativeMonth>月)(?<period>[底末])" +
            @"|(?<![0-9])(?:(?<next>(?<![上下每])下一?个\s*)|" + Scope + @")(?<holiday>" + HolidayCalendar.Pattern + @")" +
                @"(?:\s*(?:(?<before>(?:之|以)?前(?![往进后台瞻沿期任景端置]))|当天))?" +
            @"|(?<![0-9])" + Scope + @"(?<yearEnd>年[底末])" +
            @"|(?:(?<year>[0-9]{4})|(?<annual>今|明|去))年(?<yearEnd>[底末])" +
            @"|(?<eve>(?:农历)?年(?:之|以)?前(?![往进后台瞻沿期任景端置]))" +
            @"|(?<![0-9一二三四五六七八九十])" + Scope + @"(?<month>[0-9]{1,2}|" + ChineseNumber + @")\s*月(?:份(?=[上中下]旬))?\s*" +
                @"(?:" + DayOfMonth + @"|(?<date>[0-9]{1,2})(?![0-9])|" + Period + @")" +
            @"|(?<![0-9一二三四五六七八九十])" + Scope + @"(?<month>[0-9]{1,2}|" + ChineseNumber + @")\s*月(?<monthOnly>份?)(?![份0-9一二三四五六七八九十初底末]|[上中下]旬)" +
            @"|(?<![0-9./-])(?<numeric>(?:(?<year>[0-9]{4})(?:(?<sep>[./-])|年)|(?<scope>今年|明年|去年))?" +
                @"(?<month>[0-9]{1,2})(?(sep)\k<sep>|[./-])(?<date>[0-9]{1,2}))(?![0-9./-])(?<daySuffix>\s*[日号])?");
        static readonly Regex PreviousYears = Pattern(@"[0-9零〇一二两三四五六七八九十百千万亿几数半多近个前去今明上历往某些每周年同当] *$");
        static readonly Regex DateCue = Pattern(@"(?:截止(?:日|日期|时间)?|截至|最晚|最迟|日期|不晚于|定于|安排在|请于)(?:到|至|为)?\s*[:：]?\s*$");
        static readonly Regex Soft = Pattern(@"尽量|争取|力争|尽可能|最好|希望|预计|暂定|打算|拟于|(?<![\p{L}\p{N}])计划");
        static readonly Regex Before = Pattern(@"(?:截止(?:日期|时间|日)?|截至|最迟|最晚|不晚于|提前到|推迟到|安排在|定于|请在|请于|(?<![现存])在|(?<![基关属来])于)(?:为|到|至|在)?\s*[:：]?\s*$");
        static readonly Regex BeforeMonth = Pattern(@"^\s*(?:之前|以前|前)(?![的往进后台瞻沿期任景端置])");
        static readonly Regex After = Pattern(@"^\s*(?:(?:之前|以前|前)(?![往进后台瞻沿期任景端置]))?\s*(?:截止|到期)?\s*");
        const string Number = @"(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?|[零〇一二两三四五六七八九十百千万亿]{1,12}";
        const string Comparison = @"(?:不低于|不少于|不超过|不高于|至少|至多|达到|超过|大于等于|小于等于|大于|小于|高于|低于|约|>=|<=|[≥≤><=])";
        const string Units = @"(?:百分点|百分比|[%％]|(?:千|万|亿)?(?:元|字|人次|人|条|份|次)|篇|项|版|本|件|章|页|级|例|组|台|套|批|个|家|场|笔|张|门|学分|课时|小时|分钟|分|公里|公斤|千克|毫升|毫克|kg|km|mg|ml)";
        static readonly Regex NonDate = Pattern(@"^(?:[.0-9]|" + Units + @")");
        static readonly Regex NonDatePrefix = Pattern(@"(?:版本号?|v(?:er(?:sion)?)?|IF|影响因子|比率|增长率|" + Comparison + @")\s*[:：]?\s*$");
        static readonly Regex InexactHoliday = Pattern(@"^(?:后|之后|以后|期间|假期|前后|左右)");
        static readonly Regex PastHoliday = Pattern(@"(?:上一?个|上次|前一个|前次|前年的?|去年的?|上年的?|往年的?|历年的?)\s*$");
        static readonly Regex NotSingle = Pattern(@"(?:每(?:个|年|月|周|星期|礼拜)?|(?:[0-9零〇一二两三四五六七八九十几]年前|上个月|上月|上周|去年|前年)的?|(?:昨天|前天|昨日|去年|前年|上周)(?:和|与|及|到|至|、|,|，))\s*$");
        static readonly Regex Range = Pattern(@"^\s*(?:之后|以后|前后|(?:至|到|~|～|-|–|或|、)\s*(?:" + DayOfMonth + @"|[上中下]旬))");
        static readonly Regex Negated = Pattern(@"(?:不(?:要|得|应|能|准|许|可|宜)?|勿|禁止|别|无需|避免|严禁)(?:在|于|等到|到)?\s*$");
        static readonly Regex DateQualifier = Pattern(@"^(?:(?:(?:之|以)?前|当天)?\s*的(?!确)|[之以]?后(?![台端期续勤备方])|前后)");
        static readonly Regex Prohibition = Pattern(@"^\s*[，,：:]?\s*(?:请勿|禁止|不要|不得|不许|不能|严禁|先别|别)(?!忘)");
        static readonly Regex Metrics = Pattern(
            @"(?<![a-z])(?:中文核心期刊|中文核心|北大核心(?:期刊)?|科技核心(?:期刊)?|核心期刊|中科院[一二三四1-4]区|JCR\s*Q[1-4]|(?:CSSCI|CSCD|SSCI|SCIE?|EI)(?:[一二三四1-4]区|期刊)?)(?![a-z])" +
            @"|(?<![第a-z0-9.零〇一二两三四五六七八九十百千万亿])(?:(?:影响因子|IF|合格率|通过率|完成率|准确率|正确率|达标率|满意度)\s*(?:" + Comparison + @")?\s*" +
                @"(?:" + Number + @")(?:\s*" + Units + @")?" +
            @"|(?:" + Comparison + @"\s*)?(?:" + Number + @")(?:\s*(?:至|到|[-~～–])\s*(?:" + Number + @"))?\s*" + Units +
            @"|" + Comparison + @"\s*(?:" + Number + @"))(?:以上|以下|左右)?");

        static Regex Pattern(string expression)
        {
            return new Regex(expression, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture,
                TimeSpan.FromMilliseconds(100));
        }

        internal static bool HasTimeHint(string text)
        {
            return Dates.IsMatch(text) || Soft.IsMatch(text) || WorkEvent.IsMatch(text);
        }

        public static TaskInsight Parse(string text, DateTime day)
        { return Parse(text, day, false); }

        // A plan entry stores calendar badges separately but keeps project
        // milestones in its name. Make this choice before stripping either.
        internal static TaskInsight ParsePlan(string text, DateTime day)
        { return Parse(text, day, true); }

        static TaskInsight Parse(string text, DateTime day, bool plan)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 3000) return null;
            text = text.Trim();
            try
            {
                var dates = Dates.Matches(text).Cast<Match>().Where(m => Candidate(text, m) ||
                    (plan && m.Groups["holiday"].Success)).Take(2).ToList();
                // A rejected holiday is still evidence against interpreting the
                // other half of "中秋后或元旦前" as a single plan deadline.
                if (plan && dates.Count == 1 && dates[0].Groups["holiday"].Success &&
                    !Candidate(text, dates[0])) return null;
                string label = null, title = text;
                DateTime date = day.Date;
                bool monthBoundary = dates.Count == 1 && dates[0].Groups["monthOnly"].Success &&
                    BeforeMonth.IsMatch(text.Substring(dates[0].Index + dates[0].Length));
                bool dated = dates.Count == 1 && !Range.IsMatch(text.Substring(dates[0].Index + dates[0].Length)) &&
                    Resolve(dates[0], day.Date, monthBoundary, out date, out label);
                bool monthOnly = dated && !monthBoundary && dates[0].Groups["monthOnly"].Success;
                bool period = dated && dates[0].Groups["period"].Value.EndsWith("旬");
                if (dated) title = WithoutDate(text, dates[0]);
                var tags = new System.Collections.Generic.List<MemoTag>();
                if (dated && label != null) AddTag(tags, "time", label);
                if (!plan)
                {
                    FindNodes(text, tags);
                    if (dated || dates.Count == 0) title = TaggedTitle(title, tags);
                }
                // During typing, the date often arrives before the actual task.
                // Keep that input visible and never return a blank task title.
                if (!title.Any(Char.IsLetterOrDigit)) title = text;
                var facts = Metrics.Matches(title).Cast<Match>().Select(m => m.Value).Where(text.Contains).Distinct(StringComparer.OrdinalIgnoreCase);
                string metric = String.Join(" · ", facts);
                // "答辩前" is a real milestone, but it has no universal date.
                // Leave the wording intact until a date is supplied by the user.
                string node = tags.Where(t => t.Kind == "node").Select(t => t.Text).FirstOrDefault();
                label = node ?? label;
                if (!dated && metric.Length == 0 && label == null) return null;
                return new TaskInsight {
                    Title = title, DateLabel = label, DueOn = dated ? Planner.DateKey(date) : null,
                    Tags = tags, ProjectEvent = node != null,
                    Metric = metric.Length == 0 ? null : metric,
                    MonthOnly = monthOnly,
                    MonthPeriod = period,
                    Tentative = dated && (monthOnly || period || Soft.IsMatch(text))
                };
            }
            catch (RegexMatchTimeoutException) { return null; }
        }

        // A reference to a report date or a restriction on when work may
        // start must not be converted to “finish by”. Apply this to AI too.
        static bool IsContext(string before, string tail, Match m)
        {
            if (Negated.IsMatch(before) || DateQualifier.IsMatch(tail)) return true;
            bool until = m.Groups["before"].Success || m.Groups["eve"].Success || BeforeMonth.IsMatch(tail);
            return until && Prohibition.IsMatch(BeforeMonth.Replace(tail, ""));
        }

        internal static bool ContextOnly(string text, string evidence)
        {
            foreach (Match m in Dates.Matches(text))
            {
                if (evidence != null && !evidence.Contains(m.Value) && !m.Value.Contains(evidence)) continue;
                if (IsContext(text.Substring(0, m.Index).TrimEnd(), text.Substring(m.Index + m.Length).TrimStart(), m))
                    return true;
            }
            return false;
        }

        static bool Candidate(string text, Match m)
        {
            string before = text.Substring(0, m.Index).TrimEnd();
            string tail = text.Substring(m.Index + m.Length).TrimStart();
            if (NotSingle.IsMatch(before) || IsContext(before, tail, m)) return false;
            if (m.Groups["monthOnly"].Success)
            {
                // 月份 can describe a report or a historical period. Only promote it
                // when it is a scheduling phrase, a standalone date or a parenthesis.
                if (Regex.IsMatch(tail, @"^(?:的|度|报|份|[0-9一二三四五六七八九十]|起|以来|之后|以后|前后|期间|至|到[0-9一二三四五六七八九十]|[~～–-])")) return false;
                if (Regex.IsMatch(before, @"(?:至|到|或|和|、|~|～|–|-)\s*$") && Regex.IsMatch(before, @"月|[0-9一二三四五六七八九十]")) return false;
                if (Regex.IsMatch(tail, @"^(?:之|以)?前") && !BeforeMonth.IsMatch(tail)) return false;
                bool cue = Before.IsMatch(before) || Soft.IsMatch(before) || Regex.IsMatch(tail, @"^(?:(?:之|以)?前|截止|到期|完成|提交|安排|启动|交付|开会|验收|发布|上线|整理|开展|开始|复核|更新|处理|准备|确认|撰写|发出|召开|开工|结束)");
                bool boundary = before.Length == 0 || "﹙（(【[，,。；;：:".Contains(before.Last());
                if (!cue && !(boundary && (tail.Length == 0 || "）)】]，,。；;：:".Contains(tail[0])))) return false;
            }
            if (m.Value == "后天" && m.Index + m.Length < text.Length && "性数".Contains(text[m.Index + m.Length])) return false;
            if (m.Groups["eve"].Success && PreviousYears.IsMatch(before)) return false;
            if (m.Groups["holiday"].Success && (PastHoliday.IsMatch(before) ||
                InexactHoliday.IsMatch(text.Substring(m.Index + m.Length).TrimStart()))) return false;
            if (m.Groups["date"].Success && Char.IsDigit(m.Value.Last()) && NonDate.IsMatch(text.Substring(m.Index + m.Length).TrimStart())) return false;
            if (!m.Groups["numeric"].Success) return true;
            if (NonDatePrefix.IsMatch(before) || (tail.StartsWith("前") && !BeforeMonth.IsMatch(tail))) return false;
            // A bare decimal or a numeric interval is not a month and day.
            return m.Groups["year"].Success || m.Groups["scope"].Success || m.Groups["daySuffix"].Success ||
                DateCue.IsMatch(before) || BeforeMonth.IsMatch(tail) || tail.StartsWith("截止") || tail.StartsWith("到期");
        }

        static bool Resolve(Match m, DateTime day, bool monthBoundary, out DateTime date, out string label)
        {
            date = day;
            label = null;
            try
            {
                if (m.Groups["offset"].Success)
                {
                    date = day.AddDays(m.Value == "大后天" ? 3 : m.Value == "后天" ? 2 : m.Value.StartsWith("明") ? 1 : 0);
                    return true;
                }
                if (m.Groups["weekday"].Success)
                {
                    string week = m.Groups["week"].Value;
                    if (week == "上") return false;
                    int target = "一二三四五六日".IndexOf(m.Groups["weekday"].Value.Replace("天", "日"), StringComparison.Ordinal);
                    int distance = target - ((int)day.DayOfWeek + 6) % 7;
                    if (week == "下") distance += 7;
                    else if (week == "下下") distance += 14;
                    else if (week == "" && distance < 0) distance += 7;
                    date = day.AddDays(distance);
                    return true;
                }
                string period = m.Groups["period"].Value;
                if (m.Groups["relativeMonth"].Success)
                {
                    DateTime month = m.Value.StartsWith("下") ? day.AddMonths(1) : day;
                    date = period == "" ? new DateTime(month.Year, month.Month, ParseNumber(m.Groups["date"].Value))
                        : PeriodDate(month.Year, month.Month, period);
                    return true;
                }
                string scope = m.Groups["scope"].Value + m.Groups["annual"].Value;
                if (scope.StartsWith("去")) return false;
                bool annual = !m.Groups["year"].Success && scope == "";
                int year = m.Groups["year"].Success ? Int32.Parse(m.Groups["year"].Value, CultureInfo.InvariantCulture)
                    : day.Year + (scope.StartsWith("明") ? 1 : 0);
                if (m.Groups["eve"].Success || m.Groups["holiday"].Success)
                {
                    string holiday = m.Groups["holiday"].Value;
                    bool before = m.Groups["eve"].Success || m.Groups["before"].Success;
                    return HolidayCalendar.TryResolve(holiday == "" ? "春节" : holiday, year, annual, before,
                        m.Groups["next"].Success, day, out date, out label);
                }
                if (m.Groups["yearEnd"].Success)
                {
                    date = new DateTime(year, 12, 31);
                    label = m.Value.EndsWith("末") ? "年末" : "年底";
                    return true;
                }
                int monthNumber = ParseNumber(m.Groups["month"].Value);
                if (m.Groups["monthOnly"].Success)
                {
                    // Resolve the year of the boundary before stepping back a day.
                    if (monthBoundary)
                    {
                        if (annual && monthNumber <= day.Month) year++;
                        date = new DateTime(year, monthNumber, 1).AddDays(-1);
                        return true;
                    }
                    if (annual && monthNumber < day.Month) year++;
                    date = PeriodDate(year, monthNumber, "末");
                    return true;
                }
                int number = period == "" ? ParseNumber(m.Groups["date"].Value) : PeriodDate(year, monthNumber, period).Day;
                if (annual && period == "")
                {
                    // A leap-year anchor lets Feb 29 roll to the next valid year.
                    var next = TaskRecognition.NextOccurrence(new DateTime(2000, monthNumber, number), day, false);
                    if (!next.HasValue) return false;
                    date = next.Value;
                    return true;
                }
                if (annual && (monthNumber < day.Month || (monthNumber == day.Month && number < day.Day))) year++;
                date = period == "" ? new DateTime(year, monthNumber, number) : PeriodDate(year, monthNumber, period);
                return true;
            }
            catch (ArgumentOutOfRangeException) { return false; }
        }

        static DateTime PeriodDate(int year, int month, string period)
        {
            int day = period == "上旬" ? 5 : period == "中旬" ? 15 : period == "下旬" ? 25 : DateTime.DaysInMonth(year, month);
            return new DateTime(year, month, day);
        }

        static int ParseNumber(string value)
        {
            int n;
            if (Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n;
            const string digits = "零一二三四五六七八九";
            int ten = value.IndexOf('十');
            if (ten < 0) return value.Length == 1 ? digits.IndexOf(value[0]) : -1;
            if (ten > 1 || value.Length - ten > 2 || value.LastIndexOf('十') != ten) return -1;
            return (ten == 0 ? 10 : 10 * digits.IndexOf(value[0])) + (ten + 1 == value.Length ? 0 : digits.IndexOf(value[ten + 1]));
        }

        static string WithoutMilestone(string title, string label)
        {
            int pos = title.IndexOf(label, StringComparison.Ordinal);
            if (pos < 0) return title;
            string left = title.Substring(0, pos).TrimEnd();
            string right = title.Substring(pos + label.Length).TrimStart();
            // Strip an adjunct, never the object of an instruction such as “审核里程碑3”.
            if (!Regex.IsMatch(right, @"^(?:(?:之前|以前|前)(?![往进后台瞻沿期任景端置])|当天|[，,。；;：:])") &&
                !(right.Length == 0 && left.Length > 0 && "，,。；;：:".Contains(left.Last()))) return title;
            if (left.Length > 0 && !"，,。；;：:".Contains(left.Last()) && !Before.IsMatch(left)) return title;
            left = Before.Replace(left, "").TrimEnd(' ', '，', ',', '；', ';', '：', ':');
            right = After.Replace(right, "").TrimStart(' ', '，', ',', '；', ';', '：', ':', '。');
            string result = left.Length == 0 ? right : right.Length == 0 ? left : left + "，" + right;
            return result.Any(Char.IsLetterOrDigit) ? result : title;
        }

        static string WithoutDate(string text, Match m)
        {
            // The deadline stores a day, so keep the part of the day visible.
            if (m.Value == "明早" || m.Value == "明晚" || m.Value == "今晚") return text;
            string left = Before.Replace(text.Substring(0, m.Index).TrimEnd(), "").TrimEnd();
            Match soft = Soft.Matches(left).Cast<Match>().LastOrDefault();
            if (soft != null && soft.Index + soft.Length == left.Length) left = left.Substring(0, soft.Index).TrimEnd();
            string right = After.Replace(text.Substring(m.Index + m.Length), "");
            if (left.Length > 0 && right.Length > 0)
            {
                int pair = "（(【[".IndexOf(left.Last());
                if (pair >= 0 && right.First() == "）)】]"[pair])
                {
                    left = left.Substring(0, left.Length - 1).TrimEnd();
                    right = right.Substring(1).TrimStart();
                    if (NumberedLabel(left) == null) right = After.Replace(right, "");
                }
            }
            const string separators = " \t\r\n，,。；;、：:";
            if (left.Trim(separators.ToCharArray()).Length == 0)
            {
                right = right.TrimStart(separators.ToCharArray());
                // The soft deadline already carries this qualifier. Keep modifiers of
                // the work itself (e.g. “尽量减少误差”) and the full original sentence.
                return Regex.Replace(right, @"^(?:尽量|争取|力争|尽可能|最好)\s*(?=完成|提交|交付|写完|做完)", "");
            }
            if (right.Trim(separators.ToCharArray()).Length == 0) return left.TrimEnd(separators.ToCharArray());
            if (separators.Contains(left.Last())) right = right.TrimStart(separators.ToCharArray());
            return left + (left.Last() < 128 && right.First() < 128 ? " " : "") + right;
        }
    }
}
