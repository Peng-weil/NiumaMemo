using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LightNote
{
    internal delegate bool ArchiveChoice(string subject, string field, string local, string incoming);

    // Three-way comparison against this computer's last successful exchange, never the wall clock.
    internal sealed class ArchiveMerge
    {
        readonly ArchiveContents basis, local, file;
        readonly ArchiveChoice choose;
        readonly HashSet<string> removed;
        internal List<string> Removed { get { return removed.OrderBy(x => x, StringComparer.Ordinal).ToList(); } }

        internal ArchiveMerge(ArchiveContents before, ArchiveContents here, ArchiveDocument incoming, ArchiveChoice choice)
        {
            basis = before == null ? new ArchiveContents() : before.ForMerge();
            local = before == null && here.InitialBlank && incoming.Data.Notes.Any(n => !n.Trashed && String.IsNullOrEmpty(n.JournalDate))
                ? new ArchiveContents() : CompareProjectLinks(here.ForMerge());
            file = CompareProjectLinks(incoming.Data.ForMerge());
            choose = choice;
            removed = new HashSet<string>(incoming.Removed);
        }

        List<T> MergeRows<T>(string prefix, List<T> old, List<T> here, List<T> there, Func<T,string> key,
            Func<T,string> name, Func<T,string> describe, Func<T,T,T,T> combine) where T:class
        {
            var result = new List<T>();
            var b = old.ToDictionary(key); var a = here.ToDictionary(key); var c = there.ToDictionary(key);
            // Archive order for existing entries, then new local entries. Duplicate titles are legitimate.
            foreach (string id in there.Select(key).Concat(here.Select(key)).Concat(old.Select(key)).Distinct())
            {
                T original, left, right, value;
                b.TryGetValue(id, out original); a.TryGetValue(id, out left); c.TryGetValue(id, out right);
                string token = prefix + id;
                if (original != null && right == null && !removed.Contains(token))
                    throw new InvalidDataException("存档缺少记录且没有删除标记，已停止同步。请使用完整的存档。");
                if (left == null && right == null) value = null;
                else if (original == null && left != null && right == null && removed.Contains(token))
                    value = choose(name(left), "存档中曾删除此项", describe(left), "保持删除") ? null : left;
                else if (ArchiveJson.Same(left, right) || ArchiveJson.Same(original, left)) value = right;
                else if (ArchiveJson.Same(original, right)) value = left;
                else if (original == null || left == null || right == null)
                    value = choose(name(left ?? right), original == null ? "首次合并 · 两个版本" : "一边删除，另一边修改",
                        left == null ? "已删除" : describe(left), right == null ? "已删除" : describe(right)) ? right : left;
                else value = combine(original, left, right);
                if (value == null) removed.Add(token);
                else { removed.Remove(token); result.Add(ArchiveJson.Copy(value)); }
            }
            return result;
        }

        static string TagLines(List<MemoTag> tags)
        {
            return tags == null || tags.Count == 0 ? "" : "\n" + TaskMerge.TagText(tags);
        }
        static string TaskText(PlannerTask t)
        {
            return t.Text + (t.DueOn == null ? "" : "\n截止日期 " +
                (t.MonthOnly && t.DueDate.HasValue ? TaskRecognition.MonthText(t.DueDate.Value) : t.DueOn)) +
                TagLines(MemoTag.Read(t)) +
                (t.Done ? "\n已完成 " + t.CompletedOn : "") + RepeatText(t.Repeat, t.ScheduleFrom ?? t.CreatedOn) +
                CheckInText(t) +
                (t.HasStages ? "\n" + String.Join("\n", t.Stages.Select(s => (s.Done ? "✓ " : "· ") + s.Text + "  " + s.DueOn)) : "");
        }
        static string CheckInText(PlannerTask task)
        {
            if (task.CompletedDays == null) return "";
            return String.Concat(task.CompletedDays.OrderByDescending(d => d, StringComparer.Ordinal).Select(d => {
                var plan = Recurrence.PlannedDay(task, d);
                return "\n完成于 " + d + (plan == d ? "" : "（原定 " + plan + "）");
            }));
        }
        static string Label(ArchiveContents source, string field, string value)
        {
            if (field == "所属项目") return source.Projects.Where(p => p.Id == value).Select(p => p.Name).FirstOrDefault() ?? value;
            if (field == "所属便签") return source.Notes.Where(n => n.Id == value).Select(n => n.Title).FirstOrDefault() ?? value;
            return value;
        }
        PlannerTask Task(PlannerTask b, PlannerTask a, PlannerTask c)
        {
            return TaskMerge.Combine(b, a, c, (field, l, r) =>
                choose(a.Text, field, Label(local, field, l), Label(file, field, r)));
        }
        T Field<T>(string subject, string title, T b, T a, T c, Func<T,string> show)
        {
            if (ArchiveJson.Same(a, c) || ArchiveJson.Same(b, a)) return c;
            if (ArchiveJson.Same(b, c)) return a;
            return choose(subject, title, show(a), show(c)) ? c : a;
        }
        Project MergeProject(Project b, Project a, Project c)
        {
            string[] colors = { "蓝色", "橙色", "青色", "灰色", "紫色", "玫红", "绿色", "靛蓝" };
            return new Project { Id = a.Id,
                Name = Field(b.Name, "项目名称", b.Name, a.Name, c.Name, x => x),
                Color = Field(b.Name, "项目颜色", b.Color, a.Color, c.Color, x => colors[x]) };
        }
        static string RepeatText(string rule, string start)
        {
            return rule == null ? "" : "\n" + WorkDates.RuleLabel(rule) + (start == null ? "" : "（从 " + start + " 起）");
        }
        static string Drafts(List<TaskDraft> items)
        {
            string s = String.Join("\n", items.Select(d => (d.Text + " " + d.DueOn).Trim() +
                RepeatText(d.Repeat, d.ScheduleFrom) + TagLines(d.Tags)));
            return String.IsNullOrEmpty(s) ? "空白草稿" : s;
        }
        static string NoteText(ArchiveNote n)
        {
            return n.Title + (n.Trashed ? "（回收站）" : "") + "\n" + n.Markdown + "\n" + Drafts(n.Drafts);
        }
        List<TaskDraft> MergeDrafts(ArchiveNote b, ArchiveNote a, ArchiveNote c)
        {
            // The empty composer row has no ID. Independently typed drafts do, so
            // keep both without asking the user to discard an entire input list.
            if (ArchiveJson.Same(a.Drafts, c.Drafts) || ArchiveJson.Same(b.Drafts, a.Drafts)) return c.Drafts;
            if (ArchiveJson.Same(b.Drafts, c.Drafts)) return a.Drafts;
            var sets = new[] { b.Drafts, a.Drafts, c.Drafts };
            if (sets.Any(rows => rows.Any(d => d.CommitId == null && !ArchiveJson.Same(d, new TaskDraft())) ||
                rows.Where(d => d.CommitId != null).GroupBy(d => d.CommitId).Any(g => g.Count() > 1)))
                return Field(b.Title, "输入框草稿", b.Drafts, a.Drafts, c.Drafts, Drafts);
            var maps = sets.Select(rows => rows.Where(d => d.CommitId != null).ToDictionary(d => d.CommitId)).ToList();
            var result = new List<TaskDraft>();
            Func<TaskDraft,string> display = d => d == null ? "已移出输入框" : Drafts(new List<TaskDraft> { d });
            foreach (var id in c.Drafts.Concat(a.Drafts).Select(d => d.CommitId).Where(id => id != null).Distinct())
            {
                TaskDraft previous, left, right;
                maps[0].TryGetValue(id, out previous); maps[1].TryGetValue(id, out left); maps[2].TryGetValue(id, out right);
                var value = Field(b.Title, "输入框草稿", previous, left, right, display);
                if (value != null) result.Add(value);
            }
            if (result.Count == 0) result.Add(new TaskDraft());
            return result;
        }
        ArchiveNote MergeNote(ArchiveNote b, ArchiveNote a, ArchiveNote c)
        {
            var n = ArchiveJson.Copy(a);
            n.Title = Field(b.Title, "便签名称", b.Title, a.Title, c.Title, x => x);
            n.JournalDate = Field(b.Title, "日志归属", b.JournalDate, a.JournalDate, c.JournalDate, x => x ?? "普通便签");
            n.Trashed = Field(b.Title, "回收站", b.Trashed, a.Trashed, c.Trashed, x => x ? "移入回收站" : "保留便签");
            n.Drafts = MergeDrafts(b, a, c);
            // Rich text offsets belong to the exact text they describe.
            var text = Field(b.Title, "笔记内容与格式",
                new[] { b.Markdown, b.RichText }, new[] { a.Markdown, a.RichText }, new[] { c.Markdown, c.RichText },
                x => String.IsNullOrEmpty(x[0]) ? "空笔记" : x[0]);
            n.Markdown = text[0]; n.RichText = text[1];
            return n;
        }
        void CheckTrash(ArchiveContents data)
        {
            foreach (var b in basis.Notes.Where(n => !n.Trashed))
            {
                var a = local.Notes.FirstOrDefault(x => x.Id == b.Id);
                var c = file.Notes.FirstOrDefault(x => x.Id == b.Id);
                if (a == null || c == null || a.Trashed == c.Trashed) continue;
                var other = a.Trashed ? file : local;
                if (ArchiveJson.Same(b, a.Trashed ? c : a) &&
                    ArchiveJson.Same(basis.Tasks.Where(t => t.NoteId == b.Id).ToList(), other.Tasks.Where(t => t.NoteId == b.Id).ToList())) continue;
                var target = data.Notes.Single(n => n.Id == b.Id);
                target.Trashed = choose(b.Title, "移入回收站时另一边有修改，合并后的内容会一并保留",
                    a.Trashed ? "移入回收站" : "保留在便签列表", c.Trashed ? "移入回收站" : "保留在便签列表") ? c.Trashed : a.Trashed;
            }
        }
        // RemoveProject clears links as a side effect. Undo only that side effect on
        // detached comparison copies, then apply the project decision once to the
        // merged records. A move to a different project is still a real edit.
        ArchiveContents CompareProjectLinks(ArchiveContents side)
        {
            var deleted = new HashSet<string>(basis.Projects.Select(p => p.Id));
            deleted.ExceptWith(side.Projects.Select(p => p.Id));
            if (deleted.Count == 0) return side;
            var copy = ArchiveJson.Copy(side);
            var tasks = basis.Tasks.Where(t => deleted.Contains(t.ProjectId)).ToDictionary(t => t.Id);
            foreach (var task in copy.Tasks.Where(t => t.ProjectId == null))
            {
                PlannerTask previous;
                if (tasks.TryGetValue(task.Id, out previous)) task.ProjectId = previous.ProjectId;
            }
            var notes = basis.Notes.ToDictionary(n => n.Id);
            foreach (var note in copy.Notes)
            {
                ArchiveNote previous;
                if (!notes.TryGetValue(note.Id, out previous)) continue;
                for (int i = 0; i < note.Drafts.Count; i++)
                {
                    var d = note.Drafts[i];
                    // Deleting a project releases a blank row's selection. Older
                    // versions kept ProjectChosen set even on those blank rows.
                    if (d.ProjectId != null || (!d.ProjectChosen && !String.IsNullOrWhiteSpace(d.Text))) continue;
                    // Only blank rows have no identity. Compare those in place.
                    var old = d.CommitId == null ? previous.Drafts.ElementAtOrDefault(i) :
                        previous.Drafts.FirstOrDefault(row => row.CommitId == d.CommitId);
                    if (old == null || old.CommitId != d.CommitId || !deleted.Contains(old.ProjectId)) continue;
                    d.ProjectId = old.ProjectId;
                    d.ProjectChosen = old.ProjectChosen;
                }
            }
            return copy;
        }
        bool HasNewLinks(ArchiveContents data, string id)
        {
            var oldTasks = new HashSet<string>(basis.Tasks.Where(t => t.ProjectId == id).Select(t => t.Id));
            if (data.Tasks.Any(t => t.ProjectId == id && !oldTasks.Contains(t.Id))) return true;
            var notes = basis.Notes.ToDictionary(n => n.Id);
            foreach (var note in data.Notes.Where(n => n.Drafts.Any(d => d.ProjectId == id)))
            {
                ArchiveNote previous;
                if (!notes.TryGetValue(note.Id, out previous)) return true;
                var links = previous.Drafts.Where(d => d.ProjectId == id).Select(d => d.CommitId).ToList();
                if (note.Drafts.Any(d => d.ProjectId == id && !links.Remove(d.CommitId))) return true;
            }
            return false;
        }
        void CheckProjects(ArchiveContents data)
        {
            var drafts = data.Notes.SelectMany(n => n.Drafts).ToList();
            var refs = data.Tasks.Select(t => t.ProjectId).Concat(drafts.Select(d => d.ProjectId)).Where(x => x != null).Distinct().ToList();
            foreach (var id in refs.Where(id => !data.Projects.Any(p => p.Id == id)))
            {
                var a = local.Projects.FirstOrDefault(p => p.Id == id);
                var c = file.Projects.FirstOrDefault(p => p.Id == id);
                var old = basis.Projects.FirstOrDefault(p => p.Id == id);
                ArchiveContents.Need(old != null || a != null || c != null);
                Project selected = null;
                // An edited project or a previously deleted ID already went through
                // the choice in MergeRows. Only new links to an unchanged project
                // require a separate decision here.
                if (old != null && ArchiveJson.Same(old, a ?? c) && HasNewLinks(data, id))
                    selected = choose(old.Name, "项目已被删除，另一边又新增了关联",
                        a == null ? "删除项目，任务改为未分类" : "保留项目和分类",
                        c == null ? "删除项目，任务改为未分类" : "保留项目和分类") ? c : a;
                if (selected == null)
                {
                    foreach (var t in data.Tasks.Where(t => t.ProjectId == id)) t.ProjectId = null;
                    foreach (var d in drafts.Where(d => d.ProjectId == id)) Project.Detach(d);
                }
                else { data.Projects.Add(ArchiveJson.Copy(selected)); removed.Remove("p:" + id); }
            }
            // Same name on independent devices need not mean the same project. Never reassign its tasks.
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in data.Projects)
            {
                string name = p.Name; int i = 2;
                while (!used.Add(p.Name))
                {
                    var s = new System.Globalization.StringInfo(name);
                    p.Name = s.SubstringByTextElements(0, Math.Min(17, s.LengthInTextElements)) + " (" + i++ + ")";
                }
            }
        }
        internal ArchiveContents Run()
        {
            var data = new ArchiveContents();
            data.Notes = MergeRows("n:", basis.Notes, local.Notes, file.Notes, n => n.Id, n => n.Title, NoteText, MergeNote);
            data.Projects = MergeRows("p:", basis.Projects, local.Projects, file.Projects, p => p.Id, p => p.Name, p => p.Name, MergeProject);
            data.Tasks = MergeRows("t:", basis.Tasks, local.Tasks, file.Tasks, t => t.Id, t => t.Text, TaskText, Task);
            CheckTrash(data); CheckProjects(data); data.Validate();
            return data;
        }
    }
}
