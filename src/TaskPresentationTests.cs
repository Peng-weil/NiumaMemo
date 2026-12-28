using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static partial class ExperienceTests
    {
        static bool IsStruck(TextBlock text)
        {
            return text.TextDecorations != null && text.TextDecorations.Any(d => d.Location == TextDecorationLocation.Strikethrough);
        }

        internal static void TaskPresentation(string root, Action<bool, string> check)
        {
            const string sentence = "完成方案初稿，计划周三开始第一轮校对";
            var split = TaskCaption.Read(sentence);
            check(split.Title == "完成方案初稿" && split.Detail == "计划周三开始第一轮校对" &&
                split.Compose(split.Title, split.Detail) == sentence, "长句按分句显示，未改正文时保留原句标点");
            check(new[] { "检查清单", "核对样本（编号，日期和时间）", "复核本次1,200个样本的总数", "如果资料还不完整，先不要发送报告" }
                .All(s => TaskCaption.Read(s).Title == s), "短句、条件、数量与括号内逗号不会被误拆");
            check(!TaskCaption.Read(sentence, "自动完成项目").Suggested &&
                !TaskCaption.Read("项目暂停，不要提交正在调整的采购预算方案和说明", "提交采购预算").Suggested,
                "不展示虚构内容或遗漏关键否定的标题建议");
            var day = new DateTime(2027, 1, 8);
            var alpha = new Project { Name = "设计", Color = 0 };
            var beta = new Project { Name = "研究", Color = 1 };
            var store = new NoteStore { Projects = new List<Project> { alpha, beta } };
            var note = store.CreateBlank();
            note.GroupByProject = true; note.Title = "工作便签";
            var disk = new Persistence(Path.Combine(root, "caption-test"));
            using (var controller = new Controller(Application.Current, store, disk, null, false, day))
            {
                var window = controller.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)window.Content;
                    int width = 456;
                    Action layout = delegate {
                        window.Width = width; window.Height = 520;
                        view.Measure(new Size(width, 520)); view.Arrange(new Rect(0, 0, width, 520)); view.UpdateLayout();
                    };
                    Action<string> click = name => { Named<Button>(view, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout(); };
                    Func<string, TextBox> field = name => Named<TextBox>(view, name);
                    Func<PlannerTask, TaskRowView> row = t => Visible<TaskRowView>(view).Single(r => r.Task == t);
                    Func<DependencyObject, string, TextBlock> block = (r,id) => Visible<TextBlock>(r)
                        .Single(t => AutomationProperties.GetAutomationId(t) == id);
                    window.ShowTasks(day); layout();
                    var added = controller.Tasks.Add(new[] {
                        new TaskDraft { Text = "核对接口清单", ProjectId = alpha.Id, DueOn = "2027-01-09" },
                        new TaskDraft { Text = sentence, ProjectId = alpha.Id, DueOn = "2027-01-12",
                            Tags = new List<MemoTag> { new MemoTag("node", "评审 A") } },
                        new TaskDraft { Text = "整理现场记录", ProjectId = alpha.Id, DueOn = "2027-01-18" },
                        new TaskDraft { Text = "补齐试验报告\n复核第二组的原始数据，附上采集说明和曲线图。", ProjectId = beta.Id,
                            DueOn = "2027-02-05", Tags = new List<MemoTag> { new MemoTag("time", "春节前") } },
                        new TaskDraft { Text = "预约会议室", ProjectId = beta.Id },
                        new TaskDraft { Text = "汇总校对意见，整理一份清单给设计组", ProjectId = alpha.Id, DueOn = "2027-01-06" }
                    }, day.AddDays(-5), note.Id);
                    controller.Tasks.Complete(added.Last(), true, day.AddDays(-1)); layout();
                    var board = Visible<PlannerBoard>(view).Single();
                    var historical = row(added.Last());
                    var stamp = Visible<Button>(historical).Single(t => AutomationProperties.GetAutomationId(t) == "TaskDate");
                    check((string)stamp.Content == "1.7" && stamp.ToolTip.ToString().Contains("2027.1.6") &&
                        new[] { "TaskTitle", "TaskDetail" }.Select(id => block(historical, id)).All(t =>
                            IsStruck(t) && t.Foreground.ToString() == Ui.Brush(Palette.Get(note.Theme).Muted).ToString() && t.Opacity == 1),
                        "跨天完成记录的标题和说明变灰划线，保留完成日和原截止提示");
                    stamp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    check(Visible<CalendarPanel>(view).Any(), "点已完成日期可以修正打卡日期");
                    click("关闭日期选择");
                    window.FilterProjects(null); controller.Flush(); layout();
                    foreach (int w in new[] { 314, 456 })
                    {
                        width = w; layout();
                        var title = block(row(added[1]), "TaskTitle");
                        var detail = block(row(added[1]), "TaskDetail");
                        var a = title.TranslatePoint(new Point(), view);
                        var b = detail.TranslatePoint(new Point(), view);
                        check(Math.Abs(a.X - b.X) <= 1 && b.Y >= a.Y + title.ActualHeight - 1 && detail.ActualWidth > 0 &&
                            detail.FontSize < title.FontSize && detail.Opacity >= 0.7 && title.FontWeight == FontWeights.Normal &&
                            title.FontFamily.Source == detail.FontFamily.Source && !IsStruck(title) && !IsStruck(detail),
                            w + " 宽下常规字重标题与说明左对齐，说明不遮挡首行");
                        GuideSnapshot(view, Path.Combine(root, "task-list-" + w + ".png"));
                    }
                    var moving = row(added[1]);
                    var point = row(added[0]).TranslatePoint(new Point(12, 3), board);
                    board.TrackDrag(moving, point, moving.TranslatePoint(new Point(8, 6), board)); layout();
                    var drag = Visible<Border>(board).Single(b => AutomationProperties.GetAutomationId(b) == "TaskDragPreview");
                    check(drag.Opacity > .5 && drag.Opacity < 1 && moving.Opacity < .4 &&
                        Math.Abs(Canvas.GetTop(drag) + 6 - point.Y) < 1 && Math.Abs(drag.Width - moving.ActualWidth) < 1 &&
                        Visible<Border>(board).Any(b => AutomationProperties.GetAutomationId(b) == "TaskDropLine"),
                        "拖动时整行连同说明跟随抓取点，落点显示插入线");
                    GuideSnapshot(view, Path.Combine(root, "task-drag.png"));
                    check(board.EndRowDrag() && moving.Opacity == 1 && !board.EndRowDrag() && added[0].Order < added[1].Order,
                        "取消拖动还原整行且不修改排序");
                    click("编辑任务：" + sentence);
                    check(field("确认任务标题").Text == split.Title && field("任务说明").Text == split.Detail &&
                        field("确认任务标题").FontWeight == FontWeights.Normal &&
                        field("确认任务标题").FontFamily.Source == field("任务说明").FontFamily.Source,
                        "编辑时标题和说明用相同的常规字体，内容可分别修改");
                    GuideSnapshot(view, Path.Combine(root, "task-fields.png"));
                    click("更新任务");
                    check(added[1].Text == sentence, "确认未改动的自动分段时不改写任务或同步数据");
                    click("编辑任务：" + added[0].Text); click("添加任务说明");
                    field("任务说明").Text = "分别核对接口名称与单位"; click("更新任务");
                    var reloaded = disk.Load().PlannerTasks.Single(t => t.Id == added[0].Id);
                    check(TaskCaption.Read(reloaded.Text).Detail == "分别核对接口名称与单位" && reloaded.OriginalText == "核对接口清单" &&
                        NoteLookup.Find(note, store.PlannerTasks, "接口名称", day).Task == added[0],
                        "给短任务添加说明后保存原文，可以搜索说明且重开不丢失");
                    click("编辑任务：" + added[0].Text); field("任务说明").Clear(); click("取消编辑任务");
                    check(added[0].Text == reloaded.Text, "取消清空说明后内容仍在");
                    note.Theme = "dark"; window.Render(); layout();
                    GuideSnapshot(view, Path.Combine(root, "task-list-dark.png"));
                    controller.Tasks.Complete(added.Last(), false, day); layout();
                    check(!added.Last().Done && new[] { "TaskTitle", "TaskDetail" }.All(id => {
                        var part = block(row(added.Last()), id);
                        return !IsStruck(part) && part.Foreground.ToString() == Ui.Brush(Palette.Get(note.Theme).Ink).ToString();
                    }), "夜色主题取消完成时，原任务标题和说明恢复正常文字且不再划线");
                    string originalFont = note.Font;
                    note.Font = "KaiTi"; note.Bold = true; window.Render(); layout();
                    var custom = block(row(added[1]), "TaskTitle");
                    check(custom.FontFamily.Source.StartsWith("KaiTi") && custom.FontWeight == FontWeights.Bold,
                        "手动选择的字体和加粗始终优先于任务默认样式");
                    note.Font = originalFont; note.Bold = false; window.Render(); layout();
                    const string full = "检查上次交付的接口文档和设计要求，归档本次复核结果";
                    const string suggestion = "检查接口文档和设计要求";
                    var input = field("新增任务 1"); input.Text = full;
                    TaskDraft accepted = null;
                    Action review = () => {
                        window.ReviewTask(input, day, new TaskDraft { Text = full }, null, null,
                            (draft, project, close) => { accepted = draft; close(); }, suggestion);
                        layout();
                    };
                    review();
                    check(field("确认任务标题").Text == suggestion && field("任务说明").Text == full && accepted == null,
                        "建议的短标题和完整正文分开供核对，未确认前不添加");
                    click("不用 AI 短标题");
                    check(field("确认任务标题").Text == full && !Visible<TextBox>(view)
                        .Any(t => AutomationProperties.GetName(t) == "任务说明"), "一键放弃标题建议可回到完整正文");
                    click("返回修改"); review();
                    field("确认任务标题").Text = "复核交付文档"; click("确认添加");
                    check(accepted.Text == "复核交付文档\n" + full && accepted.OriginalText == full,
                        "确认后采用手动修改的标题且保留正文和原句");
                    window.EditPlan(added[0]); layout();
                    check(field("总任务").Text == "核对接口清单" && field("总任务说明").Text == "分别核对接口名称与单位",
                        "拆分为阶段时原任务说明进入独立编辑框");
                    field("阶段名称 1").Text = "检查单位"; click("阶段截止日 1");
                    field("输入日期").Text = "2027-01-08"; click("确认输入的日期");
                    click("保存分阶段任务");
                    check(added[0].HasStages && added[0].Text == reloaded.Text, "拆为分阶段任务后说明与标题完整保留");
                }
                finally { controller.Exiting = true; window.Close(); }
            }
        }
    }
}
