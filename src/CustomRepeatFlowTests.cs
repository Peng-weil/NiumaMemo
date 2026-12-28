using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static class CustomRepeatFlowTests
    {
        internal static void Run(string root, Action<bool, string> check)
        {
            var sunday = new DateTime(2026, 12, 27);
            var monday = sunday.AddDays(1);
            var friday = monday.AddDays(4);
            var store = new NoteStore();
            var note = store.CreateBlank();
            var disk = new Persistence(Path.Combine(root, "custom-repeat"));
            using (var controller = new Controller(Application.Current, store, disk, null, false, sunday))
            {
                var window = controller.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)window.Content;
                    var size = new Size(314, 300);
                    Action layout = () => { view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout(); };
                    Action<DateTime> visit = d => { window.ShowTasks(d); layout(); };
                    Func<string, TextBox> field = name => MonthUiTests.Named<TextBox>(view, name);
                    Func<string, Button> button = name => MonthUiTests.Named<Button>(view, name);
                    Action<string> click = name => {
                        var target = button(name);
                        if (!target.IsEnabled) throw new InvalidOperationException(name);
                        target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    Action<string> prepare = text => { field("新增任务 1").Text = text; layout(); click("添加任务 1"); };
                    Action<string> complete = text => {
                        MonthUiTests.Named<CheckBox>(view, "完成：" + text).IsChecked = true; layout();
                    };
                    Action edit = () => { click("确认任务重复"); click("自定义重复"); };
                    Func<string, bool> selected = name => AutomationProperties.GetItemStatus(button(name)) == "已选";
                    Func<string, bool> preview = date => MonthUiTests.Visible<TextBlock>(MonthUiTests.Visible<RepeatEditor>(view).Single())
                        .Any(t => t.Text == date);
                    visit(sunday);
                    const string source = "新建猫咪日常项目，明天开始，每隔两周换一次猫砂。";
                    prepare(source);
                    check(field("确认任务标题").Text == "换一次猫砂" && !store.Projects.Any(),
                        "双周换砂的动作与项目分离，确认前不写入项目");
                    edit();
                    check(field("重复间隔").Text == "2" && selected("按周重复") && selected("星期一") &&
                        preview("2026.12.28") && preview("2027.1.11") && preview("2027.1.25"),
                        "确认页识别隔周起点，预告跨年连续三次相隔 14 天");
                    click("按月重复"); click("增加间隔"); click("取消自定义重复");
                    click("确认添加");
                    var litter = store.PlannerTasks.Single();
                    check(litter.Repeat == "weekly:2" && litter.ScheduleFrom == "2026-12-28" && litter.OriginalText == source &&
                        litter.ProjectId == store.Projects.Single().Id && !Planner.IsPending(litter, sunday),
                        "取消修改保留双周周期、开始日、项目与原文");

                    const string wash = "每周一、周五洗猫碗";
                    prepare(wash);
                    check(field("确认任务标题").Text == "洗猫碗", "每周多选的任务标题不含星期或分隔符");
                    edit();
                    var save = button("应用重复设置");
                    check(selected("星期一") && selected("星期五") && !selected("星期日") && field("重复间隔").Text == "1" &&
                        preview("2026.12.28") && preview("2027.1.1") && preview("2027.1.4") &&
                        save.TranslatePoint(new Point(0, save.ActualHeight), view).Y <= size.Height,
                        "窄窗展示多选星期和三次执行日，操作按钮在窗口内");
                    click("星期一"); click("星期五");
                    check(!save.IsEnabled && !preview("2027.1.1"), "周规则不能保存空星期组合");
                    click("星期五"); click("星期一");
                    foreach (var invalid in new[] { "", "0", "-1", "1000", "1.5", "A" })
                    {
                        field("重复间隔").Text = invalid; layout();
                        check(!save.IsEnabled, "非法间隔不能保存 [" + invalid + "]");
                    }
                    field("重复间隔").Text = "1"; layout();
                    click("增加间隔"); click("按月重复"); click("按周重复");
                    check(selected("星期一") && selected("星期五") && preview("2027.1.11") && !preview("2027.1.4"),
                        "切换周期保留已选星期，间隔两周时跳过中间一周");
                    click("减少间隔"); click("应用重复设置");
                    check(store.PlannerTasks.Count == 1 && field("确认任务标题").Text == "洗猫碗",
                        "应用周期只回到确认页，不会提前创建第二条任务");
                    click("确认添加");
                    var bowl = store.PlannerTasks.Last();
                    check(bowl.Repeat == "weekly:1:15" && bowl.DueOn == null && bowl.OriginalText == wash &&
                        bowl.ProjectId == litter.ProjectId && store.PlannerTasks.Count == 2, "周一和周五共用一条任务");
                    controller.RefreshToday(monday); visit(monday); complete(litter.Text); complete(bowl.Text);
                    check(Recurrence.Next(litter, monday) == monday.AddDays(14) && Recurrence.Next(bowl, monday) == friday &&
                        !Planner.IsPending(litter, monday.AddDays(7)), "同日勾选不同周期，两条任务保持各自的下一次日期");
                    controller.RefreshToday(friday); visit(friday); complete(bowl.Text);
                    check(bowl.CompletedDays.Count == 2 && Recurrence.Next(bowl, friday) == monday.AddDays(7),
                        "周五可再次勾选，周一的完成记录保留");
                    visit(friday.AddDays(1));
                    click("编辑重复安排：洗猫碗"); click("编辑任务"); click("确认任务重复"); click("自定义重复"); click("增加间隔");
                    check(preview("2027.1.11") && preview("2027.1.15") && !preview("2027.1.4"),
                        "已有任务编辑时沿用原起点，预览从当前查看日开始");
                    click("应用重复设置"); click("更新任务");
                    check(bowl.Repeat == "weekly:2:15" && bowl.CompletedDays.Count == 2 &&
                        Recurrence.Next(bowl, friday) == monday.AddDays(14), "改为隔周后保留原有打卡，实际日程和预览一致");

                    controller.RefreshToday(sunday); visit(sunday);
                    field("新增任务 1").Text = "检查存粮"; layout();
                    click("设置重复 1"); click("自定义重复"); click("按天重复");
                    field("重复间隔").Text = "3"; layout(); click("应用重复设置");
                    click("添加任务 1"); edit();
                    check(field("重复间隔").Text == "3" && selected("按天重复") && preview("2026.12.30"),
                        "输入框手动设置的天数带入确认页");
                    click("按年重复"); click("应用重复设置"); click("确认添加");
                    controller.Flush();
                    var saved = disk.Load().PlannerTasks;
                    check(saved.Count == 3 && saved.Single(t => t.Id == bowl.Id).Repeat == "weekly:2:15" &&
                        saved.Single(t => t.Id == bowl.Id).CompletedDays.Count == 2 &&
                        saved.Single(t => t.Id == litter.Id).Repeat == "weekly:2" &&
                        saved.Single(t => t.Text == "检查存粮").Repeat == "yearly:3",
                        "重开后只保存最后确认的周期，任务和打卡没有重复");

                    const string rolling = "每隔两周换猫砂";
                    prepare(rolling);
                    check(selected("按原计划"), "未指定起算方式时沿用固定周期");
                    click("按完成日"); edit();
                    check(selected("按完成日") && !preview("2027.1.10"),
                        "按完成日只提供条件预览，不预排固定的未来三次日期");
                    click("按原计划"); click("取消自定义重复");
                    check(selected("按完成日") && field("确认任务标题").Text == "换猫砂",
                        "关闭自定义面板不会丢失确认页的起算方式和标题");
                    click("确认添加");
                    var rollingTask = store.PlannerTasks.Last();
                    Func<TaskRowView> rollingRow = () => MonthUiTests.Visible<TaskRowView>(view).Single(r => r.Task == rollingTask);
                    var late = sunday.AddDays(2);
                    controller.RefreshToday(late);
                    visit(late);
                    check(rollingTask.Repeat == "after:weekly:2" && rollingRow().Group == WorkGroup.Daily &&
                        MonthUiTests.Visible<TextBlock>(rollingRow()).Any(t => t.Text.Trim() == "已顺延2天") &&
                        MonthUiTests.Named<CheckBox>(view, "完成：换猫砂").ToolTip.ToString().Contains("2027.1.12"),
                        "晚两天仍可勾选同一条待办，在勾选前能预知新的下次日期");
                    click("修改重复安排：换猫砂"); click("确认任务重复"); click("自定义重复");
                    check(selected("按完成日") && preview("若 12.29 完成，下次为 2027.1.12"),
                        "已有循环的编辑预览按顺延后的日期模拟");
                    click("应用重复设置"); click("更新任务");
                    complete("换猫砂");
                    check(rollingTask.CompletedDays.Single() == "2026-12-29" && !Planner.IsPending(rollingTask, late) &&
                        MonthUiTests.Visible<TextBlock>(view).Any(t => t.Text.Contains("下次 2027.1.12")),
                        "实际勾选日决定下一次，提示与预计日期相同");
                    click("撤销上次完成或删除");
                    check(rollingRow().Group == WorkGroup.Daily && Recurrence.Due(rollingTask, late) == sunday,
                        "撤销勾选恢复原计划日及超期状态");
                    complete("换猫砂");
                    visit(late.AddDays(1));
                    check(rollingRow().Group == WorkGroup.Upcoming &&
                        button("查看下次重复 2027-01-12：换猫砂").IsEnabled, "次日预告正确跳过原定的 1 月 10 日");
                    click("编辑重复安排：换猫砂"); click("编辑任务"); click("按原计划"); click("更新任务");
                    check(button("查看下次重复 2027-01-10：换猫砂").IsEnabled && Planner.DoneOn(rollingTask, late),
                        "切回原计划保持首次起点，实际完成记录仍可查看");
                    click("编辑重复安排：换猫砂"); click("编辑任务"); click("按完成日"); click("更新任务");
                    click("查看下次重复 2027-01-12：换猫砂");
                    check(window.SelectedDay == late.AddDays(14) && rollingRow().Group == WorkGroup.Daily,
                        "再次切换为按完成日可直接跳到实际勾选日后的第 14 天");
                    controller.Flush();
                    var recovered = disk.Load().PlannerTasks.Single(t => t.Id == rollingTask.Id);
                    check(recovered.Repeat == "after:weekly:2" && recovered.OriginalText == rolling &&
                        recovered.CompletedDays.Single() == "2026-12-29" && Recurrence.Next(recovered, late) == late.AddDays(14),
                        "本地重新加载只保留一次实际打卡，并继续从完成日期计算");
                }
                finally { controller.Exiting = true; window.Close(); }
            }
        }
    }
}
