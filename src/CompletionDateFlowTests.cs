using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LightNote
{
    internal static class CompletionDateFlowTests
    {
        internal static void Run(string root, Action<bool,string> check)
        {
            var day = new DateTime(2026, 12, 27);
            var yesterday = day.AddDays(-1);
            var store = new NoteStore();
            var note = store.CreateBlank();
            var disk = new Persistence(Path.Combine(root, "completion-date-flow"));
            using (var controller = new Controller(Application.Current, store, disk, null, false, day))
            {
                var window = controller.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)window.Content;
                    var size = new Size(314, 300);
                    Action layout = () => { view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout(); };
                    Action<DateTime> visit = d => { window.ShowTasks(d); layout(); };
                    Func<string, TextBox> field = name => MonthUiTests.Named<TextBox>(view, name);
                    Action<string> click = name => {
                        var button = MonthUiTests.Named<Button>(view, name);
                        if (!button.IsEnabled) throw new InvalidOperationException(name);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    Action<PlannerTask> menu = task => {
                        window.TaskMenu(task, delegate {}, delegate {}, field("新增任务 1")); layout();
                    };
                    var service = controller.Tasks;
                    visit(day);
                    field("新增任务 1").Text = "后天开始，每隔两周换一次猫砂，按完成日算";
                    layout(); click("添加任务 1"); click("确认添加");
                    var litter = store.PlannerTasks.Single();
                    click("编辑重复安排：换一次猫砂"); click("选择完成日期");
                    check(field("输入日期").Text == "2026-12-27" && litter.CompletedDays == null,
                        "从下次重复打开实际完成日，不预填未来日期，不提前写入");
                    click("今天 · 2026-12-27");
                    check(Planner.DoneOn(litter, day) && Recurrence.Next(litter, day) == day.AddDays(14) &&
                        service.CompletionMessage.Contains("2027.1.10"), "提前两天完成，实际日加十四天，提示与排期一致");
                    menu(litter); click("修改完成日期"); click("昨天 · 2026-12-26");
                    check(litter.CompletedDays.Single() == "2026-12-26" && litter.CompletedFor["2026-12-26"] == "2026-12-29" &&
                        Recurrence.Next(litter, day) == yesterday.AddDays(14) && window.SelectedDay == day &&
                        MonthUiTests.Visible<TaskRowView>(view).Single().Group == WorkGroup.Upcoming,
                        "勾选后改成昨天，保留原计划，列表原地刷新为下次重复");
                    click("撤销上次完成或删除");
                    check(Planner.DoneOn(litter, day) && !Planner.DoneOn(litter, yesterday) &&
                        Recurrence.Next(litter, day) == day.AddDays(14), "撤销修改日期只恢复原来的打卡");
                    menu(litter); click("修改完成日期"); field("输入日期").Text = "12.26"; click("确认输入的日期");
                    menu(litter); click("修改上次完成日期");
                    check(field("输入日期").Text == "2026-12-26", "可从当前任务直接修改上次完成日期");
                    click("前天 · 2026-12-25");
                    check(litter.CompletedDays.Single() == "2026-12-25" && Recurrence.Next(litter, day) == day.AddDays(12),
                        "再次改期重算下次，不新增一条任务");
                    menu(litter); click("选择完成日期");
                    check(!MonthUiTests.Named<Button>(view, "前天 · 2026-12-25").IsEnabled &&
                        !service.CompleteOn(CompletionDate.For(litter, day, day), day.AddDays(1)),
                        "同一天不可重复记，不能把未来日期记为已完成");
                    click("关闭日期选择");
                    controller.Flush();
                    var reopened = disk.Load().PlannerTasks.Single();
                    check(Recurrence.Next(reopened, day) == day.AddDays(12) && reopened.CompletedFor.Count == 1,
                        "重启仍按补记的实际日计算");

                    var fixedTask = service.Add(new[] { new TaskDraft { Text = "定期清洗", Repeat = "weekly:2",
                        ScheduleFrom = "2026-12-29" } }, day, note.Id).Single();
                    visit(day.AddDays(2));
                    MonthUiTests.Named<CheckBox>(view, "完成：定期清洗").IsChecked = true; layout();
                    check(fixedTask.CompletedDays == null && field("输入日期").Text == "2026-12-27",
                        "浏览未来时勾选先询问实际完成日期");
                    click("今天 · 2026-12-27");
                    check(!Planner.IsPending(fixedTask, day.AddDays(2)) && Recurrence.Next(fixedTask, day) == day.AddDays(16),
                        "固定排期提前完成只关闭本期，保留下一次原计划日期");
                    click("撤销上次完成或删除");
                    check(Planner.IsPending(fixedTask, day.AddDays(2)) && fixedTask.CompletedFor == null,
                        "撤销提前完成后，原计划日重新可勾选");
                    visit(day);
                    var daily = service.Add(new[] { new TaskDraft { Text = "加猫粮", Repeat = "daily" } },
                        day.AddDays(-3), note.Id).Single();
                    menu(daily); click("选择完成日期"); click("昨天 · 2026-12-26");
                    check(Planner.DoneOn(daily, yesterday) && Planner.IsPending(daily, day) && daily.CompletedFor == null,
                        "每日任务补记昨天不占用今天的待办");
                    MonthUiTests.Named<CheckBox>(view, "完成：加猫粮").IsChecked = true; layout();
                    check(Planner.DoneOn(daily, day) && daily.CompletedDays.Count == 2,
                        "普通勾选仍一键完成，不覆盖补记");
                    var once = service.Add(new[] { new TaskDraft { Text = "登记" } }, day, note.Id).Single();
                    menu(once); click("选择完成日期"); click("昨天 · 2026-12-26");
                    check(once.CompletedOn == "2026-12-26" && once.Done && !Planner.IsPending(once, day),
                        "一次性任务也能补记实际日期");
                    visit(yesterday); menu(once); click("修改完成日期"); click("今天 · 2026-12-27");
                    check(once.CompletedOn == "2026-12-27" && service.UndoCompletion(note.Id) &&
                        once.CompletedOn == "2026-12-26", "在历史日期修改一次性任务后可撤销");
                }
                finally { controller.Exiting = true; window.Close(); }
            }
            VerifyHistory(check, day);
        }

        static void VerifyHistory(Action<bool,string> check, DateTime day)
        {
            var store = new NoteStore();
            var note = store.CreateBlank();
            var service = new TaskService(store);
            var task = service.Add(new[] { new TaskDraft { Text = "定期换砂", Repeat = "after:weekly" } },
                day, note.Id).Single();
            var today = day.AddDays(8);
            service.Complete(task, true, day.AddDays(1));
            var choice = CompletionDate.For(task, today, today);
            check(choice.Error(day) != null && service.CompleteOn(choice, today.AddDays(-1)) &&
                !service.CompleteOn(choice, today), "不能越过上一次打卡，也不能重复提交已保存的选项");
            var before = ArchiveJson.Copy(task);
            var edit = CompletionDate.For(task, day.AddDays(1), today);
            check(edit.Error(today) != null && service.CompleteOn(edit, day.AddDays(2)) &&
                service.UndoCompletion(note.Id) && ArchiveJson.Same(before, task),
                "修正较早记录不能跨过后一次完成，撤销后存档内容及顺序不变");
            service.SetRepeat(task, "weekly", today, day);
            check(!Planner.IsPending(task, day.AddDays(7)) && Planner.DoneOn(task, day.AddDays(7)) &&
                Recurrence.Next(task, day.AddDays(7)) == day.AddDays(14),
                "切回固定计划后，实际日与计划日相遇也不会同时出现在待办和已完成中");
            service.SetRepeat(task, "monthly", today, day);
            check(task.CompletedFor == null && task.CompletedDays.Count == 2, "更改频率保留历史，不继承其他规则的原定日");

            var fresh = service.Add(new[] { new TaskDraft { Text = "补水", Repeat = "daily" } }, today, note.Id).Single();
            service.Complete(fresh, true, today);
            check(service.CompleteOn(CompletionDate.For(fresh, today, today), today.AddDays(-1)) &&
                Planner.IsPending(fresh, today) && fresh.CompletedFor == null && Planner.DoneOn(fresh, today.AddDays(-1)),
                "刚添加的每日任务误勾今天也能改为昨天，今天仍待完成");
            var late = service.Add(new[] { new TaskDraft { Text = "换砂", Repeat = "after:weekly:2" } }, day, note.Id).Single();
            service.Complete(late, true, day.AddDays(2));
            var snapshot = ArchiveJson.Copy(late);
            check(service.CompleteOn(CompletionDate.For(late, day.AddDays(2), today), day.AddDays(1)) &&
                late.CompletedFor[Planner.DateKey(day.AddDays(1))] == Planner.DateKey(day) &&
                Recurrence.Next(late, today) == day.AddDays(15) && service.UndoCompletion(note.Id) &&
                ArchiveJson.Same(snapshot, late), "逾期后误勾，改成真实完成日仍对应原始期次，可原样撤销");
        }
    }
}
