using System;
using System.Linq;

namespace LightNote
{
    public static class LocalTaskParserTests
    {
        static bool Due(string text, DateTime day, string key, string label = null)
        {
            TaskInsight result = LocalTaskParser.Parse(text, day);
            return result != null && result.DueOn == key && result.DateLabel == label;
        }
        static bool Undated(string text, DateTime day)
        {
            TaskInsight result = LocalTaskParser.Parse(text, day);
            return result == null || (result.DueOn == null && result.DateLabel == null && result.Title == text && !result.Tentative);
        }
        public static void Run(Action<bool, string> check)
        {
            DateTime day = new DateTime(2026, 12, 25, 18, 45, 0);
            var sample = LocalTaskParser.Parse("整理中文核心期刊目录，尽量年前。", day);
            check(sample != null && sample.Title == "整理中文核心期刊目录" && sample.DueOn == "2027-02-05" &&
                  sample.DateLabel == "春节前" && sample.Metric == "中文核心期刊" && sample.Tentative,
                  "The sample preserves the academic target and identifies a tentative Spring Festival eve deadline.");

            check(Due("过年前汇报", new DateTime(2027, 2, 5), "2027-02-05", "春节前") &&
                  Due("春节前汇报", new DateTime(2027, 2, 6), "2028-01-25", "春节前") &&
                  Due("农历年前汇报", new DateTime(2025, 12, 30), "2026-02-16", "春节前") &&
                  Due("春节当天值班", day, "2027-02-06", "春节"),
                  "The next lunar New Year is calculated across changing years, including the eve itself.");

            check(Due("中秋节前提交", new DateTime(2025, 1, 1), "2025-10-05", "中秋节前") &&
                  Due("中秋前提交", new DateTime(2026, 1, 1), "2026-09-24", "中秋前") &&
                  Due("元旦前提交", day, "2026-12-31", "元旦前") && Due("明年底提交", day, "2027-12-31", "年底") &&
                  Due("五一前提交", day, "2027-04-30", "五一前") && Due("国庆节前提交", day, "2027-09-30", "国庆节前"),
                  "Explicit holidays and year-end labels use their own dates, including Mid-Autumn after a leap month.");

            check(Due("六一前发布通知", day, "2027-05-31", "儿童节前") &&
                  Due("国际儿童节开会", day, "2027-06-01", "儿童节") &&
                  Due("六月一日发通知", day, "2027-06-01") &&
                  Due("周六一早准备", day, "2026-12-26") && Undated("第六十一条反馈", day) &&
                  Undated("六一班值日表", day) && Undated("儿童节假期安排", day),
                  "普通任务区分节日、具体日期、星期、编号、班级与假期");
            const string greeting = "六一儿童节之前，准备10份手册";
            var prepared = TaskRecognition.Prepare(new TaskDraft { Text = greeting }, day,
                new TaskInsight { Title = "准备手册", DueOn = "2026-06-01", DateLabel = "六一" });
            check(prepared.Text == "准备10份手册" && prepared.OriginalText == greeting &&
                  prepared.DueOn == "2027-05-31" && prepared.Insight.DateLabel == "儿童节前" && !prepared.Insight.NeedsDate &&
                  HolidayCalendar.IsLabel(prepared.Insight.DateLabel) && !HolidayCalendar.IsLabel("里程碑7"),
                  "普通任务的节日计算优先于错误的模型返回，保留数量、角标与原文");
            check(Due("教师节前交稿", day, "2027-09-09", "教师节前") &&
                  Due("明年元宵节当天开会", day, "2027-02-20", "元宵节") &&
                  Due("端午节前提交", new DateTime(2026, 1, 1), "2026-06-18", "端午节前"),
                  "常见公历和农历节日按各自的日期计算");
            check(Due("六月中旬开会", day, "2027-06-15") && Due("6月中旬开会", new DateTime(2027, 6, 15), "2027-06-15") &&
                  Due("六月中旬开会", new DateTime(2027, 6, 16), "2028-06-15") &&
                  Due("明年二月上旬开会", day, "2027-02-05") && Due("下月下旬开会", day, "2027-01-25") &&
                  Due("本月底开会", day, "2026-12-31") && Due("二月底开会", new DateTime(2028, 1, 15), "2028-02-29"),
                  "Early, middle and late month map to days 5, 15 and 25, rolling over when necessary and never adding holiday labels.");

            check(Due("一月前交付", day, "2026-12-31") &&
                Due("三月之前完成", new DateTime(2028, 1, 26), "2028-02-29") &&
                Due("四月前提交", new DateTime(2027, 3, 31), "2027-03-31") &&
                Due("4月前提交", new DateTime(2027, 4, 1), "2028-03-31") &&
                Due("明年4月以前提交", day, "2027-03-31") &&
                Undated("四月前往会场", day) && Undated("四月前后的安排", day) &&
                Undated("回看四月前的记录", day) && Undated("三个月前交付", day),
                "按月之前取上月最后一天，跨年、闰年和当月已过时正确，历史描述不识别为日期");

            check(Due("明天开会", day, "2026-12-26") && Due("下周五开会", day, "2027-01-01") &&
                  Due("下个星期一开会", new DateTime(2026, 12, 27), "2026-12-28") &&
                  Due("五月一日开会", day, "2027-05-01") && Due("2027年2月6日开会", day, "2027-02-06") &&
                  Due("交材料，截止日期：12.10", day, "2027-12-10") && Due("2028-02-29更新材料", day, "2028-02-29"),
                  "Relative dates and explicit solar dates resolve from the chosen day, without inferred holiday labels.");

            check(new[] { "1.10号前校对", "1/10日之前校对", "2027.01.10号前校对", "2027年1.10前校对", "明年1.10前校对" }
                    .Select(s => LocalTaskParser.Parse(s, day)).All(x => x != null && x.Title == "校对" && x.DueOn == "2027-01-10") &&
                  Due("元旦节之前交报告", day, "2026-12-31", "元旦前") &&
                  LocalTaskParser.Parse("元旦节之前交报告", day).Title == "交报告" &&
                  Undated("核对 v1.10号前的变更", day) && Undated("版本号 1.10号前确认", day),
                  "数字日期可带日或号，元旦节按节前计算，保留版本号和普通小数");
            check(new[] { "汇总6月15日的会议纪要", "整理六月中旬的会议纪要", "整理下周五的会议材料",
                      "不在周五前交报告", "不要在周五提交", "周五之前不要提交", "下周五后再提交", "下周五之前的材料整理" }
                      .All(s => Undated(s, day)) &&
                  Due("不晚于周五交付", day, "2026-12-25") && Due("周五前别忘记交稿", day, "2026-12-25") &&
                  Due("明天后台上线", day, "2026-12-26") && LocalTaskParser.Parse("明晚开会", day).Title == "明晚开会" &&
                  LocalTaskParser.Parse("明天汇总6月15日的会议纪要", day).Title == "汇总6月15日的会议纪要",
                  "记录所属日期、禁令及起始条件留在原文，真正的交付日期照常生效");

            var paper = LocalTaskParser.Parse("争取在下周五前发表SCI期刊论文 2 篇，IF ≥ 3.5", day);
            var budget = LocalTaskParser.Parse("计划六月中旬申请经费不少于 2.5 万元", day);
            var percent = LocalTaskParser.Parse("验收合格率≥90%", day);
            check(paper != null && paper.Tentative && paper.Title == "发表SCI期刊论文 2 篇，IF ≥ 3.5" &&
                  paper.Metric.Contains("2 篇") && paper.Metric.Contains("IF ≥ 3.5") && paper.Metric.Contains("SCI期刊") &&
                  budget != null && budget.Title == "申请经费不少于 2.5 万元" && budget.Tentative && budget.Metric == "不少于 2.5 万元" &&
                  percent != null && percent.DueOn == null && percent.Metric == "合格率≥90%",
                  "Soft dates keep literal academic keywords, decimal thresholds, spacing, percentages and units in the task.");

            var title = LocalTaskParser.Parse("周五前往会场提交工作计划", day);
            check(title != null && !title.Tentative && title.Title == "前往会场提交工作计划" &&
                  LocalTaskParser.Parse("明天", day).Title == "明天" && LocalTaskParser.Parse("整理待讨论事项", day) == null,
                  "Date cleanup preserves meaningful words, ignores a plan used as a noun and never creates an empty task.");

            var month = LocalTaskParser.Parse("六月中旬", day);
            var brackets = LocalTaskParser.Parse("交材料（六月份中旬）", day);
            check(month != null && month.Title == "六月中旬" && month.DueOn == "2027-06-15" &&
                  month.Tentative && month.DateLabel == null && month.Metric == null &&
                  brackets != null && brackets.Title == "交材料" && brackets.Tentative &&
                  new[] { "下月上旬讨论", "下月中旬合稿", "六月下旬审阅" }.All(t => LocalTaskParser.Parse(t, day).Tentative),
                  "A standalone month period retains its original title and approximate dates are always soft, without milestone badges.");
            var morning = LocalTaskParser.Parse("周五一早发第一版", new DateTime(2026, 12, 21));
            check(morning != null && morning.Title == "一早发第一版" && morning.DueOn == "2026-12-25" &&
                  morning.DateLabel == null && morning.Metric == null &&
                  new[] { "上午", "上午第一项工作", "第一季度", "第一篇论文的版面", "初五一早", "每周五一起开会",
                      "每月月底汇总", "五一节后讨论", "一年前的周五", "昨天和今天的日报", "术后天数统计" }
                      .All(t => LocalTaskParser.Parse(t, day) == null),
                  "Friday mornings, ordinals, historical descriptions and repeated schedules do not generate spurious holiday dates or metrics.");

            check(new[] { "三年前的记录", "回顾去年数据", "调查3年前的数据", "去年年底的报告", "上个星期五的纪要",
                "修复v1.2.3问题", "版本号 2027.1.2 更新", "目标 3.5%", "统计3月20篇文章", "增长不低于 12.10",
                "今天起草，明天提交", "六月中旬或下旬核验", "6月11号至15号验收", "国庆后开会", "2027年2月29日提交",
                "2027-13-05 交付", "2月30日交付", "收集3篇论文，明天或后天交" }.All(t => Undated(t, day)) &&
                Undated("春节前提交", new DateTime(2199, 1, 1)) && Undated("明天交", DateTime.MaxValue),
                "Past references, version numbers, quantities, conflicting dates, invalid dates and calendar limits never produce a guessed deadline.");
        }
    }
}
