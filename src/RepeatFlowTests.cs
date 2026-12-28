using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LightNote
{
    internal static class RepeatFlowTests
    {
        internal static void Run(string root, Action<bool, string> check)
        {
            var saturday = new DateTime(2026, 12, 26);
            var sunday = saturday.AddDays(1);
            var store = new NoteStore();
            var note = store.CreateBlank();
            var disk = new Persistence(Path.Combine(root, "repeat-flow"));
            using (var control = new Controller(Application.Current, store, disk, null, false, saturday))
            {
                var window = control.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)window.Content;
                    var size = new Size(420, 540);
                    Action layout = () => { view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout(); };
                    Action<DateTime> visit = date => { window.ShowTasks(date); layout(); };
                    Func<string, TextBox> field = name => MonthUiTests.Named<TextBox>(view, name);
                    Action<string> click = name => {
                        var b = MonthUiTests.Named<Button>(view, name);
                        if (!b.IsEnabled) throw new InvalidOperationException(name);
                        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    Action<string> prepare = text => { field("新增任务 1").Text = text; layout(); click("添加任务 1"); };
                    Func<string, PlannerTask> add = text => {
                        prepare(text); click("确认添加"); return store.PlannerTasks.Last();
                    };
                    visit(saturday);
                    var board = MonthUiTests.Visible<PlannerBoard>(view).Single();
                    Func<PlannerTask, TaskRowView> row = task => MonthUiTests.Visible<TaskRowView>(board).Single(r => r.Task == task);
                    const string original = "新建猫咪日常项目，明天开始，每隔一个月换一次猫砂。";
                    prepare(original);
                    check(store.Projects.Count == 0 && store.PlannerTasks.Count == 0 && field("确认任务标题").Text == "换一次猫砂",
                        "项目、起始日期和月循环在确认前都只存在于草稿");
                    click("确认添加");
                    var litter = store.PlannerTasks.Single();
                    var project = store.Projects.Single();
                    check(project.Name == "猫咪日常" && litter.ProjectId == project.Id && litter.Repeat == "monthly" &&
                        litter.ScheduleFrom == "2026-12-27" && litter.DueOn == null && litter.OriginalText == original &&
                        board.PendingCount == 0 && row(litter).Group == WorkGroup.Upcoming && !row(litter).CanMove &&
                        !MonthUiTests.Visible<CheckBox>(row(litter)).Any(), "明天开始的月循环在预告中只出现一次，不计入当天待办，不能提前误勾");
                    click("查看下次重复 2026-12-27：换一次猫砂");
                    check(window.SelectedDay == sunday && row(litter).Group == WorkGroup.Daily && board.PendingCount == 1,
                        "点下次日期进入执行日，出现当次打卡框");
                    Action tick = () => { MonthUiTests.Named<CheckBox>(view, "完成：换一次猫砂").IsChecked = true; layout(); };
                    control.RefreshToday(sunday);
                    tick();
                    check(board.PendingCount == 0 && !litter.Done && litter.CompletedDays.Single() == "2026-12-27" &&
                        MonthUiTests.Visible<TextBlock>(view).Any(t => t.Text.Contains("下次 2027.1.27")),
                        "当次完成提示下次日期，不提前生成下月任务");
                    click("撤销上次完成或删除");
                    check(board.PendingCount == 1 && !Planner.DoneOn(litter, sunday), "撤销只恢复本次打卡");
                    tick(); visit(sunday.AddDays(1));
                    check(row(litter).Group == WorkGroup.Upcoming && board.PendingCount == 0 &&
                        !Planner.IsPending(litter, new DateTime(2027, 1, 26)), "月循环间隔日不会成为待办");
                    click("查看下次重复 2027-01-27：换一次猫砂");
                    check(board.PendingCount == 1 && store.PlannerTasks.Count == 1 && Planner.DoneOn(litter, sunday),
                        "下月同日仍是同一个任务，首日完成记录保持不变");

                    control.RefreshToday(saturday); visit(saturday);
                    var feed = add("每天加猫粮");
                    var bowl = add("每日洗猫碗");
                    var water = add("每周日清洗饮水机");
                    var weekday = add("工作日检查自动喂食器");
                    var visitDate = add("1月12日之前打疫苗");
                    check(feed.Repeat == "daily" && bowl.Repeat == "daily" && water.Repeat == "weekly" &&
                        weekday.Repeat == "weekdays" && visitDate.Repeat == null && visitDate.DueOn == "2027-01-12" &&
                        store.PlannerTasks.All(t => t.ProjectId == project.Id) && board.PendingCount == 3,
                        "同时添加每天、每周、周一至周五和疫苗截止日，不串项目、频率或日期");
                    check(row(water).Group == WorkGroup.Upcoming && row(weekday).Group == WorkGroup.Upcoming &&
                        row(feed).Group == WorkGroup.Daily && row(bowl).Group == WorkGroup.Daily && board.EarliestLabel == "最早 1.12",
                        "非执行日的预告不会挤掉一次性截止日或干扰最早任务定位");
                    visit(sunday);
                    check(board.PendingCount == 4 && row(water).Group == WorkGroup.Daily && row(weekday).Group == WorkGroup.Upcoming,
                        "星期日出现本周任务，不出现工作日待办");
                    visit(sunday.AddDays(1));
                    check(board.PendingCount == 4 && row(weekday).Group == WorkGroup.Daily && row(water).Group == WorkGroup.Upcoming,
                        "星期一工作日任务转为可勾选，周任务恢复预告");
                    click("编辑重复安排：换一次猫砂"); click("编辑任务"); click("确认任务开始日期");
                    field("输入日期").Text = "2027-01-31"; click("确认输入的日期");
                    click("更新任务");
                    check(litter.ScheduleFrom == "2027-01-31" && Planner.DoneOn(litter, sunday) &&
                        Recurrence.Next(litter, new DateTime(2027, 2, 1)) == new DateTime(2027, 2, 28),
                        "从预告行调整月末起点，旧打卡不丢失，二月正确取月底");
                    control.RefreshToday(new DateTime(2027, 2, 28)); visit(control.Today); tick(); control.Flush();
                    var reopened = disk.Load();
                    var persisted = reopened.PlannerTasks.Single(t => t.Id == litter.Id);
                    check(reopened.PlannerTasks.Count == 6 && persisted.CompletedDays.Count == 2 &&
                        Recurrence.Next(persisted, new DateTime(2027, 3, 1)) == new DateTime(2027, 3, 31),
                        "重新加载后不重复创建，短月完成后仍回到 31 日");
                    const string complex = "每月最后一个周五清洗猫碗";
                    prepare(complex);
                    check(field("确认任务标题").Text == complex && store.PlannerTasks.Count == 6 &&
                        MonthUiTests.Visible<TextBlock>(view).Any(t => t.Text.Contains("暂不支持这种周期")),
                        "暂不支持的月内相对星期须提示核对，不能误设成一次性截止或直接提交");
                    click("确认任务重复"); click("每周");
                    field("确认任务标题").Text = "清洗猫碗";
                    click("确认添加");
                    var adjusted = store.PlannerTasks.Last();
                    check(adjusted.Repeat == "weekly" && adjusted.DueOn == null && adjusted.OriginalText == complex,
                        "手选替代规则后保留原句，不添加错误的截止日期");
                }
                finally { control.Exiting = true; window.Close(); }
            }
        }
    }
}
