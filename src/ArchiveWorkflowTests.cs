using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace LightNote
{
    internal static class ArchiveWorkflowTests
    {
        static bool Refused(Action action)
        {
            try { action(); }
            catch (OperationCanceledException) { return true; }
            catch (InvalidDataException) { return true; }
            catch (IOException) { return true; }
            return false;
        }
        static bool NoChoice(string subject, string field, string a, string b)
        { throw new Exception("意外冲突 " + subject + " " + field + " " + a + " " + b); }
        static ArchiveExchange Open(Persistence p) { return new ArchiveExchange(p, p.Load()); }
        static ArchiveExchange Sync(Persistence p, string path, ArchiveChoice choose = null, string password = "")
        {
            var x = Open(p);
            x.Sync(path, ArchiveFile.Read(path), password, choose ?? NoChoice, d => true);
            return x;
        }
        static void Edit(Persistence p, Action<NoteStore> edit)
        {
            var store = p.Load(); edit(store); p.Save(store);
        }
        static bool Equal(Persistence a, Persistence b)
        { return ArchiveJson.Same(ArchiveContents.Capture(a.Load()), ArchiveContents.Capture(b.Load())); }
        static NoteStore Blank()
        {
            var s = new NoteStore();
            s.CreateBlank(); s.Normalize(); return s;
        }

        internal static void Run(string folder, Action<bool,string> check)
        {
            var root = Path.Combine(folder, "sync");
            var office = new Persistence(Path.Combine(root, "a")); var home = new Persistence(Path.Combine(root, "b"));
            string path = Path.Combine(root, "工作.niuma");
            var day = new DateTime(2030, 1, 1);
            var first = Blank();
            var note = first.Notes.Single();
            note.Title = "项目进展"; note.Markdown = "保留中文和 🌱"; note.RichText = "1:[]";
            note.Theme = "dark"; note.Left = 600; note.Pinned = true;
            first.ManualRecognitionOnly = true; first.TrayOnly = true;
            var service = new TaskService(first);
            var project = service.CreateProject("资料整理", 3);
            note.ProjectFilter = project.Id;
            var plan = service.SavePlan(null, "提交报告", day.AddDays(9), project.Id, new List<PlanStage> {
                new PlanStage { Text = "初稿", DueOn = "2030-01-04" },
                new PlanStage { Text = "修订", DueOn = "2030-01-07" }
            }, day, note.Id, "月初的原始记录", "里程碑");
            var routine = service.Add(new[] { new TaskDraft { Text = "登记", Repeat = "daily" } }, day, note.Id).Single();
            Planner.Complete(routine, true, day);
            note.Drafts[0].Text = "明天核对报表";
            office.Save(first);
            string dummy = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(root, "a", "model.dpapi"), dummy);
            Open(office).Create(path, "");
            byte[] initial = ArchiveFile.Read(path);
            var text = Encoding.UTF8.GetString(ArchiveFile.Decode(initial, ""));
            check(!new[] { dummy, "ManualRecognitionOnly", "TrayOnly", "ProjectFilter", "Pinned", "Left", "Theme",
                "ArchiveLink", "model.dpapi", "FilePath" }.Any(text.Contains), "随身存档不携带密钥文件、窗口位置、项目筛选和设备设置");

            var fresh = Blank();
            fresh.Notes.Single().Left = 65; fresh.Notes.Single().Width = 579;
            home.Save(fresh);
            check(Refused(() => Open(home).Sync(path, initial, "", NoChoice, s => false)) &&
                home.Load().Archive == null && ArchiveFile.Read(path).SequenceEqual(initial), "首次接入取消后本机和存档保持原样");
            Sync(home, path);
            var joined = home.Load();
            var n = joined.Notes.Single();
            check(Equal(office, home) && n.Id == note.Id && n.RichText == note.RichText && !n.Hidden &&
                !n.Pinned && n.Theme != "dark" && n.Left == 65 && n.Width == 579 && !joined.ManualRecognitionOnly &&
                !joined.TrayOnly && n.ProjectFilter == null && !File.Exists(Path.Combine(root, "b", "model.dpapi")),
                "新机直接接续笔记、任务、阶段与草稿，不额外留下空便签，本机外观不变");
            Sync(home, path); Sync(office, path);
            check(ArchiveFile.Read(path).SequenceEqual(initial) && Equal(office, home),
                "反复同步同一存档不新增版本、不改写文件、不重复添加任务");

            Action<NoteStore> submit = store => {
                var draft = store.Notes.Single().Drafts.Single();
                new TaskService(store).Add(new[] { TaskRecognition.Prepare(draft, day, null) }, day, note.Id);
                store.Notes.Single().Drafts = new List<TaskDraft> { new TaskDraft() };
            };
            Edit(office, submit); Edit(home, submit);
            Sync(office, path); Sync(home, path); Sync(office, path);
            check(Equal(office, home) && office.Load().PlannerTasks.Count == 3 &&
                office.Load().PlannerTasks.Single(t => t.Text == "核对报表").DueOn == "2030-01-02",
                "两台电脑分别提交同一条已同步草稿，识别日期后只产生一条任务");

            Edit(office, s => {
                var tasks = new TaskService(s);
                tasks.SetDeadline(s.PlannerTasks.Single(t => t.Id == plan.Id), day.AddDays(12));
                tasks.EditProject(s.Projects.Single(), "报告整理", 3);
                Planner.Complete(s.PlannerTasks.Single(t => t.Id == routine.Id), true, day.AddDays(1));
            });
            Edit(home, s => {
                var tasks = new TaskService(s);
                var t = s.PlannerTasks.Single(x => x.Id == plan.Id);
                tasks.SetStageDone(t, t.Stages.First(), true, day);
                tasks.EditProject(s.Projects.Single(), "资料整理", 6);
                var daily = s.PlannerTasks.Single(x => x.Id == routine.Id);
                Planner.Complete(daily, false, day); Planner.Complete(daily, true, day.AddDays(2));
            });
            Sync(office, path); Sync(home, path); Sync(office, path);
            var both = office.Load();
            var combined = both.PlannerTasks.Single(t => t.Id == plan.Id);
            check(Equal(office, home) && combined.Stages.First().Done && combined.DueOn == "2030-01-13" &&
                combined.OriginalText == plan.OriginalText && both.Projects.Single().Name == "报告整理" &&
                both.Projects.Single().Color == 6 && both.PlannerTasks.Single(t => t.Id == routine.Id)
                .CompletedDays.SequenceEqual(new[] { "2030-01-02", "2030-01-03" }),
                "单位改截止日和项目名，家里完成阶段和改颜色，双端打卡与撤销均能合并");

            string stale = Path.Combine(root, "old.niuma");
            File.WriteAllBytes(stale, initial);
            byte[] officeBefore = File.ReadAllBytes(office.FilePath);
            check(Refused(() => Sync(office, stale)) && File.ReadAllBytes(office.FilePath).SequenceEqual(officeBefore) &&
                ArchiveFile.Read(stale).SequenceEqual(initial), "旧副本无法回滚本机或复活记录");
            Edit(office, s => s.PlannerTasks.First().DueOn = "2030-01-18");
            Edit(home, s => s.PlannerTasks.First().DueOn = "2030-01-19");
            Sync(office, path);
            byte[] conflict = ArchiveFile.Read(path), prior = File.ReadAllBytes(home.FilePath);
            check(Refused(() => Sync(home, path, (title, field, a, b) => { throw new OperationCanceledException(); })) &&
                prior.SequenceEqual(File.ReadAllBytes(home.FilePath)) && conflict.SequenceEqual(ArchiveFile.Read(path)),
                "中途取消日期选择，本机与存档逐字节不变");
            int choices = 0;
            Sync(home, path, (title, field, a, b) => {
                if (a != "2030-01-19" || b != "2030-01-18") throw new Exception("冲突日期错误");
                choices++; return false;
            });
            Sync(office, path); Sync(home, path);
            check(choices == 1 && Equal(office, home) && office.Load().PlannerTasks.First().DueOn == "2030-01-19",
                "同一截止日期只选择一次，返回单位后不重复询问");

            Edit(office, s => s.PlannerTasks.RemoveAll(t => t.Id == plan.Id));
            Edit(home, s => s.PlannerTasks.First().Text = "报告定稿");
            Sync(office, path);
            bool previousSaved = Directory.GetFiles(Open(office).BackupFolder, "*-存档-*.niuma").Any(f =>
                ArchiveDocument.Load(ArchiveFile.Read(f), "").Data.Tasks.Any(t => t.Id == plan.Id && t.DueOn == "2030-01-19"));
            choices = 0;
            Sync(home, path, (title, field, a, b) => { choices++; return false; }); Sync(office, path);
            check(previousSaved && choices == 1 && Equal(office, home) &&
                office.Load().PlannerTasks.Single(t => t.Id == plan.Id).Text == "报告定稿",
                "一端删除另一端修改时可保留修改，删除前的存档仍有独立备份");

            Edit(home, s => s.Notes.Single().Markdown = "家中修改");
            Edit(office, s => s.Notes.Single().Trashed = true);
            Sync(office, path); choices = 0;
            Sync(home, path, (title, field, a, b) => { choices++; return true; }); Sync(office, path);
            check(choices == 1 && Equal(office, home) && office.Load().Notes.Single().Trashed &&
                office.Load().Notes.Single().Markdown == "家中修改" && office.Load().PlannerTasks.Count == 3,
                "另一边修改过的便签进入回收站前有确认，正文和所有任务仍在");
            Edit(home, s => s.Notes.Single().Trashed = false);
            Sync(home, path); Sync(office, path);
            Edit(home, s => {
                var p = s.Projects.Single();
                new TaskService(s).RemoveProject(p);
            });
            Sync(home, path); Sync(office, path);
            check(Equal(office, home) && office.Load().Projects.Count == 0 && office.Load().PlannerTasks.All(t => t.ProjectId == null),
                "恢复便签和移除项目后任务仍有正确归属");

            string backup = Path.Combine(root, "copy.niuma");
            Open(office).Export(backup, "");
            byte[] saved = ArchiveFile.Read(backup), usb = ArchiveFile.Read(path);
            check(Refused(() => Sync(home, backup)) && home.Load().Archive.Path == path, "独立备份不会被误用成双向同步文件");
            Edit(home, s => s.Notes.First().Markdown = "仅本机的新内容");
            check(Refused(() => Open(home).Restore(backup, saved, "", text1 => false)) &&
                home.Load().Notes.First().Markdown == "仅本机的新内容", "取消恢复不会覆盖现有数据");
            Open(home).Restore(backup, saved, "", msg => true);
            check(home.Load().Archive == null && Equal(office, home) && ArchiveFile.Read(path).SequenceEqual(usb) &&
                Directory.GetFiles(Open(home).BackupFolder, "*-本机-*.niuma").Any(f =>
                    ArchiveDocument.Load(ArchiveFile.Read(f), "").Data.Notes.Any(x => x.Markdown == "仅本机的新内容")),
                "恢复前自动备份并解除关联，回滚不会传播到随身存档");
            string other = Path.Combine(root, "other.niuma");
            string password = Guid.NewGuid().ToString("N");
            Open(home).Create(other, password);
            check(Refused(() => Open(office).Sync(other, ArchiveFile.Read(other), password, NoChoice, msg => true, true)),
                "U 盘同名文件被换成另一份存档时，快速同步拒绝写入");
            Sync(office, other, null, password);
            Edit(office, s => s.Notes.Single().Title = "新标题");
            Sync(office, other, null, password); Sync(home, other, null, password);
            check(ArchiveFile.Encrypted(ArchiveFile.Read(other)) && Equal(office, home) &&
                home.Load().Notes.Single().Title == "新标题" && !File.ReadAllText(office.FilePath).Contains(password),
                "加密存档往返后仍需密码，本机不保存密码");
            var bad = ArchiveDocument.Load(ArchiveFile.Read(other), password);
            bad.Data.Tasks.First().NoteId = "missing";
            var invalid = Path.Combine(root, "bad.niuma");
            ArchiveFile.Write(invalid, ArchiveJson.Bytes(bad), "", null);
            check(Refused(() => Sync(home, invalid)), "无归属的任务在规范化前即被拒绝，不会误归到第一张便签");
            Recovery(root, day, check);
            ProjectLinks(root, day, check);
            DeepArchive(root, check);
        }
        static void DeepArchive(string root, Action<bool,string> check)
        {
            string deep = Path.Combine(root, "深层存档");
            while (deep.Length < 209) deep = Path.Combine(deep, "资料");
            var sender = new Persistence(Path.Combine(root, "sender"));
            var receiver = new Persistence(deep);
            var start = Blank();
            start.Notes.Single().Title = "第一版";
            sender.Save(start); receiver.Save(Blank());
            var drive = Path.Combine(deep, "离线同步", "资料", "资料", "资料", "资料", "资料", "资料");
            Directory.CreateDirectory(drive);
            string path = Path.Combine(drive, "工作.niuma");
            Open(sender).Create(path, "");
            Sync(receiver, path);
            Edit(receiver, s => s.Notes.Single().Title = "第二版");
            Sync(receiver, path); Sync(sender, path);
            var backups = Directory.GetFiles(Open(receiver).BackupFolder, "*-存档-*.niuma");
            check(Equal(sender, receiver) && sender.Load().Notes.Single().Title == "第二版" &&
                backups.Length == 1 && ArchiveDocument.Load(ArchiveFile.Read(backups[0]), "").Data.Notes.Single().Title == "第一版" &&
                Directory.GetFiles(drive).Length == 1, "深层中文目录可创建和更新存档，自动备份可读且没有遗留临时文件");
        }
        static void ProjectLinks(string root, DateTime day, Action<bool,string> check)
        {
            foreach (bool deletionFirst in new[] { true, false })
            foreach (bool rename in new[] { true, false })
            foreach (bool keep in new[] { true, false })
            {
                string folder = Path.Combine(root, "projects-" + deletionFirst + "-" + rename + "-" + keep);
                var a = new Persistence(Path.Combine(folder, "a"));
                var b = new Persistence(Path.Combine(folder, "b"));
                string path = Path.Combine(folder, "共享.niuma");
                var store = Blank();
                var note = store.Notes.Single();
                var service = new TaskService(store);
                string id = service.CreateProject("资料", 2).Id;
                string moved = service.CreateProject("整理", 3).Id;
                service.Add(new[] { "保留分类", "移到其他项目", "改为未分类" }
                    .Select(text => new TaskDraft { Text = text, ProjectId = id }), day, note.Id);
                note.Drafts = new List<TaskDraft> {
                    new TaskDraft { Text = "草稿", ProjectId = id },
                    new TaskDraft { ProjectChosen = true, ProjectId = id }
                };
                a.Save(store); b.Save(Blank());
                Open(a).Create(path, ""); Sync(b, path);
                Edit(a, s => {
                    var svc = new TaskService(s);
                    svc.RemoveProject(Project.Find(s, id));
                    svc.Rename(s.PlannerTasks[0], "更新标题");
                });
                Edit(b, s => {
                    var svc = new TaskService(s);
                    if (rename) svc.EditProject(Project.Find(s, id), "归档资料", 2);
                    svc.SetProject(s.PlannerTasks[1], moved);
                    svc.SetProject(s.PlannerTasks[2], null);
                    s.Notes.Single().Drafts[0].Text = "修改草稿";
                    svc.Add(new[] { new TaskDraft { Text = "新增", ProjectId = id } }, day, note.Id);
                });
                var first = deletionFirst ? a : b;
                var second = deletionFirst ? b : a;
                Sync(first, path);
                int questions = 0;
                Sync(second, path, (subject, field, here, there) => {
                    questions++;
                    return keep != deletionFirst;
                });
                Sync(first, path); Sync(second, path);
                var result = a.Load();
                var rows = result.PlannerTasks.ToDictionary(t => t.Text);
                var drafts = result.Notes.Single().Drafts;
                string expected = keep ? id : null;
                check(questions == 1 && Equal(a, b) && (Project.Find(result, id) != null) == keep &&
                    rows.Count == 4 && rows["更新标题"].ProjectId == expected && rows["新增"].ProjectId == expected &&
                    rows["移到其他项目"].ProjectId == moved && rows["改为未分类"].ProjectId == null &&
                    drafts.Count == 2 && drafts[0].Text == "修改草稿" && drafts.All(d => d.ProjectId == expected) &&
                    drafts[0].ProjectChosen == !keep && drafts[1].ProjectChosen == keep &&
                    ArchiveDocument.Load(ArchiveFile.Read(path), "").Removed.Contains("p:" + id) == !keep,
                    (deletionFirst ? "存档删除" : "本机删除") + (rename ? "与项目改名" : "与新增关联") +
                    (keep ? "时保留原分类" : "时删除分类") + "，独立的任务移动和草稿修改均保留，只需选择一次");
            }
        }
        static void Recovery(string root, DateTime date, Action<bool,string> check)
        {
            var left = new Persistence(Path.Combine(root, "one"));
            var right = new Persistence(Path.Combine(root, "two"));
            var path = Path.Combine(root, "移动.niuma");
            var a = Blank(); var b = Blank();
            a.Notes.Single().Title = "单位"; b.Notes.Single().Title = "家里";
            foreach (var s in new[] { a, b })
            {
                var svc = new TaskService(s);
                var project = svc.CreateProject("设计", 2);
                svc.Add(new[] { new TaskDraft { Text = "归档", ProjectId = project.Id } }, date, s.Notes[0].Id);
            }
            left.Save(a); right.Save(b);
            Open(left).Create(path, ""); Sync(right, path); Sync(left, path);
            var merged = left.Load();
            check(Equal(left, right) && merged.Notes.Count == 2 && merged.Projects.Count == 2 &&
                merged.Projects.Select(p => p.Name).Distinct().Count() == 2 && merged.PlannerTasks.Count == 2 &&
                merged.PlannerTasks.All(t => (t.NoteId == a.Notes[0].Id) == (t.ProjectId == a.Projects[0].Id)),
                "两台电脑首次接入前各有同名项目和同名任务，各自的便签、任务与项目关联都保留");
            Edit(left, s => s.PlannerTasks[0].Text = "更新任务");
            Edit(right, s => s.Notes[0].Markdown = "同步笔记");
            Sync(right, path);
            var old = File.ReadAllBytes(left.FilePath);
            bool stopped;
            using (File.Open(Path.Combine(root, "one", "notes.writing.json"), FileMode.Create, FileAccess.Write, FileShare.None))
                stopped = Refused(() => Sync(left, path));
            var after = ArchiveDocument.Load(ArchiveFile.Read(path), "");
            check(stopped && old.SequenceEqual(File.ReadAllBytes(left.FilePath)) &&
                after.Data.Tasks[0].Text == "更新任务" && after.Data.Notes[0].Markdown == "同步笔记",
                "模拟存档写完但本机落盘失败，原数据与上次同步点未被覆盖");
            Sync(left, path); Sync(right, path);
            check(Equal(left, right) && left.Load().PlannerTasks.Count == 2 && after.Head == left.Load().Archive.Head,
                "写入中断后重试同一存档，既不重复添加也不再生成版本");
            var moved = Path.Combine(root, "换盘.niuma");
            File.Move(path, moved);
            Edit(right, s => s.PlannerTasks.RemoveAt(1));
            check(Refused(() => Sync(right, path)) && right.Load().PlannerTasks.Count == 1 && !File.Exists(path),
                "移走存档时保留本机未同步的删除，不重建原文件");
            Sync(right, moved); Sync(left, moved);
            check(Equal(left, right) && left.Load().PlannerTasks.Count == 1 && right.Load().Archive.Path == moved,
                "移动后重新选择同一份文件，保留之前的同步历史和删除操作");
            Edit(left, s => s.Notes[0].Drafts[0].Text = "左边草稿");
            Edit(right, s => s.Notes[0].Drafts[0].Text = "右边草稿");
            Sync(left, moved); Sync(right, moved); Sync(left, moved);
            check(Equal(left, right) && left.Load().Notes[0].Drafts.Select(d => d.Text).OrderBy(x => x, StringComparer.Ordinal)
                .SequenceEqual(new[] { "右边草稿", "左边草稿" }), "同一张便签两边分别输入的独立草稿可以一并带走");
            var prior = left.Load();
            var exchange = new ArchiveExchange(left, prior);
            prior.Notes.First().Markdown = "确认时又有编辑";
            byte[] before = ArchiveFile.Read(moved);
            check(Refused(() => exchange.Sync(moved, before, "", NoChoice, description => true)) &&
                before.SequenceEqual(ArchiveFile.Read(moved)), "确认期间又有本机编辑时停止写回，避免覆盖");
        }
    }
}
