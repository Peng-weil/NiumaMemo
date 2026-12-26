using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LightNote
{
    // A card's snippet and destination must come from the same hit. The caller
    // supplies just the tasks belonging to this note, including archived ones.
    internal sealed class NoteLookup
    {
        internal string Preview;
        internal int Pending;
        internal PlannerTask Task;
        internal string StageId;
        internal bool InNote;
        internal int DraftIndex = -1;

        internal static NoteLookup Find(Note note, IEnumerable<PlannerTask> tasks, string term, DateTime day)
        {
            term = (term ?? "").Trim();
            var active = new List<PlannerTask>();
            var other = new List<PlannerTask>();
            foreach (var task in tasks ?? Enumerable.Empty<PlannerTask>())
            {
                if (task == null || String.IsNullOrWhiteSpace(task.Text)) continue;
                (Planner.IsPending(task, day) ? active : other).Add(task);
            }

            bool writing = note.View == "note" || !String.IsNullOrEmpty(note.JournalDate);
            if (term.Length > 0)
            {
                var hit = (writing ? Body(note, term) : null) ?? Tasks(active, term) ??
                    Draft(note, term) ?? (writing ? null : Body(note, term)) ?? Tasks(other, term);
                if (hit != null) { hit.Pending = active.Count; return hit; }
                if (Snippet(note.DisplayTitle, term) == null && DateHit(note.JournalDate, term) == null &&
                    DateHit(note.Created, term) == null) return null;
            }

            // A normal click or a name/date match should reopen the last view.
            var bodyHit = Body(note, "");
            string body = bodyHit == null ? null : bodyHit.Preview;
            string preview = writing ? body : null;
            if (preview == null && active.Count > 0)
                preview = "任务  " + Snippet(active.OrderBy(t => t.Order).First().Text, "");
            if (preview == null)
            {
                var draft = Draft(note, "");
                preview = draft == null ? body : draft.Preview;
            }
            if (preview == null && other.Count > 0)
            {
                var task = other[0];
                string kind = task.Done || Planner.DoneOn(task, day) ? "已完成" :
                    task.ScheduleStart > day.Date ? "未开始" : "重复任务";
                preview = kind + "  " + Snippet(task.Text, "");
            }
            return new NoteLookup { Preview = preview ?? "空白便签", Pending = active.Count };
        }

        static NoteLookup Body(Note note, string term)
        {
            string text = Snippet(note.Markdown ?? note.Body, term);
            if (text == null && note.Markdown == null && note.Tasks != null)
            {
                foreach (var item in note.Tasks)
                    if (item != null && (text = Snippet(item.Text, term)) != null) break;
            }
            return text == null ? null : new NoteLookup { Preview = text, InNote = true };
        }

        static NoteLookup Draft(Note note, string term)
        {
            if (note.Drafts == null) return null;
            for (int i = 0; i < note.Drafts.Count; i++)
            {
                var draft = note.Drafts[i];
                if (draft == null || String.IsNullOrWhiteSpace(draft.Text)) continue;
                string text = Snippet(draft.Text, term) ?? WithTitle(TagHit(draft.Tags, term) ?? DateHit(draft.DueOn, term), draft.Text);
                if (text != null) return new NoteLookup { Preview = "草稿  " + text, DraftIndex = i };
            }
            return null;
        }

        static string TagHit(List<MemoTag> tags, string term)
        { return tags == null ? null : tags.Select(t => Snippet(t.Text, term)).FirstOrDefault(s => s != null); }

        static NoteLookup Tasks(IEnumerable<PlannerTask> tasks, string term)
        {
            foreach (var task in tasks)
            {
                string due = task.MonthOnly && task.DueDate.HasValue ?
                    Snippet(TaskRecognition.MonthText(task.DueDate.Value), term) ?? Snippet(task.DueOn.Substring(0, 7), term) :
                    DateHit(task.DueOn, term);
                string text = Snippet(task.Text, term) ?? WithTitle(TagHit(MemoTag.Read(task), term) ??
                    Snippet(task.Metric, term) ?? due ?? DateHit(task.CompletedOn, term), task.Text);
                if (text != null) return new NoteLookup { Task = task, Preview = (task.Done ? "已完成  " : "任务  ") + text };
                if (!task.HasStages) continue;
                foreach (var stage in task.Stages)
                {
                    if (stage == null) continue;
                    text = Snippet(stage.Text, term) ?? WithTitle(Snippet(stage.DateLabel, term) ??
                        DateHit(stage.DueOn, term) ?? DateHit(stage.CompletedOn, term), stage.Text);
                    if (text != null) return new NoteLookup { Task = task, StageId = stage.Id, Preview = "阶段  " + text };
                }
            }
            return null;
        }

        static string WithTitle(string hit, string title)
        {
            return hit == null ? null : hit + " · " + Snippet(title, "");
        }

        static string DateHit(string key, string term)
        {
            // A lone digit in a project name or stage number must not select
            // the first item whose deadline happens to contain that digit.
            if (String.IsNullOrWhiteSpace(key) || term.Length < 2 || !Char.IsDigit(term[0])) return null;
            if (term.All(Char.IsDigit)) return term.Length == 4 && key.StartsWith(term, StringComparison.Ordinal) ? key : null;
            if (key.StartsWith(term, StringComparison.Ordinal) || key.EndsWith("-" + term, StringComparison.Ordinal)) return key;
            DateTime date;
            if (!DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return null;
            if (term.Contains("月") || term.Contains("年"))
            {
                string display = date.ToString("yyyy年M月d日", CultureInfo.InvariantCulture);
                return display.StartsWith(term, StringComparison.Ordinal) ||
                    date.ToString("M月d日", CultureInfo.InvariantCulture).StartsWith(term, StringComparison.Ordinal) ? display : null;
            }
            char separator = term.Contains("/") ? '/' : term.Contains("-") ? '-' : '.';
            string padded = key.Replace('-', separator);
            if (padded.StartsWith(term, StringComparison.Ordinal) || padded.EndsWith(separator + term, StringComparison.Ordinal)) return padded;
            string compact = date.ToString("yyyy-M-d", CultureInfo.InvariantCulture).Replace('-', separator);
            return compact.StartsWith(term, StringComparison.Ordinal) || compact.EndsWith(separator + term, StringComparison.Ordinal) ? compact : null;
        }

        static string Snippet(string text, string term)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            int index = text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase);
            if (index < 0) return null;
            int start = Math.Max(0, index - 12), end = Math.Min(text.Length, start + 180);
            if (start > 0 && Char.IsLowSurrogate(text[start])) start--;
            if (end < text.Length && Char.IsHighSurrogate(text[end - 1])) end--;
            return (start > 0 ? "…" : "") + text.Substring(start, end - start).Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
