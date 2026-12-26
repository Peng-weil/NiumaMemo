using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace LightNote
{
    [DataContract]
    public sealed class PlannerTask
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string NoteId = "";
        [DataMember(EmitDefaultValue = false)] public string ProjectId;
        [DataMember] public string Text = "";
        [DataMember] public string CreatedOn = Planner.DateKey(DateTime.Today);
        [DataMember(EmitDefaultValue = false)] public string DueOn;
        [DataMember(EmitDefaultValue = false)] public string OriginalText;
        [DataMember(EmitDefaultValue = false)] public string DateLabel;
        [DataMember(EmitDefaultValue = false)] internal List<MemoTag> Tags;
        [DataMember(EmitDefaultValue = false)] public string Metric;
        [DataMember(EmitDefaultValue = false)] public bool Tentative;
        [DataMember(EmitDefaultValue = false)] public bool MonthOnly;
        [DataMember(EmitDefaultValue = false)] public bool ProjectEvent;
        [DataMember] public bool Done;
        [DataMember] public long Order;
        [DataMember(EmitDefaultValue = false)] public string CompletedOn;
        [DataMember(EmitDefaultValue = false)] public string Repeat;
        // Changing a schedule starts a new pending interval without rewriting the
        // original creation date or earlier ticks on the calendar.
        [DataMember(EmitDefaultValue = false)] public string ScheduleFrom;
        [DataMember(EmitDefaultValue = false)] public List<string> CompletedDays;
        // Sparse exceptions only. CompletedDays remains the actual history.
        // Keys are actual days and values are the scheduled days they satisfied.
        [DataMember(EmitDefaultValue = false)] public Dictionary<string,string> CompletedFor;
        [DataMember(EmitDefaultValue = false)] public List<PlanStage> Stages;
        public bool HasStages { get { return Stages != null && Stages.Count > 0; } }
        public PlanStage NextStage { get { return HasStages ? Stages.FirstOrDefault(s => !s.Done) : null; } }
        // Older versions allowed closing a plan without ticking all its stages.
        // Preserve that explicit decision until the user reopens the plan.
        internal bool ClosedEarly { get { return Done && NextStage != null; } }
        internal string StageCompletionDate
        {
            get
            {
                // Stage order is by deadline, not by the date a stage was ticked.
                return HasStages && NextStage == null ? Stages.Max(s => s.CompletedOn) : null;
            }
        }
        internal void RefreshStageCompletion()
        {
            if (!HasStages) return;
            CompletedOn = StageCompletionDate;
            Done = CompletedOn != null;
        }
        public DateTime? ActionDate
        {
            get
            {
                PlanStage next = NextStage;
                DateTime? due = DueDate;
                if (next == null) return due;
                DateTime? stage = next.DueDate;
                return stage.HasValue && (!due.HasValue || stage.Value < due.Value) ? stage : due;
            }
        }
        public DateTime StartDate { get { DateTime date; return Planner.TryDate(CreatedOn, DateTime.Today, out date) ? date : DateTime.Today; } }
        public DateTime ScheduleStart
        {
            get
            {
                DateTime start = StartDate, date;
                return !String.IsNullOrEmpty(ScheduleFrom) && Planner.TryDate(ScheduleFrom, start, out date) && date > start ? date : start;
            }
        }
        public DateTime? DueDate { get { DateTime date; return Planner.TryDate(DueOn, StartDate, out date) ? (DateTime?)date : null; } }
        public void Normalize()
        {
            if (String.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("N");
            Text = Text ?? ""; NoteId = NoteId ?? ""; CreatedOn = Planner.DateKey(StartDate);
            if (!MemoTag.Valid(Tags)) throw new SerializationException("任务标签格式有误。");
            if (Stages != null)
            {
                Stages.RemoveAll(s => s == null);
                var ids = new HashSet<string>();
                foreach (PlanStage stage in Stages) stage.Normalize(ids);
                if (Stages.Count == 0) Stages = null;
            }
            DateTime? date = DueDate; DueOn = date.HasValue ? Planner.DateKey(date.Value) : null;
            if (!date.HasValue)
            {
                if (!ProjectEvent) DateLabel = LocalTaskParser.WorkLabel(DateLabel);
                Tentative = MonthOnly = false;
            }
            if (MonthOnly && date.HasValue) Tentative = true;
            if (DateLabel == null) ProjectEvent = false;
            if (HasStages || date.HasValue || !Planner.IsRepeat(Repeat)) Repeat = null;
            if (ScheduleFrom != null) ScheduleFrom = Planner.DateKey(ScheduleStart);
            if (CompletedDays != null)
            {
                DateTime parsed;
                CompletedDays = CompletedDays.Where(key => DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)).Distinct().ToList();
                if (CompletedDays.Count == 0) CompletedDays = null;
            }
            if (CompletedFor != null)
            {
                if (Repeat == null || CompletedDays == null) CompletedFor = null;
                else
                {
                    var actual = new HashSet<string>(CompletedDays);
                    DateTime planned;
                    foreach (var pair in CompletedFor.ToArray())
                        if (!actual.Contains(pair.Key) || pair.Key == pair.Value ||
                            !DateTime.TryParseExact(pair.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out planned))
                            CompletedFor.Remove(pair.Key);
                    if (CompletedFor.Count == 0) CompletedFor = null;
                }
            }
            // Backfill old plans waiting for the extra, manual final tick.
            if (!Done) RefreshStageCompletion();
            if (!Done) CompletedOn = null;
            else
            {
                DateTime finished;
                CompletedOn = Planner.DateKey(Planner.TryDate(CompletedOn, StartDate, out finished) ? finished : ScheduleStart);
                if (Repeat != null) Planner.ArchiveCompletion(this);
            }
        }
    }

    public static class Planner
    {
        internal static string FormatDate(DateTime day, string format)
        { return day.ToString(format, CultureInfo.InvariantCulture); }
        public static string DateKey(DateTime day) { return FormatDate(day, "yyyy-MM-dd"); }
        public static bool TryDate(string text, DateTime reference, out DateTime date)
        {
            date = reference.Date; if (String.IsNullOrWhiteSpace(text)) return false; text = text.Trim();
            if (text == "今天") return true;
            if (text == "明天" || text == "后天")
            {
                int days = text == "明天" ? 1 : 2;
                if (date > DateTime.MaxValue.Date.AddDays(-days)) return false;
                date = date.AddDays(days); return true;
            }
            string[] full = { "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d", "yyyy.MM.dd", "yyyy.M.d", "yyyy年M月d日" };
            if (DateTime.TryParseExact(text, full, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) { date = date.Date; return true; }
            Match shortDate = Regex.Match(text, @"^(\d{1,2})(?:[./-]|月)(\d{1,2})日?$");
            if (shortDate.Success)
            {
                try { date = new DateTime(reference.Year, Int32.Parse(shortDate.Groups[1].Value), Int32.Parse(shortDate.Groups[2].Value)); return true; } catch (ArgumentOutOfRangeException) { return false; }
            }
            return false;
        }
        public static bool IsRepeat(string repeat)
        { return RepeatRule.Parse(repeat) != null; }
        static bool DoneOn(PlannerTask task, string key)
        {
            return (task.Done && task.CompletedOn == key) || (task.CompletedDays != null && task.CompletedDays.Contains(key));
        }
        public static bool DoneOn(PlannerTask task, DateTime day) { return DoneOn(task, DateKey(day)); }
        public static bool IsPending(PlannerTask task, DateTime day)
        {
            if (task.Done || String.IsNullOrWhiteSpace(task.Text)) return false;
            if (task.Repeat != null) return Recurrence.IsPending(task, day);
            if (day.Date < task.ScheduleStart) return false;
            return task.CompletedDays == null || !DoneOn(task, day);
        }
        public static List<PlannerTask> Daily(NoteStore store, DateTime day, string noteId = null)
        { return store.TasksFor(noteId).Where(t => !t.DueDate.HasValue && IsPending(t, day)).OrderBy(t => t.Order).ThenBy(t => t.StartDate).ToList(); }
        public static List<PlannerTask> LongTerm(NoteStore store, DateTime day, string noteId = null)
        { return store.TasksFor(noteId).Where(t => t.DueDate.HasValue && IsPending(t, day)).OrderBy(t => t.Order).ThenBy(t => t.DueDate).ThenBy(t => t.StartDate).ToList(); }
        public static List<PlannerTask> Completed(NoteStore store, DateTime day, string noteId = null)
        {
            string key = DateKey(day);
            return store.TasksFor(noteId).Where(t => DoneOn(t, key) && !String.IsNullOrWhiteSpace(t.Text)).OrderBy(t => t.Order).ToList();
        }
        public static string DueLabel(PlannerTask task, DateTime day)
        {
            if (task.Repeat != null) return WorkDates.RuleLabel(task.Repeat);
            if (!task.DueDate.HasValue) return task.ScheduleStart < day.Date ? "顺延 · " + FormatDate(task.ScheduleStart, "MM.dd") : "";
            DateTime due = task.DueDate.Value;
            if (task.MonthOnly) return "截止日期 " + TaskRecognition.MonthText(due);
            if (task.Tentative) return "截止日期 " + FormatDate(due, "yyyy.M.d");
            if (due < day.Date) return FormatDate(due, "MM.dd") + " · 逾期 " + (day.Date - due).Days + " 天";
            if (due == day.Date) return "今天截止";
            return FormatDate(due, due.Year == day.Year ? "MM.dd" : "yyyy.MM.dd") + " 截止";
        }
        // A routine is one record plus the dates that were actually checked off.
        // Neither startup nor skipped days create synthetic tasks.
        static void RecordDay(PlannerTask task, string key)
        {
            if (task.CompletedDays == null) task.CompletedDays = new List<string>();
            if (!task.CompletedDays.Contains(key)) task.CompletedDays.Add(key);
        }
        static void ForgetOccurrence(PlannerTask task, string actual)
        {
            if (task.CompletedFor == null) return;
            task.CompletedFor.Remove(actual);
            if (task.CompletedFor.Count == 0) task.CompletedFor = null;
        }
        internal static void RecordActual(PlannerTask task, DateTime actual, DateTime planned)
        {
            var key = DateKey(actual);
            if (!IsRepeat(task.Repeat))
            {
                task.Done = true;
                task.CompletedOn = key;
                return;
            }
            RecordDay(task, key);
            if (actual.Date == planned.Date) ForgetOccurrence(task, key);
            else
            {
                if (task.CompletedFor == null) task.CompletedFor = new Dictionary<string,string>();
                task.CompletedFor[key] = DateKey(planned);
            }
        }
        internal static void ArchiveCompletion(PlannerTask task)
        {
            if (task.Done && !String.IsNullOrEmpty(task.CompletedOn)) RecordDay(task, task.CompletedOn);
            task.Done = false;
            task.CompletedOn = null;
        }
        internal static bool CanToggleCompletion(PlannerTask task, bool done, DateTime day)
        {
            if (done) return !task.HasStages && IsPending(task, day);
            // Ticks from a former recurring schedule are separate from today's plan.
            return DoneOn(task, day) && (!task.HasStages || task.ClosedEarly || task.CompletedOn != DateKey(day));
        }
        public static void Complete(PlannerTask task, bool done, DateTime day)
        {
            if (!CanToggleCompletion(task, done, day)) return;
            string key = DateKey(day);
            if (done) RecordActual(task, day, day);
            else
            {
                if (task.CompletedDays != null && task.CompletedDays.Remove(key) && task.CompletedDays.Count == 0)
                    task.CompletedDays = null;
                ForgetOccurrence(task, key);
                if (task.CompletedOn == key) { task.Done = false; task.CompletedOn = null; }
            }
        }
        internal static Note JournalPage(NoteStore store, DateTime day, Note appearance)
        {
            string key = DateKey(day);
            var existing = store.Notes.FirstOrDefault(n => !n.Trashed && n.JournalDate == key);
            if (existing != null) return existing;
            // Browsing an empty day must not create a stored record.
            var page = new Note { JournalDate = key, Title = FormatDate(day, "yyyy.M.d") + " 日志", Markdown = "",
                Hidden = true, NewJournal = true, Theme = appearance.Theme, Font = appearance.Font,
                FontSize = appearance.FontSize, Bold = appearance.Bold };
            page.Normalize();
            return page;
        }
        public static bool HasDayMarker(NoteStore store, DateTime day, string noteId = null, string filter = null)
        {
            string key = DateKey(day);
            return (noteId == null && store.Notes.Any(n => !n.Trashed && n.JournalDate == key)) || store.TasksFor(noteId).Any(t =>
                Project.Matches(filter, t.ProjectId) && ((t.Repeat == null && t.CreatedOn == key) ||
                (!t.MonthOnly && t.DueOn == key) || DoneOn(t, key) ||
                Recurrence.CalendarMarker(t, day) ||
                (t.HasStages && t.Stages.Any(s => s.DueOn == key || s.CompletedOn == key))));
        }
    }
    public sealed class DoubleTabGesture
    {
        DateTime? first;
        public bool Press(DateTime now, bool repeated)
        {
            if (repeated) return false;
            if (first.HasValue && now >= first.Value && (now - first.Value).TotalMilliseconds <= 450) { first = null; return true; }
            first = now; return false;
        }
        public void Reset() { first = null; }
    }
}
