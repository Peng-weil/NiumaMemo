using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace LightNote
{
    internal static class StressTests
    {
        static string Number(int n)
        {
            const string digits = "零一二三四五六七八九";
            if (n < 10) return digits[n].ToString();
            return (n < 20 ? "" : digits[n / 10].ToString()) + "十" + (n % 10 == 0 ? "" : digits[n % 10].ToString());
        }
        static void Dates()
        {
            foreach (DateTime origin in new[] { new DateTime(2026, 12, 26), new DateTime(2027, 6, 1),
                new DateTime(2028, 2, 29), new DateTime(2099, 12, 31) })
            {
                for (int month = 1; month <= 12; month++)
                for (int day = 1; day <= DateTime.DaysInMonth(2000, month); day++)
                {
                    int year = origin.Year;
                    while (day > DateTime.DaysInMonth(year, month) || new DateTime(year, month, day) < origin) year++;
                    string expected = Planner.DateKey(new DateTime(year, month, day));
                    foreach (var token in new[] { month + "月" + day + "日", month + "." + day,
                        Number(month) + "月" + Number(day) + "号" })
                    {
                        var parsed = LocalTaskParser.Parse(token + "前核对样稿", origin);
                        if (parsed == null || parsed.DueOn != expected || parsed.Title != "核对样稿")
                            throw new Exception("日期识别失败 " + token + " / " + expected);
                    }
                }
            }
        }
        static string Summary(PlannerTask task)
        {
            return String.Join("|", task.Id, task.NoteId, task.Text, task.DueOn, task.Repeat, task.Order,
                task.CreatedOn, task.ScheduleFrom, task.Done, task.CompletedOn,
                task.CompletedDays == null ? "" : String.Join(",", task.CompletedDays));
        }
        static void MultiNote(string root)
        {
            var rng = new Random(46521);
            var disk = new Persistence(Path.Combine(root, "stress"));
            var store = new NoteStore();
            var ids = Enumerable.Range(0, 4).Select(i => store.CreateBlank().Id).ToArray();
            var service = new TaskService(store);
            DateTime start = new DateTime(2026, 12, 25);
            var expected = new Dictionary<string, string[]>();
            foreach (var id in ids) expected[id] = new string[0];
            for (int i = 1; i <= 5000; i++)
            {
                var day = start.AddDays(i / 50);
                string id = ids[rng.Next(ids.Length)];
                var rows = store.TasksFor(id).ToList();
                if (rows.Count == 0 || rng.Next(10) < 2)
                    service.Add(new[] {new TaskDraft { Text = "检查 " + i }}, day, id);
                else
                {
                    var task = rows[rng.Next(rows.Count)];
                    switch (rng.Next(8))
                    {
                        case 0: service.Remove(task); break;
                        case 1: service.Rename(task, "新内容 " + i); break;
                        case 2: service.UndoCompletion(id); break;
                        case 3: service.SetDeadline(task, rng.Next(2) == 0 ? (DateTime?)null : day.AddDays(rng.Next(35))); break;
                        case 4: service.SetRepeat(task, new string[] { "weekdays", "daily", null }[rng.Next(3)], day); break;
                        case 5: service.Move(task.Id, rows[rng.Next(rows.Count)].Id, rng.Next(2) == 0, day); break;
                        default: service.Complete(task, !Planner.DoneOn(task, day), day); break;
                    }
                }
                expected[id] = store.TasksFor(id).Select(Summary).ToArray();
                // Only the selected note may change, even when undo is interleaved.
                if (i % 100 == 0)
                {
                    disk.Save(store); store = disk.Load();
                    service = new TaskService(store);
                }
                foreach (string owner in ids)
                    if ((id != owner || i % 100 == 0) && !expected[owner].SequenceEqual(store.TasksFor(owner).Select(Summary)))
                        throw new Exception("便签归属或保存内容不一致，第 " + i + " 次操作");
                if (store.TasksFor(id).GroupBy(t => new { Dated = t.DueDate.HasValue, t.Order }).Any(g => g.Count() > 1))
                    throw new Exception("便签内排序重复，第 " + i + " 次操作");
            }
        }
        internal static void Run(string root, Action<bool,string> check)
        {
            var busy = new Persistence(Path.Combine(root, "short-lock"));
            var original = new NoteStore();
            var first = original.CreateBlank(); first.Markdown = "原始笔记";
            busy.Save(original);
            var before = File.ReadAllBytes(busy.FilePath);
            first.Markdown = "修改后的笔记";
            using (var held = File.Open(busy.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var release = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(40); held.Dispose(); });
                release.Start();
                try { busy.Save(original); }
                finally { release.Join(); }
            }
            check(busy.Load().Notes.Single().Markdown == first.Markdown &&
                File.ReadAllBytes(busy.BackupPath).SequenceEqual(before),
                "文件短暂占用后保存成功，原始笔记仍完整保留在上一份备份中");
            Dates();
            check(true, "4 个参考日 × 366 个月日 × 3 种写法，4,392 个日期均取下次有效日期，覆盖 2100 年闰年边界");
            MultiNote(root);
            check(true, "4 张便签交替 5,000 次新增和编辑操作，每 100 次重开，共 50 轮，内容、排序与归属保持一致");
            var disk = new Persistence(Path.Combine(root, "long-note"));
            var text = new string('字', 1000000) + "🌿";
            var store = new NoteStore();
            store.CreateBlank().Markdown = text;
            disk.Save(store);
            check(disk.Load().Notes.Single().Markdown == text, "百万字中文和表情符号保存重读一致");
        }
    }
}
