using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LightNote
{
    internal static class ProjectOrderTests
    {
        static IEnumerable<T> Visible<T>(DependencyObject node) where T : FrameworkElement
        {
            var ui = node as UIElement;
            if (ui != null && ui.Visibility != Visibility.Visible) yield break;
            if (node is T) yield return (T)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
                foreach (var child in Visible<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
        }

        internal static void Run(Action<bool, string> check)
        {
            var day = new DateTime(2027, 4, 6);
            var store = new NoteStore { Projects = Project.Samples() };
            var note = store.CreateBlank();
            var other = store.CreateBlank();
            var a = store.Projects[0]; var b = store.Projects[1];
            a.Name = "需求分析与详细设计"; b.Name = "交付前测试与验收";
            note.Width = Note.MinNoteWidth; note.Height = Note.MinNoteHeight;
            Func<Project, string, PlannerTask> add = delegate(Project project, string due)
            {
                var task = new PlannerTask { NoteId = note.Id, Text = "事项 " + store.PlannerTasks.Count,
                    CreatedOn = Planner.DateKey(day), DueOn = due, ProjectId = project == null ? null : project.Id,
                    Order = store.PlannerTasks.Count };
                store.PlannerTasks.Add(task);
                return task;
            };
            var late = add(a, "2027-04-28"); var early = add(a, "2027-04-08");
            var first = add(b, null); var second = add(b, null); var free = add(null, null);
            var controller = new Controller(Application.Current, store, null, null, false, day);
            var window = controller.GetWindow(note);
            try
            {
                var view = (FrameworkElement)window.Content;
                Action layout = delegate {
                    var size = new Size(window.Width, window.Height);
                    view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout();
                };
                Action<string> click = delegate(string name) {
                    Visible<Button>(view).Single(x => AutomationProperties.GetName(x) == name)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                };
                window.ShowTasks(day); layout();
                var board = Visible<PlannerBoard>(view).Single();
                Func<IEnumerable<PlannerTask>> tasks = () => Visible<TaskRowView>(board)
                    .Where(r => r.Group != WorkGroup.Finished).Select(r => r.Task);
                check(!note.GroupByProject && tasks().SequenceEqual(new[] { early, late, first, second, free }) &&
                    Visible<TextBlock>(board).Any(t => t.Text == "未设截止日期") &&
                    !Visible<TextBlock>(board).Any(t => t.Text == "今日待办" || t.Text == "当日待办"),
                    "全部视图先显示有期限的任务，未设截止日期单独分组，无重复任务时隐藏当日待办");
                var bar = Visible<ProjectBar>(view).Single();
                var left = Visible<Button>(bar).Single(x => a.Id.Equals(x.Tag));
                var right = Visible<Button>(bar).Single(x => b.Id.Equals(x.Tag));
                var center = left.TranslatePoint(new Point(left.ActualWidth / 2, 12), bar);
                const string date = "全部任务按日期排序", project = "全部任务按项目排序";
                Func<string, Button> mode = name => Visible<Button>(bar).Single(x => AutomationProperties.GetName(x) == name);
                var viewport = Visible<ScrollViewer>(bar).Single();
                var rightEdge = right.TranslatePoint(new Point(right.ActualWidth, 12), viewport).X;
                check(bar.DropTarget(right, center) == left && bar.DropTarget(left, center) == null &&
                    bar.DropTarget(right, new Point(center.X, bar.ActualHeight + 20)) == null &&
                    rightEdge <= viewport.ActualWidth && AutomationProperties.GetItemStatus(mode(date)) == "已选" &&
                    mode(project).TranslatePoint(new Point(mode(project).ActualWidth, 12), bar).X <= bar.ActualWidth + 1,
                    "最窄视图也能在两个长项目名间拖动，原地及移出项目栏无效");
                var start = right.TranslatePoint(new Point(7, 11), bar);
                bar.BeginPress(right, start); bar.Track(center); layout();
                var floating = Visible<Border>(bar).Single(x => AutomationProperties.GetAutomationId(x) == "ProjectDragPreview");
                check(floating.Opacity < 1 && !floating.IsHitTestVisible && right.Opacity < 1 &&
                    Math.Abs(floating.TranslatePoint(new Point(7, 11), bar).X - center.X) <= 1 &&
                    Visible<TextBlock>(floating).Single().Text == b.Name &&
                    Visible<Border>(bar).Any(x => x.Width == 2 && x.Height == 18), "拖动时整枚项目标签半透明跟随抓取点，并提示插入位置");
                bar.CancelPress(); layout();
                check(floating.Visibility == Visibility.Collapsed && right.Opacity == 1 && note.ProjectOrder == null &&
                    !Visible<Border>(bar).Any(x => x.Width == 2 && x.Height == 18), "取消项目拖动后清除浮动标签和插入线，项目顺序不变");
                var archive = ArchiveJson.Copy(ArchiveContents.Capture(store));
                window.MoveProject(b.Id, a.Id); layout();
                check(board.PendingCount == 5 && tasks().SequenceEqual(new[] { first, second, early, late, free }) &&
                    Visible<Button>(bar).First(x => x.Tag != null).Tag.Equals(b.Id) &&
                    AutomationProperties.GetItemStatus(mode(project)) == "已选",
                    "拖动项目同时调整顶部顺序与待办分组，项目内按时间排列，未分类置底");
                var copy = ArchiveJson.Copy(store).Notes.Single(n => n.Id == note.Id);
                check(copy.GroupByProject && copy.ProjectOrder[0] == b.Id && ProjectOrder.Ordered(other, store)[0] == a &&
                    !other.GroupByProject && ArchiveJson.Same(archive, ArchiveContents.Capture(store)),
                    "顺序及分组随本机便签保存，不改变其他便签或共享存档");
                click("展开或收起项目 " + a.Name);
                bool collapsed = !tasks().Contains(early);
                board.JumpToDue(); layout();
                check(collapsed && board.ShowingJump && tasks().Contains(early) && board.EarliestLabel == "最早 4.8",
                    "项目分组中定位最早到期任务会展开对应项目");
                board.Step(Visible<TaskRowView>(board).Single(r => r.Task == first), 1); layout();
                check(tasks().Take(2).SequenceEqual(new[] { second, first }), "项目分组中保留同类任务的手动排序");
                controller.Tasks.Complete(early, true, day); layout();
                check(!tasks().Contains(early) && !board.ShowingJump && board.PendingCount == 4 &&
                    board.EarliestLabel == "最早 4.28", "完成任务后移入已完成，更新项目数及最早截止");
                controller.Tasks.Complete(early, false, day); layout();
                window.FilterProjects(a.Id); layout();
                check(tasks().SequenceEqual(new[] { early, late }) &&
                    Visible<Button>(board).Any(x => AutomationProperties.GetName(x) == "展开或收起近期截止"),
                    "单项目筛选保留时间分组");
                window.FilterProjects(null); layout();
                check(ProjectOrder.Grouped(note, store) && tasks().First() == second, "返回全部时记住分组与排序");
                const string menu = "筛选与管理项目  Ctrl+P";
                click(date);
                check(!note.GroupByProject && tasks().SequenceEqual(new[] { early, late, second, first, free }) && note.ProjectOrder[0] == b.Id &&
                    AutomationProperties.GetItemStatus(mode(date)) == "已选",
                    "拖动项目后在顶部一键切回日期分组，保留顶部自定义顺序");
                click(project); click("筛选：" + a.Name); click(date);
                check(!note.GroupByProject && note.ProjectFilter == null && tasks().Count() == 5 &&
                    note.ProjectOrder[0] == b.Id, "在单项目筛选下点击按日期即可回到全部任务，不丢失自定义项目顺序");
                click(menu); click("按项目分组");
                check(note.GroupByProject && tasks().Last() == free, "可从筛选面板直接选择按项目分组");
                window.MoveProject(b.Id, a.Id); layout();
                check(tasks().First() == early && tasks().Last() == free && !ProjectOrder.Move(note, store, b.Id, "missing"),
                    "支持向右拖动并忽略无效位置");
                copy.ProjectOrder = new List<string> { "missing", b.Id, b.Id };
                check(ProjectOrder.Ordered(copy, store).SequenceEqual(new[] { b, a }.Concat(store.Projects.Skip(2))),
                    "忽略失效及重复项目，新项目自动追加");
                var middle = add(a, "2027-04-20");
                window.ShowTasks(day); layout();
                check(tasks().Where(t => t.DueDate.HasValue).SequenceEqual(new[] { early, middle, late }),
                    "项目内先录入较晚截止的任务，仍按到期日排列");
                click(menu); click("按日期分组");
                board.Step(Visible<TaskRowView>(board).Single(r => r.Task == late), -1); layout();
                check(note.ManualDeadlineOrder && !other.ManualDeadlineOrder &&
                    tasks().Where(t => t.DueDate.HasValue).SequenceEqual(new[] { early, late, middle }),
                    "跨日期手动调整以当前所见顺序为准，只改变当前便签");
                click(date);
                check(!note.ManualDeadlineOrder && tasks().Where(t => t.DueDate.HasValue).SequenceEqual(new[] { early, middle, late }),
                    "重新选择按时间，恢复自动日期顺序");
                late.Stages = new List<PlanStage> { new PlanStage { Text = "校对", DueOn = "2027-04-07" },
                    new PlanStage { Text = "提交", DueOn = late.DueOn } };
                window.ShowTasks(day); layout();
                check(tasks().First(t => t.DueDate.HasValue) == late && board.EarliestLabel == "最早 4.7",
                    "按时间排序与页脚最早任务采用同一个阶段日期");
                controller.Tasks.SetStageDone(late, late.Stages[0], true, day); layout();
                check(tasks().Where(t => t.DueDate.HasValue).SequenceEqual(new[] { early, middle, late }),
                    "完成阶段后按下一次实际到期日更新位置");
                var between = add(b, "2027-04-22");
                window.Height = 580;
                window.FilterProjects(a.Id); layout();
                Func<PlannerTask, TaskRowView> row = item => Visible<TaskRowView>(board).Single(r => r.Task == item);
                var sameGap = row(middle).TranslatePoint(new Point(8, row(middle).ActualHeight - 2), board);
                var before = store.PlannerTasks.Select(t => t.Order).ToList();
                board.TrackDrag(row(late), sameGap); board.DropRow(row(late)); layout();
                check(!note.ManualDeadlineOrder && store.PlannerTasks.Select(t => t.Order).SequenceEqual(before),
                    "仅看一个项目时把任务拖回原位，不改变其他项目或切换手动排序");
                var beforeMiddle = row(middle).TranslatePoint(new Point(8, 2), board);
                board.TrackDrag(row(late), beforeMiddle); board.DropRow(row(late)); layout();
                check(note.ManualDeadlineOrder && tasks().SequenceEqual(new[] { early, late, middle }),
                    "同一筛选下实际拖到上一条之前可以正常调整顺序");
                click(menu); click("按项目分组");
                check(!note.ManualDeadlineOrder && tasks().Where(t => t.ProjectId == a.Id).SequenceEqual(new[] { early, middle, late }) &&
                    tasks().Contains(between), "重新选择按项目恢复组内日期排序，同时保留其他项目");
                var month = add(a, "2027-04-30"); month.MonthOnly = true; month.Tentative = true;
                window.ShowTasks(day); layout();
                check(tasks().Where(t => t.ProjectId == a.Id).SequenceEqual(new[] { early, middle, late, month }),
                    "项目内混合本月和明确日期时不被近期分组打断");
                board.Step(row(middle), -1); layout();
                check(note.ManualDeadlineOrder && tasks().First(t => t.ProjectId == a.Id) == middle,
                    "按项目排列时可跨原先的近期、长期边界调整有日期的任务");
                click(date);
                check(!note.ManualDeadlineOrder && board.EarliestLabel == "最早 4.8",
                    "恢复时间分组后仍定位真正最早的截止日期");

                var routine = add(b, null); routine.Repeat = "daily";
                window.FilterProjects(b.Id); layout();
                check(tasks().SequenceEqual(new[] { routine, between, second, first }) && board.PendingCount == 4 &&
                    row(routine).Group == WorkGroup.Daily && row(first).Group == WorkGroup.Undated &&
                    board.EarliestLabel == "最早 4.22" && board.LateCount == 0,
                    "单个项目分开当日重复和无截止任务，总待办包含两组，最早日期只看截止任务");
                controller.Tasks.SetDeadline(first, day.AddDays(1)); layout();
                check(row(first).Group == WorkGroup.Soon && board.EarliestLabel == "最早 4.7" && tasks().Count() == 4,
                    "补设日期立即进入近期截止，不重复显示");
                controller.Tasks.SetDeadline(first, null); layout();
                check(row(first).Group == WorkGroup.Undated && board.EarliestLabel == "最早 4.22" &&
                    tasks().Count(t => t == first) == 1, "清除日期移回未设截止日期，恢复最早到期项");
                window.ShowTasks(day.AddDays(1)); layout();
                check(row(first).Group == WorkGroup.Undated && row(routine).Group == WorkGroup.Daily &&
                    !Visible<Button>(row(first)).Any(btn => (btn.Content as string) == "顺延"),
                    "无截止的普通任务跨天保留，无顺延或逾期提示");
                click(menu); click("按项目分组");
                check(tasks().Where(t => t.ProjectId == b.Id).SequenceEqual(new[] { routine, between, second, first }) &&
                    Visible<Button>(row(first)).Any(btn => (btn.Content as string) == "无截止"),
                    "按项目排列时无截止任务保留在所属项目末尾，显示可点的无截止标记");
                controller.Tasks.Complete(first, true, day.AddDays(1)); layout();
                check(!tasks().Contains(first) && controller.Tasks.UndoCompletion(note.Id) &&
                    tasks().Count(t => t == first) == 1 && row(first).Group == WorkGroup.Undated,
                    "无截止任务完成再撤销后仍只显示一次，保留所属组");
                click(date);
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                viewport.RaiseEvent(wheel); layout();
                check(wheel.Handled && viewport.HorizontalOffset > 0 && !note.GroupByProject && note.ProjectFilter == null &&
                    mode(date).IsEnabled && mode(project).IsEnabled && mode(menu).IsEnabled,
                    "狭窄窗口滚轮可横向浏览其他项目，不改变筛选，排序与管理按钮始终可用");
                viewport.ScrollToLeftEnd(); layout();
                var last = store.Projects.Last();
                click(menu); click(last.Name + "，未完成 0 项"); layout();
                var selected = Visible<Button>(bar).Single(x => last.Id.Equals(x.Tag));
                check(note.ProjectFilter == last.Id && selected.TranslatePoint(new Point(selected.ActualWidth, 12), viewport).X <= viewport.ActualWidth + 1,
                    "通过项目管理选择视野外的项目，顶部自动滚动至该项目");
                click(date);
                check(note.ProjectFilter == null && !note.GroupByProject && board.PendingCount > 0,
                    "空项目筛选也可一键回到全部任务按日期排列");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }
    }
}
