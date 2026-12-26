using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;

namespace LightNote
{
    internal static class SemanticTagTests
    {
        internal static void Run(string root, Action<bool, string> check)
        {
            var day = new DateTime(2026, 12, 25);
            Func<string, TaskDraft> parse = text => TaskRecognition.Prepare(new TaskDraft { Text = text }, day, null);
            const string both = "年前，核对清单（里程碑27）";
            var draft = parse(both);
            check(draft.Text == "核对清单" && draft.OriginalText == both && draft.DueOn == "2027-02-05" &&
                draft.Insight.DateLabel == "里程碑27" && draft.Insight.ProjectEvent &&
                draft.Insight.Tags.Select(t => t.Kind + t.Text).SequenceEqual(new[] { "time春节前", "node里程碑27" }),
                "节日和括号里的项目节点都可保留，正文不重复标签，原文和日期可回查");
            var manual = TaskRecognition.Prepare(new TaskDraft { Text = both, DueOn = "2027-01-30" }, day, null);
            var skip = TaskRecognition.Prepare(new TaskDraft { Text = both, NoAutoDate = true }, day, null);
            check(manual.DueOn == "2027-01-30" && skip.DueOn == null &&
                new[] { manual, skip }.All(t => t.Insight.Tags.Single().Text == "里程碑27"),
                "手选新日期和关闭自动日期只移除不适用的时间标签");
            var marked = parse("六月中旬，校对稿件（X-27、B6）【青鸟封板】");
            check(marked.DueOn == "2027-06-15" && marked.Text == "校对稿件" &&
                marked.Insight.Tags.Select(t => t.Text).SequenceEqual(new[] { "X-27", "B6", "青鸟封板" }) &&
                marked.Insight.Tags.All(t => t.Kind == "node"),
                "括号内可有多个代号，明确标注的任意节点都能提取，普通日期不加时间标签");
            const string numbered = "年前，核对稿件（试样K7、分组4.3）";
            var codes = parse(numbered);
            check(codes.DueOn == "2027-02-05" && codes.Text == "核对稿件" && codes.OriginalText == numbered &&
                codes.Insight.Tags.Select(t => t.Text).SequenceEqual(new[] { "春节前", "试样K7", "分组4.3" }) &&
                parse("核对稿件【分组4.3】").Text == "核对稿件",
                "同组代号中的点分编号与节日分别保留，标题不重复编号");
            check(new[] { "4.3", "截至4.3", "截止日期4.3", "明天4.3", "明年4.3", "日期2027.4.3",
                "预算4.3", "总额4.3万元", "数量4.3份", "版本号4.3" }.All(value => !LocalTaskParser.SafeNode(value, true)) &&
                parse("核对稿件（分组4.3）").Text == "核对稿件（分组4.3）" &&
                parse("核对稿件（试样K7、预算4.3）").Text.Contains("预算4.3"),
                "日期、数量、价格和孤立的小数不因括号内有编号而丢失");
            const string details = "核对数量（至少3份）（请勿删改）（仅内部使用）（PDF）";
            check(parse(details).Text == details && parse(details).Insight.Tags.Count == 0 &&
                parse("审核里程碑27").Text == "审核里程碑27" && parse("核对（A1）的尺寸").Text == "核对（A1）的尺寸",
                "数量、否定词、普通括号说明及作为动作对象的节点都保留在正文");
            var limited = parse("归档" + String.Concat(Enumerable.Range(1, 13).Select(i => "（A" + i + "）")));
            string longText = new String('甲', 33);
            check(limited.Insight.Tags.Count == 12 && limited.Text == "归档（A13）" &&
                parse("归档【" + longText + "】").Text.Contains(longText),
                "超出数量和长度限制的标注仍保留在正文");
            var fake = new ModelClientTests.Offline();
            using (var http = new HttpClient(fake))
            {
                var client = new ModelClient(Path.Combine(root, "multi-tag-client"), http);
                client.Save(0, ModelClient.DefaultModels[0], ModelClientTests.DraftKey);
                Func<string, TaskDraft> analyze = text => TaskRecognition.Prepare(new TaskDraft { Text = text }, day,
                    client.AnalyzeAsync(text, day, CancellationToken.None).GetAwaiter().GetResult());
                fake.Reply = "{\"title\":\"校对两份稿件\",\"dateLabel\":\"青鸟封板\",\"metric\":\"两份\",\"dueOn\":\"2027-02-05\"," +
                    "\"tentative\":false,\"timeText\":\"年前\",\"timeKind\":\"relative\",\"command\":null,\"tags\":[" +
                    "{\"kind\":\"time\",\"text\":\"年前\"},{\"kind\":\"node\",\"text\":\"青鸟封板\"}," +
                    "{\"kind\":\"node\",\"text\":\"首轮试读\"},{\"kind\":\"node\",\"text\":\"青鸟封板\"}," +
                    "{\"kind\":\"node\",\"text\":\"错误节点\"},{\"kind\":\"node\",\"text\":\"两份\"}]}";
                var semantic = analyze("年前，校对两份稿件（青鸟封板、首轮试读）");
                check(fake.Count == 1 && fake.Body.Contains("tags") && semantic.Text == "校对两份稿件" &&
                    semantic.DueOn == "2027-02-05" && semantic.Insight.Metric == "两份" &&
                    semantic.Insight.Tags.Select(t => t.Text).SequenceEqual(new[] { "春节前", "青鸟封板", "首轮试读" }),
                    "一次模型请求能识别多个自定义节点，去重并拒绝虚构标签和数量");
                fake.Reply = "{\"title\":\"核对稿件\",\"dateLabel\":\"试样K7\",\"metric\":null,\"dueOn\":\"2027-02-05\"," +
                    "\"tentative\":false,\"timeText\":\"年前\",\"timeKind\":\"relative\",\"tags\":[" +
                    "{\"kind\":\"node\",\"text\":\"试样K7\"},{\"kind\":\"node\",\"text\":\"分组4.3\"}]}";
                var checkedCodes = analyze(numbered);
                check(checkedCodes.Text == codes.Text && checkedCodes.DueOn == codes.DueOn &&
                    MemoTag.Same(checkedCodes.Insight.Tags, codes.Insight.Tags),
                    "模型返回的多节点与本地识别一致，点分编号不覆盖截止日期");
                fake.Reply = "{\"title\":\"归档\",\"dateLabel\":null,\"metric\":null,\"dueOn\":\"2027-01-01\"," +
                    "\"tentative\":false,\"timeText\":\"青鸟封板\",\"timeKind\":\"relative\",\"tags\":[" +
                    "{\"kind\":\"node\",\"text\":\"青鸟封板\"},{\"kind\":\"node\",\"text\":\"不得\"}]}";
                var unsafeReply = analyze("不得归档（青鸟封板）");
                check(unsafeReply.DueOn == null && unsafeReply.Text == "不得归档" &&
                    unsafeReply.Insight.Tags.Single().Text == "青鸟封板",
                    "模型不能把未给出日期的节点变成截止日，也不能通过标签删掉否定词");
                const string equipment = "校准设备（A100）";
                var saved = new NoteStore();
                var note = saved.CreateBlank();
                var tasks = new TaskService(saved);
                var row = tasks.Add(new[] { parse(equipment) }, day, note.Id).Single();
                fake.Reply = "{\"title\":\"校准设备（A100）\",\"dateLabel\":null,\"metric\":null,\"dueOn\":null," +
                    "\"tentative\":false,\"timeText\":null,\"timeKind\":\"none\",\"tags\":[]}";
                check(MemoTag.Read(row).Count == 1 && tasks.ApplyRecognition(row, analyze(equipment)) &&
                    row.Text == equipment && row.DueOn == null && MemoTag.Read(row).Count == 0,
                    "经原文核对后，模型可把本地误识别为节点的设备型号归还正文");
                fake.Reply = "{\"title\":\"交稿\",\"dateLabel\":null,\"metric\":null,\"dueOn\":null," +
                    "\"tentative\":false,\"timeText\":null,\"timeKind\":\"none\",\"tags\":[{\"kind\":\"node\",\"text\":\"青鸟封板\"}]}";
                var eventOnly = analyze("交稿（青鸟封板）");
                check(eventOnly.Text == "交稿" && eventOnly.DueOn == null &&
                    eventOnly.Insight.Tags.Single().Text == "青鸟封板", "未命中本地词表也可仅凭原文语义提取自定义节点");
                Func<string, string, string, string, TaskDraft> proposed = (source, title, time, due) => {
                    fake.Reply = "{\"title\":\"" + title + "\",\"dateLabel\":null,\"metric\":null,\"dueOn\":\"" + due +
                        "\",\"tentative\":false,\"timeText\":\"" + time + "\",\"timeKind\":\"relative\",\"tags\":[]}";
                    return analyze(source);
                };
                var clock = proposed("明天下午3点开会", "开会", "明天下午3点", "2026-12-26");
                var numbers = proposed("明天 09:30 校对", "校对", "明天 09:30", "2026-12-26");
                var scope = proposed("明天整理材料，核对预算", "核对预算", "明天整理材料", "2026-12-26");
                check(clock.Text == "下午3点开会" && numbers.Text == "09:30 校对" && scope.Text == "整理材料，核对预算" &&
                    new[] { clock, numbers, scope }.All(d => d.DueOn == "2026-12-26"),
                    "模型返回的日期片段过宽时，保留具体时刻和并列工作");
                const string records = "汇总6月15日的会议纪要";
                const string later = "下周五后再提交";
                var report = proposed(records, "汇总的会议纪要", "6月15日", "2027-06-15");
                var start = proposed(later, "再提交", "下周五后", "2027-01-01");
                check(report.DueOn == null && report.Text == records && start.DueOn == null && start.Text == later,
                    "模型不能把记录所属日期或起始条件改成截止日");
                var incomplete = proposed(both, "核对清单（里程碑27）", "年前", "2027-02-05");
                check(incomplete.Text == "核对清单" &&
                    incomplete.Insight.Tags.Select(t => t.Text).SequenceEqual(new[] { "春节前", "里程碑27" }),
                    "模型漏掉明确的里程碑标注时，保留本地提取的时间与节点");

                const string request = "这件事也替我记一下";
                Func<string, string, string, TaskDraft> prefixed = (source, prefix, title) => {
                    fake.Reply = "{\"title\":\"" + title + "\",\"requestPrefix\":\"" + prefix + "\"," +
                        "\"dateLabel\":null,\"metric\":null,\"dueOn\":null,\"tentative\":false," +
                        "\"timeText\":null,\"timeKind\":\"none\",\"command\":null,\"tags\":[]}";
                    return analyze(source);
                };
                const string plain = request + "，核对清单";
                var captured = tasks.Add(new[] { parse(plain) }, day, note.Id).Single();
                var stripped = prefixed(plain, request, "核对清单");
                check(stripped.Text == "核对清单" && stripped.OriginalText == plain && stripped.DueOn == null &&
                    tasks.ApplyRecognition(captured, stripped) && captured.Text == "核对清单" &&
                    captured.OriginalText == plain && captured.DueOn == null && MemoTag.Read(captured).Count == 0,
                    "无日期、指标或标签的口语请求也能在原任务上精简标题并保留原句");

                const string spoken = request + "，尽量年前核对清单（试样K7）";
                fake.Reply = "{\"title\":\"核对清单\",\"requestPrefix\":\"" + request + "\"," +
                    "\"dateLabel\":\"试样K7\",\"metric\":null,\"dueOn\":\"2027-02-05\",\"tentative\":true," +
                    "\"timeText\":\"年前\",\"timeKind\":\"relative\",\"command\":null,\"tags\":[" +
                    "{\"kind\":\"time\",\"text\":\"年前\"},{\"kind\":\"node\",\"text\":\"试样K7\"}]}";
                var spokenTask = analyze(spoken);
                check(spokenTask.Text == "核对清单" && spokenTask.OriginalText == spoken &&
                    spokenTask.DueOn == "2027-02-05" && spokenTask.Insight != null && spokenTask.Insight.Tentative &&
                    spokenTask.Insight.Tags.Select(t => t.Kind + t.Text).SequenceEqual(new[] { "time春节前", "node试样K7" }),
                    "去掉口语请求后仍保留原句、尽量完成的时间和自定义节点");

                check(prefixed(plain, "帮我记一下", "核对清单").Text == plain &&
                    prefixed("不要核对清单", "不要", "核对清单").Text == "不要核对清单" &&
                    prefixed("至少三份，核对清单", "至少三份", "核对清单").Text == "至少三份，核对清单",
                    "模型不能虚构请求前缀，也不能把否定词或数量要求当成请求语气删掉");
                check(prefixed(request + "，核对附件和清单", request, "核对清单").Text.Contains("核对附件和清单") &&
                    prefixed("整理材料，核对清单", "整理材料", "核对清单").Text == "整理材料，核对清单" &&
                    prefixed(plain + "，再整理材料", request, "核对清单").Text.Contains("核对清单，再整理材料"),
                    "模型不能借精简前缀删掉正文中段或省略前后任一项工作");
                client.Clear();
            }
        }
    }
}
