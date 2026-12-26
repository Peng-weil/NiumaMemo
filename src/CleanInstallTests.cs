using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static partial class ExperienceTests
    {
        internal static void TaskGuide(string root, Action<bool,string> check)
        {
            var disk = new Persistence(Path.Combine(root, "task-guide"));
            var store = disk.Load();
            var note = store.CreateBlank();
            // A previously launched but still unused installation also gets the guide.
            store.Welcomed = true;
            var today = DateTime.Today;
            using (var controller = new Controller(Application.Current, store, disk, null, false))
            {
                var host = controller.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)host.Content;
                    var bounds = new Rect(0, 0, Note.MinNoteWidth, Note.MinNoteHeight);
                    Action layout = delegate { view.Measure(bounds.Size); view.Arrange(bounds); view.UpdateLayout(); };
                    Func<Button[]> examples = () => Visible<Button>(view).Where(b =>
                        AutomationProperties.GetName(b).StartsWith("填入示例 ")).ToArray();
                    Action<string> click = name => {
                        layout();
                        Named<Button>(view, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    layout();
                    var input = Named<TextBox>(view, "新增任务 1");
                    var board = Visible<PlannerBoard>(view).Single();
                    foreach (string theme in new[] { "slate", "dark" })
                    {
                        note.Theme = theme; host.Render(); layout();
                        var buttons = examples();
                        check(buttons.Length == 3 && buttons.All(b => b.ActualHeight >= 26 &&
                            new Rect(board.RenderSize).Contains(b.TransformToAncestor(board).TransformBounds(new Rect(b.RenderSize)))) &&
                            Visible<ScrollViewer>(board).All(s => s.ScrollableHeight < 1),
                            "最小窗口的三条示例完整可见，无需滚动 " + theme);
                    }
                    controller.Changed(); controller.Flush();
                    check(!File.ReadAllText(disk.FilePath).Contains("明天提交周报") && input.Text == "" &&
                        !store.PlannerTasks.Any() && !store.Projects.Any(), "首次展示不会把示例写进便签或任务");
                    host.ShowTasks(today.AddDays(-1)); layout();
                    check(!examples().Any(), "查看历史日期不出现新手引导");
                    host.ShowTasks(today); layout();
                    click("填入示例 明天提交周报");
                    check(!examples().Any() && input.Text == "明天提交周报" && input.SelectedText == "提交周报" && input.CanUndo &&
                        Named<Button>(view, "调整识别日期 1").IsEnabled && !store.PlannerTasks.Any(),
                        "点击示例只填入可撤销的草稿，沿用离线日期预览");
                    input.Undo(); layout();
                    check(input.Text == "" && examples().Length == 3, "撤销填入后可换一条示例");
                    input.Text = "保留这个草稿"; layout();
                    host.OpenMenu(); click("任务示例");
                    check(!examples().Any() && input.Text == "保留这个草稿" &&
                        Visible<TextBlock>(view).Any(t => t.Text.Contains("仅供查看")), "已有输入时从菜单只读查看，不覆盖草稿");
                    click("关闭任务示例"); input.Clear(); layout();
                    note.Drafts.Single().Repeat = "daily"; host.Render(); layout();
                    check(!examples().Any(), "空白草稿已有重复设置时不填入示例");
                    note.Drafts.Single().Repeat = null; host.Render(); layout();
                    click("填入示例 下月中旬交初稿");
                    input.SelectedText = "交终稿"; click("添加任务 1");
                    var task = store.PlannerTasks.Single();
                    check(task.Text == "交终稿" && task.DueDate == new DateTime(today.Year, today.Month, 15).AddMonths(1) &&
                        WorkDates.Group(task, today) == WorkGroup.Later && !examples().Any(),
                        "编辑示例后仅提交修改结果，下月中旬按下月十五日进入长期任务");
                    check(Visible<TextBlock>(view).Any(t => t.Text.Contains("勾右侧方框完成")),
                        "首次成功添加后提示怎么编辑和完成任务");
                    controller.Tasks.Remove(task); layout(); controller.Flush();
                    check(!examples().Any() && disk.Load().TaskGuideDismissed, "第一条任务删除后引导仍保持关闭");
                }
                finally { controller.Exiting = true; host.Close(); }
            }
        }

        internal static void CleanInstall(string root, Action<bool,string> check)
        {
            var folder = Path.Combine(root, "首次运行 with spaces");
            var disk = new Persistence(folder);
            var store = disk.Load();
            var first = store.CreateBlank();
            var controller = new Controller(Application.Current, store, disk, null, false);
            var host = controller.GetWindow(first);
            try
            {
                var view = (FrameworkElement)host.Content;
                Action layout = delegate {
                    var bounds = new Rect(0, 0, Note.MinNoteWidth, Note.MinNoteHeight);
                    view.Measure(bounds.Size); view.Arrange(bounds); view.UpdateLayout();
                };
                Action<string> click = name => {
                    layout();
                    var button = Named<Button>(view, name);
                    if (!button.IsEnabled) throw new InvalidOperationException(name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                };
                layout();
                check(first.Title == "便签 1" && first.View == "tasks" && store.Notes.Count == 1 &&
                    !store.Projects.Any() && !store.PlannerTasks.Any() && !first.Markdown.Any() &&
                    String.IsNullOrEmpty(first.RichText) && first.Drafts.Single().Text == "" &&
                    !controller.Models.Configured && !controller.AutomaticRecognition &&
                    !Visible<ProjectBar>(view).Any() && !Visible<TaskRowView>(view).Any() &&
                    !Named<Button>(view, "添加任务 1").IsEnabled,
                    "全新目录只出现一张空白便签，没有预设项目、待办、草稿正文或模型配置");
                var input = Named<TextBox>(view, "新增任务 1");
                click("跳过任务示例"); controller.Flush();
                check(disk.Load().TaskGuideDismissed && input.Text == "" && !store.PlannerTasks.Any() &&
                    Visible<TextBlock>(view).Any(t => t.Text == "暂无待办"), "跳过示例会记住选择，保留原来的空白界面");
                host.OpenMenu(); click("任务示例"); click("填入示例 整理会议纪要");
                check(input.Text == "整理会议纪要" && !store.PlannerTasks.Any() && !controller.Models.Configured,
                    "跳过后可以从菜单重新试填，不用设置 API");
                input.Text = "重命名时保留这条草稿";
                host.Rename(); layout();
                Named<TextBox>(view, "便签名称").Text = "演练便签"; click("保存便签名称");
                check(first.Title == "演练便签" && input.Text == "重命名时保留这条草稿" &&
                    first.Drafts.Single().Text == input.Text && store.PlannerTasks.Count == 0,
                    "重命名只更改便签名称，不替换、清空或提交已有任务草稿");
                input.Text = "儿童节之前，准备彩旗";
                click("添加任务 1");
                var task = store.PlannerTasks.Single();
                check(task.NoteId == first.Id && task.ProjectId == null && task.Text == "准备彩旗" &&
                    task.DateLabel == "儿童节前" && task.DueDate >= DateTime.Today && task.DueDate.Value.Month == 5 &&
                    task.DueDate.Value.Day == 31 && !Visible<ProjectBar>(view).Any(),
                    "未设置项目或 API 也能从输入框添加任务，自动获得未来节日日期和角标");
                click("设置项目 1"); click("新建项目");
                Named<TextBox>(view, "项目名称").Text = "发布演练"; click("创建并选择");
                string project = store.Projects.Single().Id;
                input.Text = "核对样稿"; click("添加任务 1");
                check(Visible<ProjectBar>(view).Any() && store.PlannerTasks.Last().ProjectId == project &&
                    task.ProjectId == null, "由空白便签创建第一个项目，显示项目栏且不改变原有任务归属");
                click("筛选：发布演练");
                check(Visible<PlannerBoard>(view).Single().PendingCount == 1 && first.ProjectFilter == project,
                    "新项目能立即筛选，未分类任务仍在原便签");
                click("筛选与管理项目  Ctrl+P"); click("编辑项目 发布演练"); click("删除项目"); click("确认删除");
                host.FocusComposer(); layout();
                check(store.Projects.Count == 0 && first.ProjectFilter == null &&
                    store.PlannerTasks.All(t => t.ProjectId == null) && !Visible<ProjectBar>(view).Any() &&
                    Visible<PlannerBoard>(view).Single().PendingCount == 2,
                    "移除最后一个项目后自动回到全部待办、隐藏空项目栏，保留所有任务");
                controller.Flush();
                var saved = disk.Load();
                check(!saved.Projects.Any() && saved.PlannerTasks.Count == 2 && saved.Notes.Count == 1 &&
                    saved.Notes.Single().Drafts.Single().Text == "" && !File.Exists(Path.Combine(folder, "model.dpapi")),
                    "中文及带空格目录保存重开后项目仍为空，无额外密钥文件");
            }
            finally { controller.Exiting = true; host.Close(); controller.Dispose(); }

            string deep = Path.Combine(root, "模型设置 测试");
            while (deep.Length < 220) deep = Path.Combine(deep, "local");
            var client = new ModelClient(deep);
            client.Save(0, "example", "local-demo-123");
            client.Save(0, "example-v2", "");
            var readBack = new ModelClient(deep);
            check(readBack.Configured && readBack.Model == "example-v2" && Directory.GetFiles(deep).Length == 1,
                "超过 220 字符的中英文目录可首次保存和替换模拟模型配置，重开可读且无临时文件");

            string[] cases = { "{}", "[]", "{\"Version\":10}", "{\"Version\":10,\"Notes\":null}",
                "{\"Version\":10,\"Notes\":[],\"Projects\":[]}", "{\"Version\":10,\"Notes\":[],\"PlannerTasks\":[]}" };
            for (int i = 0; i < cases.Length; ++i)
            {
                string area = Path.Combine(root, "incomplete-" + i);
                var damaged = new Persistence(area);
                Directory.CreateDirectory(area);
                File.WriteAllText(damaged.FilePath, cases[i]);
                bool rejected = false;
                try { damaged.Load(); } catch (IOException) { rejected = true; }
                if (!rejected || File.ReadAllText(damaged.FilePath) != cases[i])
                    throw new Exception("不完整主文件被误判为空库 " + i);
                File.Copy(disk.FilePath, damaged.BackupPath);
                var recovered = damaged.Load();
                if (!damaged.Recovered || recovered.PlannerTasks.Count != 2 ||
                    File.ReadAllText(Directory.GetFiles(area, "notes.unreadable-*.json").Single()) != cases[i])
                    throw new Exception("备份恢复或保留原始文件失败 " + i);
                damaged.Save(recovered);
                if (!File.ReadAllBytes(damaged.BackupPath).SequenceEqual(File.ReadAllBytes(disk.FilePath)))
                    throw new Exception("有效备份已被覆盖 " + i);
            }
            check(true, "六种结构不完整的主文件均保留原文，有备份则恢复，无备份则停止写入");
            var empty = new Persistence(Path.Combine(root, "empty-but-valid"));
            empty.Save(new NoteStore());
            check(empty.Load().Notes.Count == 0 && !empty.Recovered, "合法的空集合不会被误判为损坏");
            DateTime day = new DateTime(2026, 12, 26);
            check(new[] { "上一个儿童节的照片", "上个国庆记录", "上次中秋整理的资料" }.All(t => {
                var prepared = TaskRecognition.Prepare(new TaskDraft { Text = t }, day, null);
                return prepared.Text == t && prepared.DueOn == null;
            }), "在普通任务中回顾过去的节日不自动添加明年截止日，保留原文");
            DateTime result;
            check(!Planner.TryDate("明天", DateTime.MaxValue, out result) &&
                !Planner.TryDate("后天", DateTime.MaxValue.AddDays(-1), out result) &&
                Planner.TryDate("明天", DateTime.MaxValue.AddDays(-1), out result) && result == DateTime.MaxValue.Date,
                "超出日历可表示范围的相对日期会安全返回");
            var previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                foreach (var locale in new[] { "zh-CN", "en-US", "de-DE", "th-TH", "ar-SA", "fa-IR" })
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(locale);
                    var sample = new PlannerTask { CreatedOn = Planner.DateKey(day), DueOn = "2027-01-02" };
                    check(new Note().Created == Planner.DateKey(DateTime.Today) &&
                        Planner.DueLabel(sample, day) == "2027.01.02 截止" &&
                        WorkDates.Caption(sample.DueDate.Value, day) == "2027.1.2",
                        "创建日期和跨年截止日按公历保存显示 " + locale);
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = previous; }
        }
    }
}
