using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LightNote
{
    internal static class JumpTests
    {
        static IEnumerable<T> Visible<T>(DependencyObject node) where T : FrameworkElement
        {
            var ui = node as UIElement;
            if (ui != null && ui.Visibility != Visibility.Visible) yield break;
            if (node is T) yield return (T)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
                foreach (var child in Visible<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
        }

        internal static void Run(string root, Action<bool, string> check)
        {
            const string jump = "定位最早到期的任务";
            var day = new DateTime(2027, 6, 11);
            var store = new NoteStore { Projects = Project.Samples() };
            var note = new Note { Width = 344, Height = 380, ProjectFilter = store.Projects[0].Id };
            store.Notes.Add(note);
            Func<string, string, PlannerTask> add = delegate(string text, string due)
            {
                var task = new PlannerTask { NoteId = note.Id, Text = text, CreatedOn = "2027-05-01", DueOn = due,
                    ProjectId = note.ProjectFilter, Order = store.PlannerTasks.Count };
                store.PlannerTasks.Add(task);
                return task;
            };
            // Keep the earliest deadline below the fold, with undated tasks after it.
            for (int i = 0; i < 15; ++i) add("待办事项 " + i, null).Repeat = i < 13 ? "daily" : null;
            add("其他项目", "2027-06-01").ProjectId = store.Projects[1].Id;
            add("尚未开始", "2027-06-02").ScheduleFrom = "2027-06-15";
            Planner.Complete(add("已完成", "2027-06-03"), true, day);
            var file = new Persistence(Path.Combine(root, "jump-tests"));
            var controller = new Controller(Application.Current, store, file, null, false, day);
            var window = new NoteWindow(controller, note);
            try
            {
                var view = (FrameworkElement)window.Content;
                Action layout = delegate {
                    var size = new Size(window.Width, window.Height);
                    view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout();
                };
                Func<string, Button> button = name => Visible<Button>(view).Single(b => AutomationProperties.GetName(b) == name);
                Action<string> click = delegate(string name) {
                    button(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                };
                window.ShowTasks(day); layout();
                var board = Visible<PlannerBoard>(view).Single();
                var scroll = Visible<ScrollViewer>(board).First();
                var count = Visible<TextBlock>(view).Single(t => AutomationProperties.GetAutomationId(t) == "PendingCount");
                check(!board.HasDue && count.Text == "待办 15" && count.ToolTip == null && count.Cursor != Cursors.Hand &&
                    !Visible<Button>(view).Any(b => AutomationProperties.GetName(b) == jump),
                    "无有效截止日时只显示静态待办计数，排除其他项目、尚未开始及已完成的任务");

                var month = add("月度计划", "2027-06-30"); month.MonthOnly = month.Tentative = true;
                var exact = add("具体日期", "2027-06-30");
                var later = add("稍后提交", "2027-06-15");
                var overdue = add("上周材料", "2027-06-08");
                window.RefreshPlanner(); window.SetSaveStatus(false, false); window.Notice("已删除任务", true); layout();
                var link = button(jump);
                var saving = Visible<TextBlock>(view).Single(t => t.Text == "保存中…");
                check(!link.Focusable && board.LateCount == 1 && Visible<TextBlock>(link).Any(t => t.Text == "最早 6.8") &&
                    link.TranslatePoint(new Point(link.ActualWidth, 0), view).X <= saving.TranslatePoint(new Point(), view).X,
                    "最窄便签显示最早截止日期，不遮挡保存状态或抢走输入焦点");
                Func<TaskRowView> highlighted = () => Visible<TaskRowView>(board).Single(r =>
                    Visible<Border>(r).Any(b => AutomationProperties.GetAutomationId(b) == "EarliestDeadlineHighlight"));
                click("展开或收起近期截止");
                bool folded = !Visible<TaskRowView>(board).Any(r => r.Task == overdue);
                click(jump);
                var row = highlighted();
                double y = row.TranslatePoint(new Point(), scroll).Y;
                check(folded && row.Task == overdue && scroll.VerticalOffset > 0 && y >= -1 &&
                      y + row.ActualHeight <= scroll.ActualHeight + 1 && Visible<TextBlock>(link).Any(t => t.Text == "已定位"),
                    "定位自动展开分组，滚动并高亮逾期最早的一行，给出可见反馈");
                double offset = scroll.VerticalOffset;
                click(jump);
                check(highlighted() == row && Math.Abs(scroll.VerticalOffset - offset) <= 1 &&
                      button("撤销上次完成或删除").IsEnabled && Visible<TextBlock>(view).Any(t => t.Text == "已删除任务"),
                    "已在视野内时可再次定位，不重复滚动、不覆盖撤销提示");

                Planner.Complete(overdue, true, day); Planner.Complete(later, true, day);
                window.RefreshPlanner(); layout();
                bool cleared = !board.ShowingJump;
                click(jump);
                check(cleared && highlighted().Task == exact, "旧目标完成后清除高亮，同月月末优先定位精确日期");
                Planner.Complete(exact, true, day); window.RefreshPlanner(); layout();
                bool onlyMonth = Visible<TextBlock>(link).Any(t => t.Text == "最早 6月");
                click(jump);
                check(onlyMonth && highlighted().Task == month && !link.ToolTip.ToString().Contains("6.30"),
                    "仅指定月份时，入口和提示都不虚构具体日");
                Planner.Complete(month, true, day); window.RefreshPlanner(); layout();
                check(!board.ShowingJump && !board.HasDue && count.Visibility == Visibility.Visible,
                    "最后一条有截止日期的任务完成后恢复静态计数");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }
    }
}
