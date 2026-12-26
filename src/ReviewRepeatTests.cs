using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static class ReviewRepeatTests
    {
        internal static void Run(string root, Action<bool, string> check)
        {
            var day = new DateTime(2026, 12, 26);
            var store = new NoteStore();
            var note = store.CreateBlank();
            var file = new Persistence(Path.Combine(root, "review-repeat"));
            using (var controller = new Controller(Application.Current, store, file, null, false, day))
            {
                var window = controller.GetWindow(note);
                try
                {
                    window.ShowTasks(day);
                    var view = (FrameworkElement)window.Content;
                    var size = new Size(314, 300);
                    Action layout = delegate { view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout(); };
                    layout();
                    Func<string, TextBox> field = name => MonthUiTests.Named<TextBox>(view, name);
                    Func<string, Button> button = name => MonthUiTests.Named<Button>(view, name);
                    Action<string> click = name => {
                        var target = button(name);
                        if (!target.IsEnabled) throw new InvalidOperationException(name);
                        target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    Func<string, bool> printed = text => MonthUiTests.Visible<TextBlock>(MonthUiTests.Visible<TaskReview>(view).Single())
                        .Any(t => t.Text == text);
                    Func<string> preview = () => MonthUiTests.Visible<TextBlock>(view)
                        .Single(t => AutomationProperties.GetAutomationId(t) == "TaskReviewNext").Text;
                    Func<string, bool> selected = name => AutomationProperties.GetItemStatus(button(name)) == "已选";
                    Func<bool> fixedDays = () => printed("按指定星期执行") && !MonthUiTests.Visible<Button>(view)
                        .Any(b => AutomationProperties.GetName(b) == "按完成日");
                    Action<string> repeat = rule => { click("确认任务重复"); click(rule); };
                    Action<string> setStart = date => {
                        click("确认任务开始日期"); field("输入日期").Text = date; click("确认输入的日期");
                    };
                    var input = field("新增任务 1");
                    TaskDraft result = null;
                    Action<TaskDraft> review = draft => {
                        result = null;
                        window.ReviewTask(input, day, draft, null, null, delegate(TaskDraft value, Project project, Action close) {
                            result = value;
                            close();
                        });
                        layout();
                    };

                    const string source = "明天开始，每隔一个月换一次猫砂。";
                    input.Text = source;
                    var parsed = new TaskDraft { Text = "换猫砂", Repeat = "monthly", ScheduleFrom = "2026-12-27" };
                    review(parsed);
                    var save = button("确认添加");
                    check(printed("每月") && printed("2026.12.27") && preview() == "下次 2027.1.27" &&
                        save.TranslatePoint(new Point(0, save.ActualHeight), view).Y <= size.Height,
                        "窄窗可核对开始日期和下次换砂日期，底部确认按钮可见");
                    field("确认任务标题").Text = "更换猫砂";
                    repeat("周一至周五");
                    check(preview().Contains("首次 12.28") && preview().Contains("下次 2026.12.29") &&
                        field("确认任务标题").Text == "更换猫砂", "周末起的工作日循环预览首次周一，保留刚编辑的标题");
                    check(fixedDays(), "工作日按指定星期执行，不允许按完成日顺延");
                    repeat("每天");
                    check(preview() == "下次 2026.12.28", "从确认页改为每天后立即刷新次日日期");
                    repeat("每周");
                    check(preview() == "下次 2027.1.3", "每周循环按所选开始日跨年");
                    repeat("每月");
                    click("确认任务开始日期"); click("关闭日期选择");
                    check(preview() == "下次 2027.1.27" && field("确认任务标题").Text == "更换猫砂",
                        "关闭日期选择后保持当前重复规则、日期和标题");
                    setStart("2026-12-25");
                    check(!button("确认添加").IsEnabled && preview().Contains("不能早于"), "开始日早于创建日时原地提示");
                    setStart("2027-01-31");
                    check(button("确认添加").IsEnabled && preview() == "下次 2027.2.28" && parsed.ScheduleFrom == "2026-12-27" && result == null,
                        "确认页修改月末起点保留原草稿，预览按目标月天数调整");
                    repeat("不重复");
                    check(printed("无截止日期") && button("确认任务截止日期").IsEnabled && !printed("下次起算"),
                        "取消识别的重复安排，不把开始日期变成截止日");
                    repeat("每月"); click("确认添加");
                    check(result.Repeat == "monthly" && result.ScheduleFrom == "2027-01-31" && result.DueOn == null &&
                        result.Text == "更换猫砂" && result.OriginalText == source, "确认只提交最终规则、开始日和标题，原句仍可回查");

                    input.Text = "年前复查记录（复核A7）";
                    var dated = new TaskDraft { Text = "复查记录", DueOn = "2027-02-05",
                        Tags = new List<MemoTag> { new MemoTag("time", "春节前") { LinkedDue = "2027-02-05" },
                            new MemoTag("node", "复核A7") } };
                    review(dated); repeat("每月");
                    check(printed("2027.2.5") && !printed("春节前") && printed("复核A7"),
                        "截止日可用作首次执行日期，循环隐藏一次性节日标签，保留节点");
                    repeat("不重复");
                    check(printed("春节前") && printed("2027.2.5"), "切回一次性任务恢复原截止日和相关标签");
                    repeat("每周"); click("确认添加");
                    check(result.Repeat == "weekly" && result.ScheduleFrom == "2027-02-05" && result.DueOn == null &&
                        result.Insight.DueOn == null && result.Tags.Single().Text == "复核A7",
                        "截止日改为周循环后保存的任务不会保留冲突的日期或过期标签");

                    input.Text = "每周一、周五清洗饮水机";
                    var chosen = RepeatRule.Make("weekly", 1, "15");
                    review(new TaskDraft { Text = "清洗饮水机", Repeat = chosen, ScheduleFrom = "2026-12-27" });
                    check(fixedDays(), "每周多选星期不提供按完成日选项");
                    check(printed(WorkDates.RuleLabel(chosen)) && preview() == "执行日 2026.12.28 · 2027.1.1 · 1.4",
                        "自定义重复预告三个执行日，跨年显示新年份");
                    field("确认任务标题").Text = "复核清洗记录";
                    setStart("2027-01-02");
                    check(printed("2027.1.2") && preview() == "执行日 2027.1.4 · 1.8 · 1.11",
                        "开始日期与指定工作日可不同，改动立即刷新执行日");
                    repeat("每周");
                    check(preview() == "下次 2027.1.9", "改回每周后跟随用户选择的开始日期，不沿用预览中的周一");
                    click("确认添加");
                    check(result.Repeat == "weekly" && result.ScheduleFrom == "2027-01-02" && result.Text == "复核清洗记录",
                        "更换规则和开始日期保留编辑后的标题");

                    input.Text = "每两个月更换滤芯";
                    var filter = RepeatRule.Make("monthly", 2);
                    review(new TaskDraft { Text = "更换滤芯", Repeat = filter, ScheduleFrom = "2026-12-31" });
                    check(preview() == "执行日 2026.12.31 · 2027.2.28 · 4.30", "跨越二月后仍按原始月末预告下次执行");
                    click("确认添加");
                    check(result.Repeat == filter && result.ScheduleFrom == "2026-12-31" && result.DueOn == null,
                        "确认添加保持自定义月份间隔");

                    input.Text = "复核清单";
                    var longRule = RepeatRule.Make("weekly", 999, "123456");
                    review(new TaskDraft { Text = input.Text, Repeat = longRule, ScheduleFrom = "2026-12-31" });
                    var wrapped = button("确认任务重复");
                    var startButton = button("确认任务开始日期");
                    check(printed(WorkDates.RuleLabel(longRule)) && wrapped.TranslatePoint(new Point(0, wrapped.ActualHeight), startButton).Y <= 1,
                        "窄窗长规则完整显示且不与日期行重叠");
                    repeat("每年");
                    setStart("2028-02-29");
                    check(preview() == "执行日 2028.2.29 · 2029.2.28 · 2030.2.28", "每年重复预告未来三个执行日，非闰年顺应月末");
                    click("确认添加");

                    input.Text = "每两周换猫砂";
                    string fortnight = RepeatRule.Make("weekly", 2);
                    var cycle = new TaskDraft { Text = "换猫砂", Repeat = fortnight, ScheduleFrom = "2026-12-27" };
                    review(cycle);
                    string forecast = preview();
                    check(selected("按原计划") && forecast == "执行日 2026.12.27 · 2027.1.10 · 1.24",
                        "双周任务默认按原计划，显示固定执行日");
                    field("确认任务标题").Text = "更换猫砂";
                    click("按完成日");
                    check(selected("按完成日") && printed(WorkDates.RuleLabel(fortnight)) && printed("2026.12.27") &&
                        preview() == "完成后 2 周再执行" && cycle.Repeat == fortnight,
                        "按完成日仅显示首次日期及间隔，不预设未来日期或修改原草稿");
                    var tags = button("确认任务标签");
                    check(tags.TranslatePoint(new Point(0, tags.ActualHeight), button("确认添加")).Y <= 0,
                        "窄窗双周任务选择起算方式后，标签行仍在确认按钮上方");
                    click("按原计划");
                    check(selected("按原计划") && preview() == forecast, "改回原计划恢复同一个双周排期");
                    click("按完成日");
                    setStart("2027-01-01");
                    check(selected("按完成日") && printed("2027.1.1") && field("确认任务标题").Text == "更换猫砂",
                        "修改首日保留按完成日起算和标题");
                    click("确认添加");
                    check(result.Repeat == "after:weekly:2" && result.ScheduleFrom == "2027-01-01" && result.DueOn == null,
                        "确认页提交首日和从完成日起算的双周规则");

                    input.Text = "完成后一个月再换滤芯";
                    review(new TaskDraft { Text = "换滤芯", Repeat = "after:monthly", ScheduleFrom = "2027-01-31" });
                    check(selected("按完成日") && printed("每月") && !printed(WorkDates.RuleLabel("after:monthly")) &&
                        preview().Contains("1 个月"), "确认页保留已识别的完成日起算方式，频率行不重复描述");
                    repeat("每周");
                    check(selected("按完成日") && preview().Contains("1 周"), "切换为兼容频率仍然按完成日起算");
                    repeat("周一至周五");
                    check(fixedDays() && preview().Contains("首次 2.1"), "从按完成日切换为周一至周五，恢复固定日期");
                    click("确认添加");
                    check(result.Repeat == "weekdays", "固定星期不会保存不相容的按完成日模式");
                }
                finally { controller.Exiting = true; window.Close(); }
            }
        }
    }
}
