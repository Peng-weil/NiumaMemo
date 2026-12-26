using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    internal enum WorkGroup { Daily, Soon, Later, Finished }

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
        public static WorkGroup Group(PlannerTask task, DateTime day)
        {
            if (Planner.DoneOn(task, day)) return WorkGroup.Finished;
            DateTime? due = task.ActionDate;
            if (!due.HasValue) return WorkGroup.Daily;
            if (task.MonthOnly && due.Value.Year == day.Year && due.Value.Month == day.Month) return WorkGroup.Soon;
            return (due.Value - day.Date).Days <= Horizon ? WorkGroup.Soon : WorkGroup.Later;
        }
        public static string RuleLabel(string rule)
        { return rule == "daily" ? "每天" : rule == "weekdays" ? "周一至周五" : "不重复"; }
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
            var groups = new Dictionary<WorkGroup, List<PlannerTask>> {
                { WorkGroup.Daily, Planner.Daily(store, day, noteId) },
                { WorkGroup.Soon, new List<PlannerTask>() },
                { WorkGroup.Later, new List<PlannerTask>() },
                { WorkGroup.Finished, Planner.Completed(store, day, noteId) }
            };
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
