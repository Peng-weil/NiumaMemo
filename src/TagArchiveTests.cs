using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LightNote
{
    internal static class TagArchiveTests
    {
        static bool NoChoice(string field, string a, string b)
        { throw new InvalidOperationException("意外的标签冲突 " + field + " / " + a + " / " + b); }

        static void Sync(Persistence p, string path)
        {
            new ArchiveExchange(p, p.Load()).Sync(path, ArchiveFile.Read(path), "",
                (title, field, a, b) => NoChoice(field, a, b), prompt => true);
        }

        static ArchiveDocument Read(string path)
        { return ArchiveDocument.Load(ArchiveFile.Read(path), ""); }

        static void Merge(Action<bool,string> check)
        {
            var basis = new PlannerTask { Text = "整理目录", CreatedOn = "2030-01-01", DueOn = "2030-04-30",
                Tags = new List<MemoTag> {
                    new MemoTag("time", "五一前") { LinkedDue = "2030-04-30" }, new MemoTag("node", "B2")
                } };
            var a = ArchiveJson.Copy(basis);
            var b = ArchiveJson.Copy(basis);
            a.Tags[0].Hidden = true;
            b.Tags[1].Text = "B8";
            var result = TaskMerge.Combine(basis, a, b, NoChoice);
            check(result.Tags[0].Hidden && result.Tags[1].Text == "B8" &&
                ArchiveJson.Same(result, TaskMerge.Combine(basis, b, a, NoChoice)),
                "分别编辑时间与节点标签，合并与同步方向无关");
            result.Tags[0].Text = "独立副本";
            check(a.Tags[0].Text == "五一前" && !b.Tags[0].Hidden, "标签合并预览不影响任一端");

            a.Tags[1].Hidden = true;
            a.DateLabel = "B2"; b.DateLabel = "B8";
            int asked = 0;
            result = TaskMerge.Combine(basis, a, b, (field, here, there) => {
                if (field != "节点标签") return NoChoice(field, here, there);
                if (here.Contains("隐藏") && there.Contains("B8")) asked++;
                return true;
            });
            check(asked == 1 && result.Tags[1].Text == "B8" && result.Tags[0].Hidden,
                "同一类标签冲突能看到隐藏状态并单独选择，保留另一类修改");

            a.Tags[1].Kind = "time";
            result = TaskMerge.Combine(basis, a, b, delegate { return true; });
            check(MemoTag.Same(result.Tags, b.Tags), "一边移动标签分类另一边重命名，选择后不残留双份");

            basis.Tags.Clear();
            a.Tags = Enumerable.Range(1, 12).Select(i => new MemoTag("node", "P" + i)).ToList();
            b.Tags = new List<MemoTag> { new MemoTag("time", "月初") };
            asked = 0;
            result = TaskMerge.Combine(basis, a, b, (field, here, there) => {
                if (field.Contains("12") && here.Contains("P12") && there.Contains("月初")) asked++;
                return true;
            });
            var other = TaskMerge.Combine(basis, a, b, delegate { return false; });
            check(asked == 1 && MemoTag.Same(result.Tags, b.Tags) && MemoTag.Same(other.Tags, a.Tags),
                "两端标签合计超过上限时明确选择，绝不截断");
        }

        internal static void Run(string root, Action<bool,string> check)
        {
            Merge(check);
            var folder = Path.Combine(root, "tag-sync");
            var left = new Persistence(Path.Combine(folder, "a"));
            var right = new Persistence(Path.Combine(folder, "b"));
            var path = Path.Combine(folder, "tasks.niuma");
            var seed = new NoteStore { Version = 11 };
            seed.CreateBlank();
            seed.PlannerTasks.Add(new PlannerTask { NoteId = seed.Notes.Single().Id, Text = "校对目录（R7）",
                CreatedOn = "2030-01-01", OriginalText = "五一前，校对目录（R7）", DueOn = "2030-04-30",
                Order = 1, ProjectEvent = true, DateLabel = "R7" });
            seed.Normalize();
            left.Save(seed);
            var setup = new ArchiveExchange(left, seed);
            setup.Create(path, "");
            right.Save(ArchiveJson.Copy(setup.Result));
            var old = ArchiveFile.Read(path);
            var a = left.Load();
            var b = right.Load();
            var task = a.PlannerTasks.Single();
            check(Read(path).Format == 1 && task.Text == "校对目录" && task.Tags != null &&
                task.Tags.Select(t => t.Text).SequenceEqual(new[] { "五一前", "R7" }) &&
                a.Archive.Basis.Tasks.Single().Tags == null &&
                File.Exists(Path.Combine(folder, "a", "notes.before-tags.json")),
                "旧本机数据升级时补足两类标签，保留原始文件及旧版同步基线");

            var restored = new Persistence(Path.Combine(folder, "restore"));
            new ArchiveExchange(restored, restored.Load()).Restore(path, old, "", prompt => true);
            check(MemoTag.Same(restored.Load().PlannerTasks.Single().Tags, task.Tags) &&
                ArchiveFile.Read(path).SequenceEqual(old), "还原旧存档也能升级标签且不改动来源");

            new TaskService(a).SetTags(task, new List<MemoTag>());
            left.Save(a);
            new TaskService(b).Rename(b.PlannerTasks.Single(), "重新校对目录");
            right.Save(b);
            Sync(right, path); Sync(left, path); Sync(right, path);
            task = right.Load().PlannerTasks.Single();
            var doc = Read(path);
            check(doc.Format == 2 && task.Text == "重新校对目录" && task.Tags != null && task.Tags.Count == 0 &&
                task.DateLabel == "R7" && MemoTag.Read(task).Count == 0 && doc.Data.Tasks.Single().Tags.Count == 0,
                "另一端先升级并重命名，随后清空的标签不会被旧角标或自动补全复活");

            new ArchiveExchange(restored, restored.Load()).Restore(path, ArchiveFile.Read(path), "", prompt => true);
            check(restored.Load().PlannerTasks.Single().Tags.Count == 0, "显式清空标签还原后仍为空");

            a = left.Load();
            a.PlannerTasks.Single().Tags = new List<MemoTag> {
                new MemoTag("time", "五一前") { LinkedDue = "2030-04-30" },
                new MemoTag("time", "第二季度"), new MemoTag("node", "R8")
            };
            left.Save(a); Sync(left, path); Sync(right, path);
            a = left.Load(); b = right.Load();
            new TaskService(a).SetDeadline(a.PlannerTasks.Single(), new DateTime(2030, 5, 15));
            task = b.PlannerTasks.Single();
            var tags = MemoTag.CopyOf(task.Tags);
            tags.Last().Hidden = true;
            new TaskService(b).SetTags(task, tags);
            left.Save(a); right.Save(b);
            Sync(left, path); Sync(right, path); Sync(left, path);
            task = left.Load().PlannerTasks.Single();
            var stable = ArchiveFile.Read(path);
            Sync(right, path); Sync(left, path);
            check(task.DueOn == "2030-05-15" && task.Tags.Count == 2 && task.Tags[0].Text == "第二季度" &&
                task.Tags[1].Hidden && task.Tags[1].Text == "R8" && ArchiveJson.Same(task, right.Load().PlannerTasks.Single()) &&
                ArchiveFile.Read(path).SequenceEqual(stable), "异地改期和隐藏节点能并存，仅清理旧日期的联动标签，重复同步不重写");

            var draftPath = Path.Combine(folder, "draft.niuma");
            var drafts = new NoteStore();
            drafts.CreateBlank(); drafts.Normalize();
            var draft = drafts.Notes.Single().Drafts.Single();
            draft.Text = "校对清单"; draft.Track();
            draft.Tags = new List<MemoTag> { new MemoTag("node", "B8") { Hidden = true } };
            new ArchiveExchange(left, drafts).Export(draftPath, "");
            doc = Read(draftPath);
            check(doc.Format == 2 && MemoTag.Same(draft.Tags, doc.Data.Notes.Single().Drafts.Single().Tags),
                "只有草稿含标签时也写入新版备份并保留隐藏状态");

            doc.Data.Notes.Single().Drafts.Single().Tags.Add(new MemoTag("node", "b8"));
            var invalid = Path.Combine(folder, "invalid.niuma");
            ArchiveFile.Write(invalid, ArchiveJson.Bytes(doc), "", null);
            bool rejected = false;
            try { Read(invalid); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "导入前拦截同类别重名标签");
        }
    }
}
