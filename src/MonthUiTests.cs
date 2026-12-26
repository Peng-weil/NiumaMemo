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
    internal static class MonthUiTests
    {
        // A detached window has IsVisible == false even for rendered children.
        internal static IEnumerable<T> Visible<T>(DependencyObject root) where T : FrameworkElement
        {
            var element = root as UIElement;
            if (element != null && element.Visibility != Visibility.Visible) yield break;
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (T child in Visible<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        internal static T Named<T>(DependencyObject root, string name) where T : FrameworkElement
        {
            var item = Visible<T>(root).FirstOrDefault(e => AutomationProperties.GetName(e) == name);
            if (item == null) throw new InvalidOperationException("未找到可见控件 " + name);
            return item;
        }

        static bool NoMetricRow(DependencyObject root)
        {
            return !Visible<TextBlock>(root).Any(t => t.Text.TrimStart().StartsWith("指标") ||
                t.Text.Contains("一版 · 中文核心期刊"));
        }

        internal static void Run(string root, Action<bool, string> check)
        {
            const string original = "里程碑7（明年六月份）前，更新展区布置示意图";
            const string title = "更新展区布置示意图";
            const string month = "2027年6月";
            var day = new DateTime(2026, 12, 25);
            var store = new NoteStore();
            var note = new Note { Width = 344, Height = 460, View = "tasks" };
            store.Notes.Add(note);
            var file = new Persistence(Path.Combine(root, "month-ui"));
            var controller = new Controller(Application.Current, store, file, null, false, day);
            var window = new NoteWindow(controller, note);
            try
            {
                controller.Tasks.Changed += delegate { window.RefreshPlanner(); };
                var view = (FrameworkElement)window.Content;
                Action layout = delegate {
                    var size = new Size(window.Width, window.Height);
                    view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout();
                };
                Action<string> click = delegate(string name) {
                    layout();
                    var button = Named<Button>(view, name);
                    if (!button.IsEnabled) throw new InvalidOperationException("不可用的按钮 " + name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    if (name == "添加任务 1") TaskReviewTests.ConfirmIfOpen(view);
                };
                window.ShowTasks(day); layout();
                var composer = Visible<TaskComposer>(view).Single();
                Named<TextBox>(composer, "新增任务 1").Text = original; layout();
                var suggestion = Named<Button>(composer, "调整识别日期 1");
                check(note.Drafts.Single().Text == original && store.PlannerTasks.Count == 0 &&
                    Visible<TextBlock>(suggestion).Any(t => t.Text.TrimEnd().EndsWith(month)) &&
                    Visible<TextBlock>(composer).Any(t => t.Text == "里程碑7"),
                    "输入明年六月份时预览年份、月份和里程碑编号，保留完整草稿");

                click("添加任务 1");
                var task = store.PlannerTasks.Single();
                var row = Visible<TaskRowView>(view).Single(r => r.Task == task);
                check(task.Text == title && task.OriginalText == original && task.MonthOnly && task.Tentative &&
                    task.DueOn == "2027-06-30" && task.DateLabel == "里程碑7" &&
                    Visible<TextBlock>(row).Any(t => t.Text == "里程碑7"),
                    "提交后任务正文和里程碑角标各自显示，按计划月份登记并保留原文");
                foreach (int width in new[] { 344, 582 })
                {
                    window.Width = width; layout();
                    var label = Visible<TextBlock>(row).Single(t => AutomationProperties.GetAutomationId(t) == "TaskTitle");
                    var host = Visible<FrameworkElement>(row).Single(e => AutomationProperties.GetAutomationId(e) == "TaskDate");
                    // Measure the rendered caption, including button template padding and borders.
                    var date = Visible<TextBlock>(host).Single(t => t.Text.TrimEnd().EndsWith(month));
                    Point a = label.TranslatePoint(new Point(), view), b = date.TranslatePoint(new Point(), view);
                    check(label.Text == title && label.ActualWidth > 0 && date.ActualWidth > 0 &&
                        b.X >= a.X + label.ActualWidth - 1 && date.Text == month,
                        width + " 宽下月份显示在任务正文右侧，不重复展示日期字段名");
                }

                window.TaskMenu(task, row.BeginEdit, delegate { }, Visible<CheckBox>(row).Single());
                click("查看原文");
                var source = Named<TextBox>(view, "任务原文");
                source.SelectAll();
                check(source.IsReadOnly && source.SelectedText == original &&
                    ApplicationCommands.Copy.CanExecute(null, source) && task.Text == title,
                    "任务菜单内可选中并复制完整只读原文，不改正文、不触碰系统剪贴板");
                click("关闭菜单");
                check(!Visible<TextBox>(view).Any(t => AutomationProperties.GetName(t) == "任务原文") &&
                    Visible<TaskRowView>(view).Single() == row, "关闭原文后仍为原任务行");

                Named<TextBox>(composer, "新增任务 1").Text = "六月中旬，尽量更新一版中文核心期刊目录"; layout();
                bool cleanPreview = NoMetricRow(composer);
                click("添加任务 1");
                var article = store.PlannerTasks.Last();
                var articleRow = Visible<TaskRowView>(view).Single(r => r.Task == article);
                check(cleanPreview && NoMetricRow(articleRow) &&
                    Visible<TextBlock>(articleRow).Any(t => t.Text.Contains("一版中文核心")),
                    "六月中旬的中文核心任务在预览和列表均不重复显示指标行，正文保留数量与要求");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }
    }
}
