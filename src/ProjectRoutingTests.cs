using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static class ProjectRoutingTests
    {
        static readonly DateTime Day = new DateTime(2026, 12, 26);
        const string Request = "新建一个印刷项目，尽量年前完成校对（试样K7）";

        // Use the same picker, plus button, text changes and paste handler as
        // the live window. In particular, no synthetic "clean draft" shortcut.
        sealed class Desk : IDisposable
        {
            internal readonly Controller Control;
            internal readonly NoteWindow Window;
            internal readonly Note Note;
            internal readonly NoteStore Store;
            internal readonly FrameworkElement View;
            internal Desk(Persistence disk)
            {
                Store = disk.Load();
                Note = Store.Notes.Count == 0 ? Store.CreateBlank() : Store.Notes.Single();
                Note.Width = 344; Note.Height = 450;
                Control = new Controller(Application.Current, Store, disk, null, false, Day);
                Window = Control.GetWindow(Note); View = (FrameworkElement)Window.Content;
                Window.ShowTasks(Day); Layout();
            }
            internal void Layout()
            {
                var size = new Size(Window.Width, Window.Height);
                View.Measure(size); View.Arrange(new Rect(size)); View.UpdateLayout();
            }
            internal TextBox Input(int line = 1) { return MonthUiTests.Named<TextBox>(View, "新增任务 " + line); }
            internal Button Button(string name) { return MonthUiTests.Named<Button>(View, name); }
            internal void Click(string name, bool confirm = true)
            {
                Layout();
                var b = Button(name);
                if (!b.IsEnabled) throw new InvalidOperationException("按钮不可用 " + name);
                b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Layout();
                if (confirm && name == "添加任务 1" && TaskReviewTests.ConfirmIfOpen(View)) Layout();
            }
            internal void Pick(string name) { Click("设置项目 1"); Click(name); }
            internal void Write(string text) { Input().Text = text; Layout(); }
            internal bool Shows(string name, int n = 1)
            { return MonthUiTests.Visible<TextBlock>(Button("设置项目 " + n)).Any(t => t.Text == name); }
            internal void Paste(string value)
            {
                var data = new DataObject(DataFormats.UnicodeText, value);
                Input().RaiseEvent(new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText)); Layout();
            }
            internal bool Visible(PlannerTask task)
            { return MonthUiTests.Visible<TaskRowView>(View).Any(r => r.Task == task); }
            public void Dispose()
            { Control.Exiting = true; Window.Close(); Control.Dispose(); }
        }

        internal static void Run(string root, Action<bool,string> check)
        {
            string dir = Path.Combine(root, "project-routing");
            using (var d = new Desk(new Persistence(Path.Combine(dir, "task-header"))))
            {
                const string named = "新建一个印刷任务，尽量年前完成校对（试样K7）";
                d.Write(named);
                d.Click("添加任务 1", false);
                check(MonthUiTests.Named<TextBox>(d.View, "确认任务标题").Text == "完成校对" &&
                    !d.Store.Projects.Any() && !d.Store.PlannerTasks.Any(), "未知项目也能提取正文，不自动写入");
                d.Click("确认任务项目"); d.Click("印刷，待创建"); d.Click("确认添加");
                var project = d.Store.Projects.Single();
                var first = d.Store.PlannerTasks.Single();
                check(first.ProjectId == project.Id && first.OriginalText == named && first.Text == "完成校对" &&
                    first.Tentative && first.DueOn == "2027-02-05" && d.Visible(first) &&
                    MemoTag.Read(first).Select(t => t.Text).SequenceEqual(new[] { "春节前", "试样K7" }),
                    "任务前缀不混入标题，年前识别春节，保留完整输入和两个标签");
                d.Write("创建一条印刷待办：尽量年底前核对终稿（试样K8）"); d.Click("添加任务 1");
                var next = d.Store.PlannerTasks.Last();
                check(next.ProjectId == project.Id && next.Text == "核对终稿" && next.DueOn == "2026-12-31" &&
                    next.Tentative && MemoTag.Read(next).Select(t => t.Text).SequenceEqual(new[] { "年底", "试样K8" }) &&
                    d.Store.Projects.Count == 1, "同名待办复用项目，年底按公历计算");
                d.Write("新建一个装订任务，明天交样"); d.Pick("印刷，已选"); d.Click("添加任务 1");
                d.Write("新建一个任务，明天复核"); d.Click("添加任务 1");
                check(d.Store.PlannerTasks.Skip(2).Select(t => t.Text).SequenceEqual(new[] { "交样", "复核" }) &&
                    d.Store.PlannerTasks.Skip(2).All(t => t.ProjectId == project.Id && t.DueOn == "2026-12-27") &&
                    d.Store.Projects.Count == 1, "提交前可手动改选项目，无名称的任务沿用当前项目");
            }
            var disk = new Persistence(Path.Combine(dir, "desk"));
            using (var d = new Desk(disk))
            {
                d.Pick("未分类，已选");
                d.Write("新建一个印刷项目，尽量");
                check(d.Shows("印刷") && d.Store.Projects.Count == 0 && d.Store.PlannerTasks.Count == 0 &&
                    MonthUiTests.Visible<TextBlock>(d.View).Any(t => t.Text == "新建「印刷」"),
                    "零项目时点过未分类，半句也能预览项目，不自动写入");
                d.Pick("印刷，待创建，已选");
                d.Write(Request);
                check(d.Shows("印刷") && !d.Store.Projects.Any(), "点击待创建选项不提前创建项目");
                d.Click("添加任务 1");
                var print = d.Store.Projects.Single();
                var first = d.Store.PlannerTasks.Single();
                check(first.ProjectId == print.Id && first.OriginalText == Request && first.Text == "完成校对" &&
                    first.DueOn == "2027-02-05" && MemoTag.Read(first).Count == 2 && d.Visible(first) &&
                    d.Input().Text == "" && !d.Button("添加任务 1").IsEnabled,
                    "项目、日期、标签和原句一次写入，任务立即显示，空行不会重复提交");
                var pack = d.Control.Tasks.CreateProject("包装", 1);
                d.Pick("包装"); d.Write(Request);
                check(d.Shows("印刷"), "手选具体项目后再写项目指令，预览跟随文字");
                d.Pick("包装");
                check(d.Shows("包装") && d.Input().Text == Request, "写完再手选项目保留整句，立即切换目标");
                d.Click("按文字选择项目 1");
                d.Click("添加任务 1");
                check(d.Store.Projects.Count == 2 && d.Store.PlannerTasks.Last().ProjectId == print.Id,
                    "一键恢复按文字归类，同名项目不重复新建");
                d.Write("新建装订项目，明天复核版式"); d.Pick("包装");
                d.Input().AppendText("和用纸"); d.Layout(); d.Control.Flush();
                check(d.Shows("包装") && d.Store.Projects.Count == 2, "修改任务后半句不撤销手选项目");
                check(pack.Id == disk.Load().Notes.Single().Drafts.Single().ProjectId, "手选覆盖随草稿持久化");
            }
            using (var d = new Desk(disk))
            {
                var pack = d.Store.Projects.Single(p => p.Name == "包装");
                var print = d.Store.Projects.Single(p => p.Name == "印刷");
                check(d.Shows("包装"), "重开后草稿的最终项目与保存前相同");
                d.Click("添加任务 1");
                var last = d.Store.PlannerTasks.Last();
                check(last.ProjectId == pack.Id && last.Text == "复核版式和用纸" && last.DueOn == "2026-12-27" &&
                    d.Visible(last) && d.Store.Projects.Count == 2 && d.Note.ProjectFilter == pack.Id,
                    "手选后不会创建原指令中的空项目，切换到实际项目");
                d.Write("新建装订项目，归档"); d.Pick("未分类"); d.Click("添加任务 1");
                check(d.Store.PlannerTasks.Last().ProjectId == null && d.Store.Projects.Count == 2 &&
                    d.Visible(d.Store.PlannerTasks.Last()), "写完指令可以改选未分类且不留下空项目");

                d.Window.FilterProjects(print.Id); d.Write("旧草稿");
                d.Window.FilterProjects(pack.Id); d.Layout(); d.Click("添加任务 1");
                var saved = d.Store.PlannerTasks.Last();
                check(saved.ProjectId == print.Id && d.Note.ProjectFilter == pack.Id && d.Shows("包装"),
                    "浏览其他项目不会搬走已输入的草稿，下一条仍按当前筛选");
                d.Click("查看刚保存的任务");
                check(d.Visible(saved) && d.Note.ProjectFilter == print.Id, "筛选外的草稿可直接查看，不用猜保存位置");
                d.Write("新建封面项目，核图"); d.Pick("未分类");
                d.Write("新建校样项目，核图");
                check(d.Shows("校样"), "改写目标名称后不会继承针对旧指令的手选覆盖");
                d.Write(""); d.Write("清空后重新输入"); d.Click("添加任务 1");
                check(d.Store.PlannerTasks.Last().ProjectId == print.Id, "清空整条后不遗留上一条指令或强制未分类");
                d.Control.Tasks.CreateProject("排版项目", 2);
                d.Write("排版：交稿"); d.Pick("包装"); d.Input().AppendText("并签收"); d.Layout();
                check(d.Shows("包装") && d.Note.Drafts.Single().OverrideForProject == "排版项目",
                    "使用项目简称后手选其他项目，继续输入保留最后的选择");
                d.Write(""); d.Control.Tasks.RemoveProject(d.Store.Projects.Single(p => p.Name == "排版项目"));
                int count = d.Store.PlannerTasks.Count;
                d.Paste("展架：复核布局\n新建展架项目，明天收货\n在展架项目下添加任务：盘点\n新建展架项目，安装\n包装：记录尺寸");
                check(d.Shows("展架", 1) && d.Shows("展架", 3) && d.Shows("包装", 5) &&
                    d.Store.Projects.Count == 2, "多行可前后引用同一个待创建项目，预览不提前写入");
                d.Click("添加任务 1");
                check(d.Store.PlannerTasks.Count == count && d.Note.Drafts.Count == 5, "依赖其他行新项目时单行提交不会存到错误的分类");
                d.Click("添加全部草稿任务");
                var batch = d.Store.PlannerTasks.Skip(count).ToArray();
                var stand = d.Store.Projects.Single(p => p.Name == "展架");
                check(batch.Length == 5 && batch.Take(4).All(t => t.ProjectId == stand.Id) && batch.Last().ProjectId == pack.Id &&
                    batch[0].Text == "复核布局" && batch[1].Text == "收货" && batch[2].Text == "盘点" &&
                    d.Note.ProjectFilter == null && batch.All(d.Visible), "批量提交只创建一次项目，跨项目结果在全部中可见");
                d.Paste("新建打样项目，提交\n在不存在项目下添加任务：退回");
                d.Click("添加全部草稿任务");
                check(d.Store.PlannerTasks.Count == count + 5 && d.Store.Projects.Count == 3 && d.Note.Drafts.Count == 2,
                    "一行归属无效时不部分写入项目或任务，所有草稿保留");
            }

            SharedDraft(dir, check);
        }

        static void SharedDraft(string dir, Action<bool,string> check)
        {
            var a = new Persistence(Path.Combine(dir, "a"));
            var b = new Persistence(Path.Combine(dir, "b"));
            using (var desk = new Desk(a)) { desk.Write(Request); desk.Control.Flush(); }
            string path = Path.Combine(dir, "shared.niuma");
            var archive = new ArchiveExchange(a, a.Load());
            archive.Create(path, "");
            b.Save(ArchiveJson.Copy(archive.Result));
            foreach (var disk in new[] { a, b })
                using (var desk = new Desk(disk)) desk.Click("添加任务 1");
            foreach (var disk in new[] { a, b, a })
                new ArchiveExchange(disk, disk.Load()).Sync(path, ArchiveFile.Read(path), "", delegate {
                    throw new InvalidOperationException("同一建项目草稿不应产生冲突");
                }, prompt => true);
            check(new[] { a, b }.All(d => {
                var store = d.Load();
                return store.Projects.Count == 1 && store.PlannerTasks.Count == 1 &&
                    store.PlannerTasks[0].ProjectId == store.Projects[0].Id && store.PlannerTasks[0].OriginalText == Request;
            }), "两端离线提交同一份建项目草稿，再往返同步只有一个项目、一条任务");
        }
    }
}
