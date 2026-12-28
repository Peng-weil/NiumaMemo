using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    internal static partial class ExperienceTests
    {
        // The visual tree is laid out without showing a window. IsVisible is
        // therefore always false; ignore explicitly collapsed branches instead.
        static IEnumerable<T> Visible<T>(DependencyObject node) where T : FrameworkElement
        {
            var element = node as UIElement;
            if (element != null && element.Visibility != Visibility.Visible) yield break;
            if (node is T) yield return (T)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
                foreach (T item in Visible<T>(VisualTreeHelper.GetChild(node, i))) yield return item;
        }

        static T Named<T>(DependencyObject view, string name) where T : FrameworkElement
        {
            T match = Visible<T>(view).FirstOrDefault(e => AutomationProperties.GetName(e) == name);
            if (match == null) throw new InvalidOperationException("未找到可见控件 " + name);
            return match;
        }

        static bool CompactCommand(Button button)
        {
            var shell = ((StackPanel)button.Parent).Parent as Border;
            var hover = button.Template.FindName("Hover", button) as Border;
            return shell != null && shell.CornerRadius == new CornerRadius(4) &&
                hover != null && hover.CornerRadius == new CornerRadius(2) &&
                button.ActualHeight >= 24 && button.ActualHeight <= 28;
        }

        static void CheckTrayPlacement(FrameworkElement root, Button command, Action<bool, string> check)
        {
            var shell = (Border)((StackPanel)command.Parent).Parent;
            var shadow = shell.Margin;
            check(CompactCommand(command), "托盘边框和悬停高亮使用小圆角，保留可点击高度");
            foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                // Exercise the real menu dimensions at negative monitor coordinates.
                var work = new Rect(-1920 / scale, -1080 / scale, 1920 / scale, 1020 / scale);
                Func<double, double, Rect> surface = delegate(double x, double y)
                {
                    var origin = CompactMenu.TrayOrigin(new Point(x, y), work, root.RenderSize, shadow);
                    return new Rect(origin.X + shadow.Left, origin.Y + shadow.Top, shell.ActualWidth, shell.ActualHeight);
                };
                double midX = work.Left + work.Width / 2, midY = work.Top + work.Height / 2;
                var bottom = surface(midX, work.Bottom + 12);
                var rightEdge = surface(work.Right - 8, work.Bottom + 15);
                var top = surface(midX, work.Top - 18);
                var right = surface(work.Right + 6, midY);
                var left = surface(work.Left - 8, midY);
                var overflow = surface(midX, midY);
                var nearTop = surface(midX, work.Top + 30);
                check(new[] { bottom, rightEdge, top, left, right, overflow, nearTop }.All(r => work.Contains(r)) &&
                    Math.Abs(bottom.Left + bottom.Width / 2 - midX) <= 1 && Math.Abs(work.Bottom - bottom.Bottom - 2) <= 1 &&
                    Math.Abs(work.Right - rightEdge.Right - 2) <= 1 && Math.Abs(top.Top - work.Top - 2) <= 1 &&
                    Math.Abs(left.Left - work.Left - 2) <= 1 && Math.Abs(work.Right - right.Right - 2) <= 1 &&
                    Math.Abs(midY - overflow.Bottom - 2) <= 1 && Math.Abs(nearTop.Top - work.Top - 32) <= 1,
                    (scale * 100) + "% 缩放时托盘对齐可见面板，兼容四边任务栏、屏幕边界和隐藏图标区");
            }
        }

        static void Audit(string root, Action<bool, string> check)
        {
            var store = new NoteStore();
            var note = new Note { Width = 344, Height = 300, Markdown = "保留正文" };
            store.Notes.Add(note);
            var controller = new Controller(Application.Current, store, new Persistence(Path.Combine(root, "audit")), null, false);
            var window = controller.GetWindow(note);
            try
            {
                var view = (FrameworkElement)window.Content;
                var viewport = new Rect(0, 0, 344, 300);
                Action layout = delegate { view.Measure(viewport.Size); view.Arrange(viewport); view.UpdateLayout(); };
                Action<string> click = delegate(string name)
                {
                    layout();
                    var button = Named<Button>(view, name);
                    if (!button.IsEnabled) throw new InvalidOperationException("不可用的按钮 " + name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                };
                var today = DateTime.Today;
                var day = today.AddYears(1);
                foreach (int width in new[] { 490, 406, 380, 344 })
                {
                    viewport.Width = width;
                    bool fits = true;
                    foreach (DateTime date in new[] { today, today.Month == 12 ? today.AddMonths(-1) : today.AddMonths(1), day })
                    {
                        window.ShowTasks(date); layout();
                        foreach (string name in new[] { "便签菜单", "收起便签", date == today ? "查看日期" : "回到今天" })
                        {
                            var b = Named<Button>(view, name);
                            Rect bounds = b.TransformToAncestor(view).TransformBounds(new Rect(b.RenderSize));
                            fits &= b.ActualWidth > 10 && viewport.Contains(bounds);
                        }
                    }
                    check(fits, "便签宽 " + width + " 时切换今天、同年及跨年日期，顶栏按钮都在框内");
                }
                window.PickProject(Project.Unclassified, true, delegate { }, null); layout();
                var picker = Visible<ProjectPicker>(view).Single();
                Named<TextBox>(picker, "搜索项目").Text = "分类"; layout();
                var rings = Visible<FrameworkElement>(picker).Where(i => AutomationProperties.GetAutomationId(i) == "UnclassifiedProjectIcon").ToList();
                check(rings.Count == 1 && rings[0].ActualWidth > 0 && rings[0].ActualWidth == rings[0].ActualHeight &&
                    Visible<TextBlock>(picker).Any(t => t.Text == "未分类"), "搜索分类能找到未分类，空心图标保持正圆");
                window.FocusComposer();
                Named<TextBox>(view, "新增任务 1").Text = "检查草稿";
                window.ShowJournalFor(Planner.JournalPage(store, day, note)); layout();
                window.OpenMenu(); layout();
                check(!Visible<Button>(view).Any(b => new[] { "移到回收站", "移除这篇日志", "重命名", "智能识别" }.Contains(AutomationProperties.GetName(b))) &&
                    !Planner.HasDayMarker(store, day) && store.Notes.Count == 1, "空白日志不显示删除、不误操作便签，不留日历标记");
                window.FocusComposer(); window.ShowJournalFor(Planner.JournalPage(store, day, note)); layout();
                window.Editor.Input.Selection.Text = "记录"; layout();
                bool added = Planner.HasDayMarker(store, day) && store.Notes.Count == 2;
                window.Editor.Input.Undo(); layout();
                bool undone = !Planner.HasDayMarker(store, day) && store.Notes.Count == 1;
                window.Editor.Input.Redo(); layout();
                check(added && undone && Planner.HasDayMarker(store, day) && store.Notes.Count == 2, "首次录入日志后撤销与重做，日历标记同步消失和恢复");
                var page = store.Notes.Single(n => n.JournalDate != null);
                window.OpenMenu(); click("移除这篇日志"); click("确认移到回收站");
                check(page.Trashed && !note.Trashed && note.View == "note" && !Planner.HasDayMarker(store, day) &&
                    note.Markdown == "保留正文" && page.Markdown.Contains("记录"), "删除这篇日志只将当日内容送到回收站，保留便签和笔记");
                window.OpenListMatch("正文"); layout();
                bool foundNote = note.View == "note";
                window.OpenListMatch("草稿"); layout();
                check(foundNote && note.View == "tasks" && Named<TextBox>(view, "新增任务 1").Text == "检查草稿",
                    "便签列表命中笔记或草稿后打开对应视图");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }

        internal static void Run(string root, Action<bool, string> check)
        {
            Audit(root, check);
            var day = new DateTime(2027, 1, 4);
            var file = new Persistence(Path.Combine(root, "experience"));
            var store = new NoteStore { Projects = Project.Samples() };
            var note = new Note { Width = 344, Height = 300, Markdown = "保留正文" };
            store.Notes.Add(note);
            var controller = new Controller(Application.Current, store, file, null, false, day);
            var window = new NoteWindow(controller, note);
            try
            {
                // This standalone test host is not in the controller's desktop window map.
                controller.Tasks.Changed += delegate { window.RefreshPlanner(); };
                var view = (FrameworkElement)window.Content;
                var viewport = new Rect(0, 0, note.Width, note.Height);
                Action layout = delegate { view.Measure(viewport.Size); view.Arrange(viewport); view.UpdateLayout(); };
                Action<string> click = delegate(string name)
                {
                    layout();
                    var button = Named<Button>(view, name);
                    if (!button.IsEnabled) throw new InvalidOperationException("不可用的按钮 " + name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    layout();
                };
                Func<int, TextBox> input = i => Named<TextBox>(view, "新增任务 " + i);
                window.ShowTasks(day); layout();
                var board = Visible<PlannerBoard>(view).Single();
                check(!board.HasTasks && !board.HasDue && !Visible<TaskRowView>(board).Any() &&
                    !Named<Button>(view, "添加任务 1").IsEnabled && Visible<TextBlock>(board).Any(t => !String.IsNullOrWhiteSpace(t.Text)),
                    "首次打开有空态，空白输入不能添加任务");

                foreach (object content in new object[] {
                    "按住图标或顶栏空白处拖动\n" + new string('长', 46),
                    new TextBlock { Text = "原文  提交附件", TextWrapping = TextWrapping.Wrap }
                })
                {
                    var tip = new ToolTip { Content = content };
                    tip.Style = (Style)Application.Current.FindResource(typeof(ToolTip));
                    tip.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
                    tip.Arrange(new Rect(tip.DesiredSize)); tip.UpdateLayout();
                    check(tip.ActualWidth > 0 && tip.ActualWidth <= 322 && tip.ActualHeight > 0 &&
                        Visible<TextBlock>(tip).Any(t => t.Text.Contains(content is string ? "拖动" : "附件")),
                        "实际提示框模板可呈现" + (content is string ? "多行文字" : "任务原文"));
                }
                var tray = controller.CreateTrayMenu();
                try
                {
                    var panel = (FrameworkElement)tray.Content;
                    panel.Measure(new Size(tray.Width, Double.PositiveInfinity));
                    panel.Arrange(new Rect(panel.DesiredSize)); panel.UpdateLayout();
                    var commands = Visible<Button>(panel).ToList();
                    CheckTrayPlacement(panel, commands.First(), check);
                    check(commands.Select(b => AutomationProperties.GetName(b)).SequenceEqual(
                        new[] { "添加任务", "笔记", "便签列表", "存档与同步", "显示便签", "退出" }) &&
                        commands.All(b => b.ActualWidth > 0 && b.ActualHeight >= 24),
                        "托盘仅保留常用操作，键盘和鼠标共用同一组菜单项");
                }
                finally { tray.Close(); }

                window.OpenMenu(); layout();
                check(CompactCommand(Named<Button>(view, "智能识别")), "便签菜单使用统一的紧凑边框和高亮");
                click("智能识别");
                var api = Named<PasswordBox>(view, "API Key");
                api.Password = ModelClientTests.DraftKey;
                check(Named<Button>(view, "测试连接").IsEnabled && !controller.Models.Configured,
                    "从主菜单打开智能识别，粘贴测试密钥立即可测");
                click("关闭智能识别设置");
                controller.Models.Save(0, ModelClient.DefaultModels[0], ModelClientTests.DraftKey);
                window.RefreshRecognition(); layout();
                check(!Named<Button>(view, "AI 识别 1").IsEnabled, "配置后空任务不会触发识别");
                input(1).Text = "给客户回函"; layout();
                var ai = Named<Button>(view, "AI 识别 1");
                check(ai.IsEnabled && Named<Button>(view, "添加任务 1").IsEnabled &&
                    viewport.Contains(ai.TransformToAncestor(view).TransformBounds(new Rect(ai.RenderSize))),
                    "最小宽度下可独立选择 AI 和直接添加");
                controller.Models.Clear(); window.RefreshRecognition(); layout();
                window.OpenMenu(); click("移到回收站");
                check(!note.Trashed && Named<Button>(view, "确认移到回收站").IsEnabled,
                    "移到回收站前需要单独确认");
                click("取消");
                check(!note.Trashed && input(1).Text == "给客户回函" && store.PlannerTasks.Count == 0,
                    "取消移到回收站后保留草稿，不误提交任务");

                Visible<TaskComposer>(view).Single().ExpandBatch(); layout(); click("设置重复 2"); click(WorkDates.RuleLabel("daily"));
                Visible<TaskComposer>(view).Single().ExpandBatch(); layout(); click("保留输入和日期，移除空白行");
                check(note.Drafts.Count == 2 && note.Drafts[0].Text == "给客户回函" && note.Drafts[1].Repeat == "daily",
                    "批量收起空行时保留已设置重复规则的空白草稿");
                click("添加全部草稿任务");
                check(store.PlannerTasks.Single().Text == "给客户回函" && note.Drafts.Single().Repeat == "daily" &&
                      input(1).Text == "" && board.PendingCount == 1,
                    "只提交有内容的任务，未填标题的重复规则留在输入框");
                input(1).Text = "整理日志"; click("添加任务 1");
                check(TaskReviewTests.ConfirmIfOpen(view), "手动指定重复后也可核对开始日期"); layout();
                var first = store.PlannerTasks[0];
                var daily = store.PlannerTasks[1];
                Func<PlannerTask, TaskRowView> row = t => Visible<TaskRowView>(board).Single(r => r.Task == t);
                var source = row(daily);
                board.TrackDrag(source, row(first).TranslatePoint(new Point(8, 3), board));
                board.DropRow(source); layout();
                check(row(daily).Group == WorkGroup.Daily && row(first).Group == WorkGroup.Undated &&
                      first.Order < daily.Order && !controller.Tasks.Move(daily.Id, first.Id, false, day) &&
                      row(daily) == source && note.Drafts.Single().Repeat == null,
                    "当日重复与无截止日期任务分组展示，跨组拖动不会改动顺序或草稿");

                Action<PlannerTask> menu = delegate(PlannerTask task)
                {
                    TaskRowView item = row(task);
                    window.TaskMenu(task, Visible<CheckBox>(item).Single());
                    layout();
                };
                menu(first);
                check(CompactCommand(Named<Button>(view, "编辑任务")), "任务菜单与托盘菜单的圆角一致");
                click("编辑任务");
                Named<TextBox>(view, "确认任务标题").Text = "回复客户邮件";
                check(first.Text == "给客户回函" && !Visible<TextBox>(row(first)).Any(), "修改标题先保留在编辑弹窗内");
                click("更新任务");
                check(store.PlannerTasks.Count == 2 && first.Text == "回复客户邮件" && row(first).Task == first,
                    "任务菜单可原位修改标题，保存仍是同一条任务");
                Visible<CheckBox>(row(daily)).Single().IsChecked = true;
                window.ShowTasks(day.AddDays(1)); layout();
                menu(daily); click("删除任务"); click("取消删除");
                check(Planner.DoneOn(daily, day) && Planner.IsPending(daily, window.SelectedDay) && board.PendingCount == 2,
                    "取消删除重复任务，昨天的完成记录和今天的待办同时保留");
                menu(daily); click("删除任务"); click("确认删除任务");
                bool removed = !store.PlannerTasks.Contains(daily) && board.PendingCount == 1;
                window.OpenMenu(); layout();
                var undo = Named<Button>(view, "撤销删除");
                bool onScreen = viewport.Contains(undo.TransformToAncestor(view).TransformBounds(new Rect(undo.RenderSize)));
                click("撤销删除");
                check(removed && onScreen && Planner.DoneOn(daily, day) && row(daily).Task == daily && board.PendingCount == 2,
                    "最小窗口的主菜单可以撤销删除，恢复重复任务及其完成记录");

                window.FilterProjects(store.Projects[0].Id); layout();
                check(!board.HasTasks && !Visible<TaskRowView>(board).Any() && input(1).IsEnabled,
                    "空项目筛选不会残留其他任务，仍可直接输入");
                Visible<TaskComposer>(view).Single().ExpandBatch(); layout(); Visible<TaskComposer>(view).Single().ExpandBatch(); layout();
                input(3).Text = "保留末项";
                var paste = new DataObject(DataFormats.UnicodeText, "确认会议室\r\n发邀请");
                input(1).RaiseEvent(new DataObjectPastingEventArgs(paste, false, DataFormats.UnicodeText)); layout();
                check(note.Drafts.Select(d => d.Text).SequenceEqual(new[] { "确认会议室", "发邀请", "保留末项" }),
                    "批量粘贴复用空白行，不挤掉后面已有的草稿");
                click("添加任务 2");
                check(board.PendingCount == 1 && input(1).Text == "确认会议室" && input(2).Text == "保留末项",
                    "单独添加批量录入中的一条，其余两条保持原顺序");
                Visible<TaskComposer>(view).Single().ExpandBatch(); layout();
                var kept = input(2);
                click("移除空行 3");
                check(note.Drafts.Count == 2 && input(2) == kept && kept.Text == "保留末项",
                    "移除单个空行不会重新创建同批其他输入框");
                window.ShowNotes(); layout();
                window.Editor.Input.SelectAll();
                click("插入提纲"); click("会议纪要");
                file.Save(store);
                Note saved = file.Load().Notes.Single();
                check(saved.Markdown.Contains("保留正文") && saved.Markdown.Contains("行动项") &&
                      saved.Drafts.Count == 2 && saved.Drafts.All(d => d.ProjectId == saved.ProjectFilter),
                    "插入会议提纲不会覆盖选区，重开仍保留原文、草稿和项目关联");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }
    }
}
