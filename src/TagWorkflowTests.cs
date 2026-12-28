using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static class TagWorkflowTests
    {
        internal static void Run(string root, Action<bool, string> check)
        {
            const string source = "年前，整理清单（封板A7）";
            var day = new DateTime(2026, 12, 26);
            var store = new NoteStore();
            var note = store.CreateBlank();
            note.Width = 344; note.Height = 436;
            var file = new Persistence(Path.Combine(root, "tag-workflow"));
            var control = new Controller(Application.Current, store, file, null, false, day);
            var project = control.Tasks.CreateProject("校对", 0);
            var window = control.GetWindow(note);
            try
            {
                var view = (FrameworkElement)window.Content;
                Action layout = delegate {
                    var size = new Size(window.Width, window.Height);
                    view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout();
                };
                Action<string> click = delegate(string name) {
                    layout();
                    var button = MonthUiTests.Named<Button>(view, name);
                    if (!button.IsEnabled) throw new InvalidOperationException(name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    if (name == "添加任务 1") TaskReviewTests.ConfirmIfOpen(view);
                };
                Func<int, TextBox> field = n => MonthUiTests.Named<TextBox>(view, "标签名称 " + n);
                Func<int, CheckBox> show = n => MonthUiTests.Named<CheckBox>(view, "显示标签 " + n);
                window.ShowTasks(day); window.FilterProjects(project.Id); layout();
                var input = MonthUiTests.Named<TextBox>(view, "新增任务 1");
                input.Text = source; layout();
                var suggestion = MonthUiTests.Named<Button>(view, "编辑草稿标签 1");
                var chips = MonthUiTests.Visible<TextBlock>(suggestion).ToList();
                check(chips.Count == 2 && chips[0].Text == "春节前" && chips[1].Text == "封板A7" &&
                    chips[0].TranslatePoint(new Point(), view).Y == chips[1].TranslatePoint(new Point(), view).Y,
                    "窄窗口输入时同时显示时间与节点，短标签排在一行");
                click("编辑草稿标签 1");
                show(1).IsChecked = false; field(2).Text = "复核关口";
                click("保存标签");
                check(note.Drafts.Single().Tags[0].Hidden && input.Text == source &&
                    NoteLookup.Find(note, store.PlannerTasks, "复核关口", day).DraftIndex == 0,
                    "标签修改只存入当前草稿，可查找且保留输入原文");
                click("添加任务 1");
                var task = store.PlannerTasks.Single();
                var row = MonthUiTests.Visible<TaskRowView>(view).Single();
                Func<string, bool> printed = value => MonthUiTests.Visible<TextBlock>(row).Any(t => t.Text == value);
                check(task.Text == "整理清单" && task.DueOn == "2027-02-05" && task.OriginalText == source &&
                    printed("复核关口") && !printed("春节前") && !printed("封板A7") && note.Drafts.Single().Tags == null &&
                    file.Load().PlannerTasks.Single().Tags[0].Hidden, "提交采用预览选择，时间标签可隐藏，日期不变且不带入下一条");
                var dot = MonthUiTests.Named<Button>(row, "项目：校对 · 整理清单");
                check(!printed(project.Name) && dot.Content is Border && dot.Opacity == 1 && dot.ActualWidth >= 16 &&
                    dot.ToolTip.ToString().Contains(project.Name), "选中项目后仍有可点击的项目色点，悬停可看全名");
                click("编辑标签：整理清单"); click("确认任务标签");
                show(1).IsChecked = true; click("添加标签"); field(3).Text = "本轮"; click("时间标签 3"); click("保存标签");
                check(!printed("本轮"), "标签只存入编辑弹窗，更新前不会改动列表");
                click("更新任务");
                check(printed("春节前") && printed("复核关口") && printed("本轮") && printed("2.5") &&
                    task.Tags[2].LinkedDue == null, "保存后可添加独立时间标签并恢复显示，使用统一的截止日期");
                click("编辑标签：整理清单"); click("确认任务标签"); click("删除标签 1"); click("取消标签编辑"); click("取消编辑任务");
                check(task.Tags.Count == 3 && printed("春节前"), "取消编辑不会删除已存标签");
                control.Tasks.SetDeadline(task, day.AddDays(8)); layout();
                check(task.DueOn == "2027-01-03" && !printed("春节前") && printed("本轮") && printed("复核关口") &&
                    task.Tags.Count == 2, "改期只移除跟随旧日期的时间标签");
                click("编辑标签：整理清单"); click("确认任务标签"); show(1).IsChecked = show(2).IsChecked = false;
                click("保存标签"); click("更新任务");
                check(!printed("复核关口") && !printed("本轮") && NoteLookup.Find(note, store.PlannerTasks, "复核关口", day).Task == task,
                    "隐藏所有标签后仍可按标签查找原任务");
                Action menu = delegate {
                    window.TaskMenu(task, MonthUiTests.Visible<CheckBox>(row).Single());
                    click("编辑任务"); click("确认任务标签");
                };
                menu(); click("删除标签 2"); click("删除标签 1"); click("保存标签"); click("更新任务");
                check(MemoTag.Read(file.Load().PlannerTasks.Single()).Count == 0 && task.OriginalText == source,
                    "从右键菜单清空标签，重新读取不恢复旧标签，保留原文");
                menu(); field(1).Text = "自定义阶段"; click("保存标签"); click("更新任务");
                check(printed("自定义阶段") && file.Load().PlannerTasks.Single().Tags.Single().Text == "自定义阶段",
                    "没有标签的任务可以从右键菜单新建标签");
                input.Text = "明年三月，核对样张"; click("添加任务 1");
                var monthly = store.PlannerTasks.Last();
                var monthRow = MonthUiTests.Visible<TaskRowView>(view).Single(r => r.Task == monthly);
                check(monthly.MonthOnly && MemoTag.Read(monthly).Count == 0 && MonthUiTests.Visible<TextBlock>(monthRow)
                    .Any(t => t.Text == "2027年3月") && NoteLookup.Find(note, store.PlannerTasks, "2027-03-31", day) == null,
                    "月份精度与具体日期使用同一列，显示、查找均不虚构月底截止");
                input.Text = "2月28日复核材料"; click("添加任务 1"); layout();
                var plain = MonthUiTests.Visible<TaskRowView>(view).Single(r => r.Task == store.PlannerTasks.Last());
                Func<TaskRowView, Button> deadline = r => MonthUiTests.Visible<Button>(r).Single(b =>
                    AutomationProperties.GetAutomationId(b) == "TaskDate");
                Func<FrameworkElement, double> right = e => e.TranslatePoint(new Point(e.ActualWidth, 0), view).X;
                foreach (var width in new[] { 344, 448, 582 })
                {
                    window.Width = width; layout();
                    var dates = new[] { deadline(row), deadline(monthRow), deadline(plain) };
                    check(dates.Max(right) - dates.Min(right) < 1 && dates[0].FontSize == dates[2].FontSize &&
                        dates[0].Content.ToString() == "1.3" && dates[2].Content.ToString() == "2.28" &&
                        Math.Abs(right(MonthUiTests.Visible<CheckBox>(row).Single()) -
                            right(MonthUiTests.Visible<CheckBox>(plain).Single())) < 1,
                        width + " 宽下有标签、无标签与仅月份的任务日期和勾选框同列显示");
                }
            }
            finally { control.Exiting = true; window.Close(); control.Dispose(); }

            var old = new PlannerTask { OriginalText = source, Text = "按新要求复核清单", CreatedOn = Planner.DateKey(day),
                DueOn = "2027-02-05", DateLabel = "春节前" };
            MemoTag.Upgrade(old);
            check(old.Text == "按新要求复核清单" && old.OriginalText == source && old.Tags.Count == 2,
                "旧版本已经改过的标题不被原文覆盖");
        }
    }
}
