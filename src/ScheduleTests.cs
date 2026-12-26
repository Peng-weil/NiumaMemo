using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
namespace LightNote
{
    internal static class ScheduleTests
    {
        internal static void Run(string root, Action<bool,string> check)
        {
            var day = new DateTime(2026,12,25);
            const string sample = "里程碑7（六月份）前，更新展区布置示意图";
            var broken = new TaskInsight { Title = "展区布置", DateLabel = "里程碑4", DueOn = "2026-06-03" };
            Func<string,TaskDraft> prepare = text => TaskRecognition.Prepare(new TaskDraft { Text = text }, day, broken);
            var draft = prepare(sample);
            check(draft.Text == "更新展区布置示意图" && draft.Insight.DateLabel == "里程碑7" &&
                draft.OriginalText == sample && draft.Insight.MonthOnly && draft.DueOn == "2027-06-30", "模型返回错误年份、编号和缩略标题时，原句中的日期、节点和完整任务优先");
            var alternate = prepare("里程碑12 (6月) 之前，提交两份方案并附原图");
            check(alternate.Insight.DateLabel == "里程碑12" && alternate.Text == "提交两份方案并附原图" &&
                alternate.DueOn == "2027-06-30", "半角括号、空格、编号、数量与并列交付物完整保留");
            check(prepare("六月中旬完成设计").DueOn == "2027-06-15" &&
                prepare("6月15号前完成设计").DueOn == "2027-06-15" && prepare("2月29日完成设计").DueOn == "2028-02-29" &&
                prepare("十二月份完成设计").DueOn == "2026-12-31", "自动日期取最近一次，不跳过尚未结束的本月，闰日跳到有效年份");
            var review = prepare("2025年6月1日核对数据");
            var uncertain = prepare("归档两份文件");
            check(review.DueOn == null && review.Text == review.OriginalText && review.Insight.NeedsDate &&
                uncertain.DueOn == null && uncertain.Insight.NeedsDate &&
                TaskRecognition.Prepare(new TaskDraft {Text = sample, DueOn = "2026-12-20"}, day, broken).DueOn == "2026-12-20",
                "明确旧年份或模型无依据的过去时间只提示确认，手工在日历指定的日期仍优先");
            check(LocalTaskParser.Parse("整理六月份的报销单",day) == null &&
                LocalTaskParser.Parse("核实六月月报",day) == null && LocalTaskParser.Parse("核对3月20篇文章",day).DueOn == null,
                "报告所属月份和数量不自动变成截止日");
            var data = new NoteStore();
            var service = new TaskService(data);
            var task = service.Add(new[] { draft }, day, "id").Single();
            service.Rename(task,"完成展区布置并归档");
            var file = new Persistence(Path.Combine(root,"month-check"));
            file.Save(data);
            var reloaded = file.Load().PlannerTasks.Single();
            check(reloaded.MonthOnly && reloaded.Tentative && reloaded.DateLabel == "里程碑7" && reloaded.OriginalText == sample &&
                reloaded.Text == "完成展区布置并归档" && WorkDates.Group(reloaded,day) == WorkGroup.Later &&
                WorkDates.Group(reloaded,new DateTime(2027,6,1)) == WorkGroup.Soon &&
                Planner.DueLabel(reloaded,day).Contains("2027年6月"),"改正文、存盘重开后月份、节点和原文保留，进入计划月后列为近期");
            service.SetDeadline(task,new DateTime(2027,6,30));
            check(!task.MonthOnly && !task.Tentative && task.DateLabel == "里程碑7", "手选月底切换到精确日期，保留里程碑");
            service.SetDeadline(task,null); file.Save(data);
            reloaded = file.Load().PlannerTasks.Single();
            check(reloaded.DueOn == null && reloaded.DateLabel == "里程碑7" && reloaded.OriginalText == sample, "清除日期仍可保留工作节点和原文");
            var approximate = service.Add(new[] { TaskRecognition.Prepare(
                new TaskDraft { Text = "六月中旬核对清单" }, day, null) }, day, "id").Single();
            bool estimated = approximate.Tentative && !approximate.MonthOnly && approximate.DueOn == "2027-06-15";
            service.SetDeadline(approximate, new DateTime(2027, 6, 12));
            file.Save(data);
            reloaded = file.Load().PlannerTasks.Single(t => t.Id == approximate.Id);
            check(estimated && !reloaded.Tentative && reloaded.DueOn == "2027-06-12" &&
                Planner.DueLabel(reloaded, new DateTime(2027, 6, 13)).Contains("逾期 1 天"),
                "手动改期使估算日期变成确定日期，重开后按新日期提示逾期");
            var holiday = service.Add(new[] { TaskRecognition.Prepare(
                new TaskDraft { Text = "春节前尽量整理清单" }, day, null) }, day, "id").Single();
            bool softHoliday = holiday.Tentative && holiday.DateLabel == "春节前";
            service.SetDeadline(holiday, holiday.DueDate);
            check(softHoliday && !holiday.Tentative && holiday.DateLabel == "春节前" &&
                Planner.DueLabel(holiday, new DateTime(2027, 2, 6)).Contains("逾期 1 天"),
                "手动确认同一建议日期启用逾期提醒，保留匹配的节日标签");
            var fake = new ModelClientTests.Offline();
            using (var http = new HttpClient(fake))
            {
                var client = new ModelClient(Path.Combine(root, "schedule-client"), http);
                client.Save(0, ModelClient.DefaultModels[0], ModelClientTests.DraftKey);
                Func<string,TaskDraft> analyze = text => TaskRecognition.Prepare(new TaskDraft{Text=text}, day,
                    client.AnalyzeAsync(text,day,CancellationToken.None).GetAwaiter().GetResult());
                fake.Reply = "{\"title\":\"整理两份演示文档\",\"dateLabel\":\"青鸟封板\",\"metric\":\"两份\",\"dueOn\":\"2027-06\",\"tentative\":true,\"timeText\":\"明年第二季度最后一个月\",\"timeKind\":\"month\"}";
                var custom = analyze("青鸟封板（明年第二季度最后一个月）前，整理两份演示文档");
                check(custom.Text == "整理两份演示文档" && custom.Insight.DateLabel == "青鸟封板" &&
                    custom.Insight.MonthOnly && custom.DueOn == "2027-06-30", "模型可补充未预设的节点和时间说法，月份不伪装成精确日期");
                fake.Reply = "{\"title\":\"更新数据\",\"dateLabel\":null,\"metric\":null,\"dueOn\":\"2025-06-15\",\"tentative\":true,\"timeText\":\"第二季度最后一个月的十五号\",\"timeKind\":\"annual\"}";
                var novel = analyze("第二季度最后一个月的十五号，更新数据");
                check(novel.DueOn == "2027-06-15" && novel.Text == "更新数据", "库外的年度时间表述也由程序复核年份，不直接照搬模型的旧年");
                fake.Reply = fake.Reply.Replace("annual","relative");
                var conflict = analyze("第二季度最后一个月的十五号，不得更新数据");
                check(conflict.DueOn == null && conflict.Insight.NeedsDate && conflict.Text == conflict.OriginalText &&
                    conflict.Text.Contains("不得"), "无法安全顺延的相对时间提示复核，模型删掉的否定词仍保留");
                client.Clear();
            }
        }
    }
}
