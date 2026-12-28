using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    internal enum WorkGroup { Daily, Soon, Later, Undated, Finished, Upcoming }

    // The horizon is a display rule only. Advancing the calendar never moves or copies a saved task.
    internal static class WorkDates
    {
        public const int Horizon = 7;
        // Sorting and the footer jump use the next unfinished stage, not just the parent date.
        internal static DateTime Deadline(PlannerTask task)
        {
            DateTime due = task.ActionDate.Value;
            return task.MonthOnly ? new DateTime(due.Year, due.Month, DateTime.DaysInMonth(due.Year, due.Month)) : due;
        }
        internal static IOrderedEnumerable<PlannerTask> ByDeadline(IEnumerable<PlannerTask> tasks)
        {
            return tasks.OrderBy(Deadline).ThenBy(t => t.MonthOnly).ThenBy(t => t.Tentative);
        }
        // The calendar still records exact days. The board also keeps completed
        // one-off tasks and plans in view until the user reopens or deletes them.
        // An exact tick from a former series retains its own date and controls.
        static string FinishedKey(PlannerTask task, string viewed)
        {
            if (Planner.DoneOn(task, viewed)) return viewed;
            return task.Done && !String.IsNullOrEmpty(task.CompletedOn) &&
                String.CompareOrdinal(task.CompletedOn, viewed) < 0 ? task.CompletedOn : null;
        }
        internal static DateTime? FinishedOn(PlannerTask task, DateTime day)
        {
            var key = FinishedKey(task, Planner.DateKey(day));
            DateTime actual;
            return Planner.TryDate(key, day, out actual) ? (DateTime?)actual : null;
        }
        internal static bool ShowsFinalCompletion(PlannerTask task, DateTime day)
        {
            return task.Done && task.CompletedOn != null && task.CompletedOn == FinishedKey(task, Planner.DateKey(day));
        }
        internal static DateTime? PreviousCheckIn(PlannerTask task, DateTime day)
        {
            if (task.Repeat == null || task.CompletedDays == null) return null;
            string key = Planner.DateKey(day), last = null;
            foreach (var date in task.CompletedDays)
                if (String.CompareOrdinal(date, key) < 0 && String.CompareOrdinal(date, last) > 0) last = date;
            DateTime previous;
            return Planner.TryDate(last, day, out previous) ? (DateTime?)previous : null;
        }
        public static WorkGroup Group(PlannerTask task, DateTime day)
        {
            if (FinishedKey(task, Planner.DateKey(day)) != null) return WorkGroup.Finished;
            DateTime? due = task.ActionDate;
            if (!due.HasValue) return task.Repeat == null ? WorkGroup.Undated : WorkGroup.Daily;
            if (task.MonthOnly && due.Value.Year == day.Year && due.Value.Month == day.Month) return WorkGroup.Soon;
            return (due.Value - day.Date).Days <= Horizon ? WorkGroup.Soon : WorkGroup.Later;
        }
        internal static string IntervalText(string rule)
        {
            var parsed = RepeatRule.Parse(rule);
            if (parsed == null) return "";
            string unit = parsed.Unit == "daily" ? "天" : parsed.Unit == "weekly" ? "周" :
                parsed.Unit == "monthly" ? "个月" : "年";
            return parsed.Interval.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + unit;
        }
        public static string RuleLabel(string rule)
        {
            var parsed = RepeatRule.Parse(rule);
            if (parsed == null) return "不重复";
            if (parsed.AfterCompletion) return "完成后 " + IntervalText(rule);
            string n = parsed.Interval == 1 ? "" : parsed.Interval.ToString(System.Globalization.CultureInfo.InvariantCulture);
            switch (parsed.Unit)
            {
                case "daily": return "每" + n + "天";
                case "monthly": return n == "" ? "每月" : "每" + n + "个月";
                case "yearly": return "每" + n + "年";
                default:
                    if (parsed.Interval == 1 && parsed.Days == "12345") return "周一至周五";
                    string week = "每" + n + "周";
                    if (parsed.Days.Length == 0) return week;
                    string selected = parsed.Days == "1234567" ? "周一至周日" :
                        String.Join("、", parsed.Days.Select(d => "周" + "一二三四五六日"[d - '1']));
                    return (parsed.Interval == 1 ? "每" : week + " · ") + selected;
            }
        }
        internal static string ShortRule(string rule)
        {
            var parsed = RepeatRule.Parse(rule);
            if (parsed != null && parsed.AfterCompletion) return "完成后" + IntervalText(rule).Replace(" ", "");
            if (parsed == null || parsed.Days.Length == 0) return RuleLabel(rule);
            if (parsed.Interval == 1 && parsed.Days == "12345") return "工作日";
            string week = RuleLabel(RepeatRule.Make("weekly", parsed.Interval));
            if (parsed.Days.Length + week.Length <= 6)
            {
                var selected = parsed.Days.Select(d => "一二三四五六日"[d - '1']);
                return week + String.Join(parsed.Interval == 1 && parsed.Days.Length == 2 ? "、" : "", selected);
            }
            if (week.Length + 2 <= 6) return week + parsed.Days.Length + "天";
            return week;
        }
        public static string Caption(DateTime due, DateTime day)
        {
            int distance = (due.Date - day.Date).Days;
            if (distance < 0) return "逾期 " + (-distance) + " 天";
            if (day.Date != DateTime.Today)
                return Planner.FormatDate(due, due.Year == day.Year ? "M月d日" : "yyyy.M.d");
            if (distance == 0) return "今天";
            if (distance == 1) return "明天";
            if (distance == 2) return "后天";
            return Planner.FormatDate(due, due.Year == day.Year ? "M月d日" : "yyyy.M.d");
        }
        public static Dictionary<WorkGroup, List<PlannerTask>> ForDay(NoteStore store, DateTime day, string filter = null, string noteId = null)
        {
            string key = Planner.DateKey(day);
            var finished = store.TasksFor(noteId).Where(t => !String.IsNullOrWhiteSpace(t.Text))
                .Select(t => new { Task = t, On = FinishedKey(t, key) }).Where(x => x.On != null)
                .OrderByDescending(x => x.On, StringComparer.Ordinal).ThenBy(x => x.Task.Order).Select(x => x.Task);
            var groups = new Dictionary<WorkGroup, List<PlannerTask>> {
                { WorkGroup.Daily, new List<PlannerTask>() },
                { WorkGroup.Soon, new List<PlannerTask>() },
                { WorkGroup.Later, new List<PlannerTask>() },
                { WorkGroup.Undated, new List<PlannerTask>() },
                { WorkGroup.Finished, finished.ToList() }
            };
            // The two lists share a stored order but only scheduled routines
            // belong in today's work. Keep existing records and order intact.
            foreach (var task in Planner.Daily(store, day, noteId)) groups[Group(task, day)].Add(task);
            var dated = Planner.LongTerm(store, day, noteId);
            var note = store.Notes.FirstOrDefault(n => n.Id == noteId);
            IEnumerable<PlannerTask> ordered = dated;
            if (note == null || !note.ManualDeadlineOrder) ordered = ByDeadline(dated);
            foreach (PlannerTask task in ordered) groups[Group(task, day)].Add(task);
            if (!String.IsNullOrEmpty(filter))
                foreach (var tasks in groups.Values) tasks.RemoveAll(t => !Project.Matches(filter, t.ProjectId));
            return groups;
        }
    }
}
