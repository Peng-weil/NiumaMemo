using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LightNote
{
    internal static class ArchiveStressTests
    {
        // The expected data never borrows an object from either profile or the archive.
        sealed class Entry
        {
            internal string Id, Owner, Project, Text, Due, Completed;
        }

        static string Id(int number) { return new Guid(number, 0, 0, new byte[8]).ToString("N"); }
        static string Day(int offset) { return Planner.DateKey(new DateTime(2030, 1, 1).AddDays(offset)); }

        static void Add(NoteStore store, List<Entry> lane, int side, int round, int serial)
        {
            // Matching titles on the same day must not cause two distinct IDs to collapse.
            var row = new Entry {
                Id = Id(serial), Owner = Id(1 + side), Project = Id(3 + side),
                Text = "检查清单 " + round, Due = Day(round + 7)
            };
            lane.Add(row);
            store.PlannerTasks.Add(new PlannerTask {
                Id = row.Id, NoteId = row.Owner, ProjectId = row.Project, Text = row.Text,
                CreatedOn = Day(round), DueOn = row.Due, Order = serial
            });
        }

        static void Edit(Persistence device, List<Entry> lane, int side, int round, Random random)
        {
            var store = device.Load();
            var anchor = lane[0];
            anchor.Completed = round % 2 == 1 ? Day(round) : null;
            var tick = store.PlannerTasks.Single(t => t.Id == anchor.Id);
            tick.Done = anchor.Completed != null;
            tick.CompletedOn = anchor.Completed;

            var removed = lane[random.Next(1, lane.Count)];
            lane.Remove(removed);
            store.PlannerTasks.Remove(store.PlannerTasks.Single(t => t.Id == removed.Id));

            var revised = lane[random.Next(1, lane.Count)];
            revised.Text = "第 " + round + " 轮修改 · " + side;
            revised.Due = Day(round + random.Next(1, 15));
            revised.Project = revised.Project == Id(3) ? Id(4) : Id(3);
            var task = store.PlannerTasks.Single(t => t.Id == revised.Id);
            task.Text = revised.Text; task.DueOn = revised.Due; task.ProjectId = revised.Project;
            Add(store, lane, side, round, 100 + round * 2 + side);
            device.Save(store);
        }

        static void Exchange(Persistence device, string path)
        {
            new ArchiveExchange(device, device.Load()).Sync(path, ArchiveFile.Read(path), "",
                (subject, field, local, file) => { throw new Exception("独立编辑出现冲突 " + subject + " · " + field); },
                description => true);
        }

        static void Verify(List<PlannerTask> tasks, List<Entry>[] ledger, string device, int round)
        {
            var expected = ledger.SelectMany(l => l).ToDictionary(e => e.Id);
            foreach (var task in tasks)
            {
                Entry item;
                if (!expected.TryGetValue(task.Id, out item) || task.NoteId != item.Owner ||
                    task.ProjectId != item.Project || task.Text != item.Text || task.DueOn != item.Due ||
                    task.Done != (item.Completed != null) || task.CompletedOn != item.Completed)
                    throw new Exception(device + " 第 " + round + " 轮存在多余、重复或不一致的任务 " + task.Id);
                expected.Remove(task.Id);
            }
            if (expected.Count != 0)
                throw new Exception(device + " 第 " + round + " 轮缺少任务 " + expected.Keys.First());
        }

        internal static void Run(string folder, Action<bool,string> check)
        {
            var root = Path.Combine(folder, "trips");
            var office = new Persistence(Path.Combine(root, "office"));
            var home = new Persistence(Path.Combine(root, "home"));
            var path = Path.Combine(root, "工作.niuma");
            var ledger = new[] { new List<Entry>(), new List<Entry>() };
            var seed = new NoteStore();
            for (int side = 0; side < 2; side++)
            {
                seed.Notes.Add(new Note { Id = Id(1 + side), Title = "分组 " + side, Created = Day(0) });
                seed.Projects.Add(new Project { Id = Id(3 + side), Name = "项目 " + side, Color = side });
                for (int i = 0; i < 4; i++) Add(seed, ledger[side], side, 0, 10 + side * 4 + i);
            }
            seed.Normalize(); office.Save(seed);
            new ArchiveExchange(office, seed).Create(path, "");
            var blank = new NoteStore();
            blank.CreateBlank(); blank.Normalize(); home.Save(blank);
            Exchange(home, path);
            if (home.Load().Notes.Count != 2) throw new Exception("新机多出空白便签");
            Verify(home.Load().PlannerTasks, ledger, "新机", 0);

            var random = new Random(7182);
            const int rounds = 32;
            for (int round = 1; round <= rounds; round++)
            {
                // Swap responsibility each trip. Both computers change records offline
                // before the file reaches either one. Each exchange starts from disk.
                int side = round % 2;
                Edit(office, ledger[side], side, round, random);
                Edit(home, ledger[1 - side], 1 - side, round, random);
                Exchange(office, path);
                Exchange(home, path);
                if (round % 8 == 0) Exchange(home, path);
                Exchange(office, path);
                Verify(office.Load().PlannerTasks, ledger, "单位", round);
                Verify(home.Load().PlannerTasks, ledger, "家里", round);
                Verify(ArchiveDocument.Load(ArchiveFile.Read(path), "").Data.Tasks, ledger, "存档", round);
            }
            check(true, "32 轮双机离线修改、同步与重开，逐项核对两端和存档，64 条新增与 64 条删除均无丢失、重复或复活");
            check(new[] { office, home }.All(p => {
                string backups = new ArchiveExchange(p, p.Load()).BackupFolder;
                return Directory.GetFiles(backups, "*-本机-*.niuma").Length == 12 &&
                    Directory.GetFiles(backups, "*-存档-*.niuma").Length == 12;
            }), "自动备份按本机与存档分别轮换，各保留最近 12 份");
        }
    }
}
