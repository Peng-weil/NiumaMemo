using System;
using System.IO;
using System.Linq;

namespace LightNote
{
    internal static class ActualDayArchiveTests
    {
        static void Sync(Persistence disk, string path, ArchiveChoice choose = null)
        {
            var exchange = new ArchiveExchange(disk, disk.Load());
            exchange.Sync(path, ArchiveFile.Read(path), "", choose ?? ((subject, field, a, b) => {
                throw new InvalidOperationException("意外冲突 " + field);
            }), text => true);
        }

        static void Edit(Persistence disk, Action<PlannerTask> edit)
        {
            var store = disk.Load();
            edit(store.PlannerTasks.Single());
            disk.Save(store);
        }

        static bool Refused(ArchiveContents source, Action<PlannerTask> change)
        {
            var data = ArchiveJson.Copy(source);
            change(data.Tasks.Single());
            try { data.Validate(); }
            catch (InvalidDataException) { return true; }
            return false;
        }

        internal static void Run(string root, Action<bool, string> check)
        {
            string folder = Path.Combine(root, "actual-days");
            var a = new Persistence(Path.Combine(folder, "a"));
            var b = new Persistence(Path.Combine(folder, "b"));
            string path = Path.Combine(folder, "shared.niuma");
            var start = new DateTime(2027, 1, 4);
            var seed = new NoteStore { Version = 15 };
            var note = seed.CreateBlank();
            new TaskService(seed).Add(new[] { new TaskDraft { Text = "换水", Repeat = "weekly" } }, start, note.Id);
            a.Save(seed);
            byte[] original = File.ReadAllBytes(a.FilePath);
            var migrated = a.Load();
            var snapshot = Path.Combine(folder, "a", "notes.before-actual-day.json");
            new ArchiveExchange(a, migrated).Create(path, "");
            Sync(b, path);
            check(migrated.Version == NoteStore.CurrentVersion && File.ReadAllBytes(snapshot).SequenceEqual(original) &&
                ArchiveDocument.Load(ArchiveFile.Read(path), "").Format == 3 && b.Load().PlannerTasks.Single().CompletedFor == null,
                "升级前保留 v15 原件，普通周任务沿用旧存档，不虚构历史关联");

            Edit(a, t => Planner.RecordActual(t, start.AddDays(-1), start));
            Edit(b, t => {
                t.Text = "清洗并换水";
                Planner.RecordActual(t, start.AddDays(6), start.AddDays(7));
            });
            Sync(a, path); Sync(b, path); Sync(a, path);
            var shared = ArchiveDocument.Load(ArchiveFile.Read(path), "");
            var first = a.Load().PlannerTasks.Single();
            check(shared.Format == 6 && first.Text == "清洗并换水" &&
                first.CompletedDays.SequenceEqual(new[] { "2027-01-03", "2027-01-10" }) &&
                first.CompletedFor["2027-01-03"] == "2027-01-04" && first.CompletedFor["2027-01-10"] == "2027-01-11" &&
                Recurrence.Next(first, start) == start.AddDays(14) && ArchiveJson.Same(first, b.Load().PlannerTasks.Single()),
                "双机提前完成不同期次，早于创建日也能保留，合并后原执行日不会重复提醒");
            check(Refused(shared.Data, t => t.CompletedFor["2027-01-01"] = "2027-01-04") &&
                Refused(shared.Data, t => t.CompletedFor["2027-01-03"] = "2027-02-30") &&
                Refused(shared.Data, t => t.CompletedFor["2027-01-03"] = "2027-01-03") &&
                Refused(shared.Data, t => t.Repeat = null),
                "拒绝无对应打卡、计划日无效、同日冗余或普通任务的打卡关联");

            string copy = Path.Combine(folder, "copy.niuma");
            new ArchiveExchange(a, a.Load()).Export(copy, "");
            var restore = new Persistence(Path.Combine(folder, "restored"));
            byte[] raw = ArchiveFile.Read(copy);
            new ArchiveExchange(restore, restore.Load()).Restore(copy, raw, "", text => true);
            check(ArchiveDocument.Load(raw, "").Format == 6 && ArchiveJson.Same(first, restore.Load().PlannerTasks.Single()),
                "独立备份和还原保留实际完成日、计划日和历史");

            Edit(a, t => {
                Planner.RecordActual(t, start.AddDays(13), start.AddDays(14));
                Planner.Complete(t, true, start.AddDays(21));
            });
            Edit(b, t => {
                Planner.RecordActual(t, start.AddDays(15), start.AddDays(14));
                Planner.Complete(t, true, start.AddDays(28));
            });
            Sync(a, path);
            byte[] current = File.ReadAllBytes(b.FilePath), portable = ArchiveFile.Read(path);
            bool cancelled = false;
            try { Sync(b, path, delegate { throw new OperationCanceledException(); }); }
            catch (OperationCanceledException) { cancelled = true; }
            check(cancelled && File.ReadAllBytes(b.FilePath).SequenceEqual(current) && ArchiveFile.Read(path).SequenceEqual(portable),
                "同一期选择实际日期时取消，两边文件逐字节不变");
            int choices = 0;
            Sync(b, path, (subject, field, here, there) => {
                choices++;
                check(field.Contains("2027-01-18") && here == "2027-01-19" && there == "2027-01-17",
                    "确认冲突时展示原计划日与两台电脑各自记录的实际完成日");
                return false;
            });
            Sync(a, path);
            var task = a.Load().PlannerTasks.Single();
            portable = ArchiveFile.Read(path);
            Sync(b, path); Sync(a, path);
            check(choices == 1 && task.CompletedDays.SequenceEqual(new[] {
                "2027-01-03", "2027-01-10", "2027-01-19", "2027-01-25", "2027-02-01" }) &&
                task.CompletedFor.Count == 3 && task.CompletedFor["2027-01-19"] == "2027-01-18" &&
                ArchiveJson.Same(task, b.Load().PlannerTasks.Single()) && portable.SequenceEqual(ArchiveFile.Read(path)) &&
                File.ReadAllBytes(snapshot).SequenceEqual(original),
                "同一期不同日期只选择一次，其他打卡保留，往返同步不重复任务也不改写存档");

            Edit(a, t => {
                Planner.Complete(t, false, start.AddDays(15));
                Planner.Complete(t, true, start.AddDays(14));
            });
            Edit(b, t => t.Text = "清理饮水机");
            Sync(b, path); Sync(a, path); Sync(b, path);
            var moved = b.Load().PlannerTasks.Single();
            check(moved.Text == "清理饮水机" && moved.CompletedFor.Count == 2 && moved.CompletedDays.Count == 5 &&
                moved.CompletedDays.Contains("2027-01-18") && !moved.CompletedDays.Contains("2027-01-19") &&
                ArchiveJson.Same(moved, a.Load().PlannerTasks.Single()),
                "改回计划日与另一端改名同时生效，清理旧关联并保留其他期次");

            var left = ArchiveJson.Copy(first);
            var right = ArchiveJson.Copy(first);
            Planner.RecordActual(left, start.AddDays(12), start.AddDays(14));
            Planner.RecordActual(right, start.AddDays(12), start.AddDays(21));
            choices = 0;
            var chosen = TaskMerge.Combine(first, left, right, delegate { choices++; return true; });
            check(choices == 1 && chosen.CompletedDays.Count == 3 && chosen.CompletedFor["2027-01-16"] == "2027-01-25",
                "两期占用同一实际日时一并选择，不静默改写对应关系");

            var rolling = new PlannerTask { Text = "换滤芯", Repeat = "after:weekly:2", CreatedOn = Planner.DateKey(start) };
            Planner.RecordActual(rolling, start.AddDays(-2), start);
            left = ArchiveJson.Copy(rolling); right = ArchiveJson.Copy(rolling);
            Planner.Complete(left, false, start.AddDays(-2));
            Planner.Complete(right, false, start.AddDays(-2));
            Planner.RecordActual(left, start, start);
            Planner.RecordActual(right, start.AddDays(-1), start);
            choices = 0;
            chosen = TaskMerge.Combine(rolling, left, right, delegate { choices++; return true; });
            check(choices == 1 && ArchiveJson.Same(chosen, right) && Recurrence.Next(chosen, start) == start.AddDays(13),
                "两机修改同一条早期打卡时只确认一次，下一次从选定的实际日计算");
            left = ArchiveJson.Copy(rolling);
            left.Repeat = "weekly:2";
            chosen = TaskMerge.Combine(rolling, left, right, delegate { throw new Exception("仅改起算方式不应冲突"); });
            check(chosen.Repeat == "weekly:2" && chosen.CompletedFor["2027-01-03"] == "2027-01-04" &&
                Recurrence.Next(chosen, start) == start.AddDays(14),
                "只改为按原计划重复并修订实际日期时沿用原期次，合并后不再次提醒");
            left = ArchiveJson.Copy(rolling);
            left.Repeat = "monthly"; left.CompletedFor = null;
            right.Text = "更换滤芯";
            chosen = TaskMerge.Combine(rolling, left, right, delegate { throw new Exception("改规则与补记不应冲突"); });
            check(chosen.Repeat == "monthly" && chosen.CompletedFor == null && chosen.CompletedDays.Single() == "2027-01-03" &&
                Recurrence.Next(chosen, start) == start && chosen.Text == right.Text,
                "改规则与修订旧打卡同时发生时保留实际历史，不误勾新规则的期次");
        }
    }
}
