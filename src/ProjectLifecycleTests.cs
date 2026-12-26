using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    internal static class ProjectLifecycleTests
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
            var day = new DateTime(2027, 3, 1);
            var store = new NoteStore();
            var note = store.CreateBlank();
            var other = store.CreateBlank();
            var controller = new Controller(Application.Current, store, null, null, false, day);
            var tasks = controller.Tasks;
            var project = tasks.CreateProject("草拟", 0);
            var remaining = tasks.CreateProject("发布", 1);
            var oldId = project.Id;
            ProjectOrder.Move(note, store, remaining.Id, oldId);
            note.ProjectFilter = remaining.Id;
            other.ProjectFilter = oldId;
            var blank = new TaskDraft { Text = " ", ProjectChosen = true, ProjectId = oldId,
                OverrideForProject = "草拟", DueOn = "2027-03-08" };
            var written = new TaskDraft { Text = "保留正文", ProjectId = oldId, Repeat = "weekdays" };
            note.Drafts = new List<TaskDraft> { blank };
            other.Drafts = new List<TaskDraft> { written };
            var row = tasks.Add(new[] { written }, day, other.Id).Single();
            var before = ArchiveJson.Copy(store);
            var host = controller.GetWindow(note);
            var second = controller.GetWindow(other);
            try
            {
                var view = (FrameworkElement)host.Content;
                Action layout = delegate
                {
                    var size = new Size(host.Width, host.Height);
                    view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout();
                };
                Action<string> click = delegate(string name)
                {
                    var picker = Visible<ProjectPicker>(view).Single();
                    Visible<Button>(picker).Single(b => AutomationProperties.GetName(b) == name)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    layout();
                };
                string chosen = null;
                host.PickProject(null, false, id => chosen = id, null);
                layout();
                click("编辑项目 草拟");
                tasks.EditProject(project, "校对", 2);
                click("保存");
                check(project.Name == "校对" && project.Color == 2 && row.ProjectId == oldId &&
                    Visible<TextBlock>(view).Any(t => t.Text == "项目已变更，请重选"),
                    "另一个窗口已改名时，旧编辑框不能覆盖最新项目");
                click("编辑项目 校对"); click("删除项目");
                tasks.EditProject(project, "复核", 3);
                click("确认删除");
                check(Project.Find(store, oldId) == project && project.Name == "复核",
                    "二次确认期间项目发生变化，不执行过期删除");
                tasks.RemoveProject(project);
                var replacement = tasks.CreateProject("复核", 2);
                click("复核");
                check(chosen == null && row.ProjectId == null && other.ProjectFilter == null &&
                    written.Text == "保留正文" && written.Repeat == "weekdays" && written.ProjectId == null && written.ProjectChosen,
                    "删除后同名重建，旧列表不能误选新项目，已有任务和草稿完整保留为未分类");
                check(blank.ProjectId == null && !blank.ProjectChosen && blank.OverrideForProject == null && blank.DueOn == "2027-03-08" &&
                    note.ProjectFilter == remaining.Id && note.ProjectOrder.SequenceEqual(new[] { remaining.Id }) &&
                    !ProjectOrder.Move(note, store, oldId, remaining.Id),
                    "删除项目释放空白行选择，保留日期，清理排序并忽略过期拖动");
                click("复核");
                check(chosen == replacement.Id, "项目列表刷新后可主动选择同名新项目");
                var input = Visible<TextBox>(view).Single(t => AutomationProperties.GetName(t) == "新增任务 1");
                input.Text = "核对清单";
                check(blank.ProjectId == remaining.Id && !blank.ProjectChosen && written.ProjectId == null,
                    "空白行随后输入时跟随当前筛选，其他便签已写草稿不改归属");
                var candidate = new Project { Name = "排版", Color = 4 };
                var pendingPicker = new ProjectPicker(controller, Palette.Get(note.Theme), candidate.Id, false,
                    day, id => chosen = id, delegate { }, note.Id, pending: candidate);
                var bounds = new Size(286, 330);
                pendingPicker.Measure(bounds); pendingPicker.Arrange(new Rect(bounds)); pendingPicker.UpdateLayout();
                var choices = Visible<Button>(pendingPicker).ToList();
                var first = choices.First(x => x.Tag != null);
                check(AutomationProperties.GetName(first) == "排版，待创建，已选" &&
                    !choices.Any(x => AutomationProperties.GetName(x) == "编辑项目 排版" ||
                        AutomationProperties.GetName(x) == "未分类，已选"),
                    "输入框项目选择器首先显示选中的待创建项目，不会选中未分类或开放编辑入口");
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(chosen == candidate.Id && Project.Find(store, candidate.Id) == null,
                    "选择待创建项目只返回临时标识，提交前不写入项目库");
                chosen = null;
                var live = tasks.CreateProject(candidate.Name, candidate.Color);
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                pendingPicker.Measure(bounds); pendingPicker.Arrange(new Rect(bounds)); pendingPicker.UpdateLayout();
                check(chosen == null && Visible<Button>(pendingPicker).Any(b => live.Id.Equals(b.Tag)) &&
                    !Visible<Button>(pendingPicker).Any(b => candidate.Id.Equals(b.Tag)),
                    "其他便签先建成同名项目时，旧选择器不返回过期临时标识，请用户重选最新项目");
            }
            finally { controller.Exiting = true; host.Close(); second.Close(); controller.Dispose(); }

            var imported = ArchiveContents.Capture(store).Materialize(before);
            var restored = imported.Notes.Single(n => n.Id == note.Id);
            check(restored.ProjectOrder.SequenceEqual(new[] { remaining.Id }) && restored.GroupByProject &&
                imported.PlannerTasks.Single().ProjectId == null && imported.Notes.Single(n => n.Id == other.Id).ProjectFilter == null,
                "恢复存档清理已删除项目的本机筛选和排序，保留分组偏好");
            before.Projects.RemoveAll(p => p.Id == oldId);
            before.Normalize();
            check(!before.Notes.Single(n => n.Id == note.Id).Drafts.Single().ProjectChosen &&
                before.Notes.Single(n => n.Id == other.Id).Drafts.Single().ProjectChosen &&
                before.Notes.All(n => n.Drafts.All(d => d.ProjectId == null)) && before.PlannerTasks.Single().ProjectId == null,
                "从旧数据修复失效引用时，区分空白行与已有内容的草稿");
            var service = new TaskService(before);
            var invalid = new[] {
                new Project { Id = remaining.Id, Name = "冲突" },
                new Project { Id = Project.Unclassified, Name = "占位" },
                new Project { Id = null, Name = "无标识" },
                new Project { Name = " 发布 " }
            };
            int rejected = 0;
            foreach (var p in invalid)
            {
                try
                {
                    service.Add(new[] { new TaskDraft { Text = "检查", ProjectId = p.Id } }, day, note.Id, new[] { p });
                }
                catch (ArgumentException) { ++rejected; }
            }
            check(rejected == invalid.Length && before.Projects.Count == 1 && before.PlannerTasks.Count == 1,
                "创建项目并添加任务时校验项目标识和名称，冲突不会留下半条任务或重复项目");
        }
    }
}
