using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    // An actual day is a history entry. The occurrence it closes may be on a
    // different day. Never move the series start to make those dates match.
    internal sealed class CompletionDate
    {
        internal readonly PlannerTask Task;
        internal readonly DateTime? Original;
        internal readonly DateTime Today;
        readonly DateTime planned, start;
        readonly string repeat;
        readonly bool relative, everyDay;
        readonly string previous, following;
        readonly List<string> originalDays;
        readonly Dictionary<string, string> originalLinks;

        internal static bool SameSchedule(PlannerTask task, string rule, DateTime anchor)
        {
            var old = RepeatRule.Parse(task.Repeat);
            var next = RepeatRule.Parse(rule);
            return task.ScheduleStart == anchor.Date && old != null && next != null &&
                old.Interval == next.Interval && old.Unit == next.Unit && old.Days == next.Days;
        }

        internal static CompletionDate For(PlannerTask task, DateTime day, DateTime today)
        {
            if (task == null || task.HasStages) return null;
            day = task.Done ? WorkDates.FinishedOn(task, day) ?? day.Date : day.Date;
            var rule = RepeatRule.Parse(task.Repeat);
            bool done = Planner.DoneOn(task, day);
            if (rule == null)
            {
                // Historical ticks left after stopping a series must not finish the new task.
                if (done ? task.CompletedOn != Planner.DateKey(day) : !Planner.IsPending(task, day)) return null;
                return new CompletionDate(task, day, today, done, day, false);
            }
            DateTime? target;
            if (done)
            {
                DateTime date;
                if (!Planner.TryDate(Recurrence.PlannedDay(task, Planner.DateKey(day)), day, out date)) return null;
                target = date;
                // Quick ticks in older versions only stored the check-in day.
                // Derive the original due day before correcting a late tick.
                if (rule.AfterCompletion && date == day && day > DateTime.MinValue.Date)
                {
                    var due = Recurrence.Due(task, day.AddDays(-1));
                    if (due <= day) target = due;
                }
            }
            else target = rule.AfterCompletion ? Recurrence.Due(task, DateTime.MaxValue) : Recurrence.Next(task, day);
            return target.HasValue ? new CompletionDate(task, day, today, done, target.Value, rule.AfterCompletion) : null;
        }

        CompletionDate(PlannerTask task, DateTime day, DateTime today, bool done, DateTime target, bool rolling)
        {
            Task = task;
            Today = today.Date;
            if (done) Original = day;
            start = task.ScheduleStart;
            repeat = task.Repeat;
            relative = rolling;
            var rule = RepeatRule.Parse(repeat);
            everyDay = rule != null && !rolling && rule.Interval == 1 &&
                (rule.Unit == "daily" || rule.Days == "1234567");
            planned = target;
            if (task.CompletedDays == null) return;
            originalDays = new List<string>(task.CompletedDays);
            if (task.CompletedFor != null) originalLinks = new Dictionary<string,string>(task.CompletedFor);
            var key = Planner.DateKey(day);
            foreach (string tick in task.CompletedDays)
            {
                int order = done ? String.CompareOrdinal(tick, key) : -1;
                if (order < 0 && String.CompareOrdinal(tick, previous) > 0) previous = tick;
                if (order > 0 && (following == null || String.CompareOrdinal(tick, following) < 0)) following = tick;
            }
        }

        internal string Error(DateTime actual)
        {
            actual = actual.Date;
            if (actual > Today) return "完成日期不能晚于今天";
            if (Original == actual) return null;
            if (Planner.DoneOn(Task, actual)) return "这一天已经记过完成了";
            if (repeat != null && !relative && actual != planned && Recurrence.Previous(Task, actual) == actual)
            {
                if (Recurrence.OccurrenceDone(Task, actual)) return "这一天的任务已经提前完成了";
                if (Original.HasValue && !everyDay) return "这一天另有一期任务，请先取消原记录";
            }
            if (relative)
            {
                var key = Planner.DateKey(actual);
                if (previous != null && String.CompareOrdinal(key, previous) < 0)
                    return "请选择上次完成日 " + previous + " 之后的日期";
                if (following != null && String.CompareOrdinal(key, following) > 0)
                    return "请选择下次完成日 " + following + " 之前的日期";
            }
            return null;
        }

        internal bool Current()
        {
            return !Task.HasStages && Task.Repeat == repeat && Task.ScheduleStart == start &&
                (originalDays == null ? Task.CompletedDays == null :
                    Task.CompletedDays != null && originalDays.SequenceEqual(Task.CompletedDays)) &&
                (originalLinks == null ? Task.CompletedFor == null :
                    Task.CompletedFor != null && originalLinks.SequenceEqual(Task.CompletedFor)) &&
                (Original.HasValue ? Planner.DoneOn(Task, Original.Value) : !Task.Done);
        }

        DateTime Target(DateTime actual)
        {
            // A daily tick is for that calendar day, even when the user
            // enters yesterday's record while setting up a new routine.
            if (everyDay) return actual;
            if (repeat == null || relative || Original.HasValue) return planned;
            // Backfilling a scheduled day (especially yesterday on a daily
            // task) should not silently consume the next open occurrence.
            var before = Recurrence.Previous(Task, actual);
            if (before == actual && !Recurrence.OccurrenceDone(Task, actual)) return actual;
            if (actual >= Today) return planned;
            var after = Recurrence.Next(Task, actual);
            if (before.HasValue && !Recurrence.OccurrenceDone(Task, before.Value) &&
                (!after.HasValue || actual - before.Value < after.Value - actual)) return before.Value;
            return after ?? planned;
        }

        internal void Apply(PlannerTask task, DateTime actual)
        {
            var target = Target(actual);
            if (Original.HasValue) Planner.Complete(task, false, Original.Value);
            Planner.RecordActual(task, actual, target);
        }

        internal void Undo(DateTime actual)
        {
            if (repeat == null)
            {
                Planner.Complete(Task, false, actual);
                if (Original.HasValue) Planner.RecordActual(Task, Original.Value, planned);
                return;
            }
            // Restore the original order too, so a reverted edit won't show
            // up as a change in the next archive comparison.
            Task.CompletedDays = originalDays;
            Task.CompletedFor = originalLinks;
        }

        DateTime? Next(PlannerTask task)
        {
            return relative ? Recurrence.Due(task, DateTime.MaxValue) : Recurrence.Next(task, Today);
        }

        internal string Preview(DateTime actual)
        {
            if (repeat == null) return Original.HasValue ? "修改完成日期" : "记为已完成";
            // Use the exact same transition for hover, typing and saving.
            var sample = new PlannerTask { CreatedOn = Task.CreatedOn, ScheduleFrom = Task.ScheduleFrom,
                Repeat = repeat, CompletedDays = Task.CompletedDays == null ? null : new List<string>(Task.CompletedDays),
                CompletedFor = Task.CompletedFor == null ? null : new Dictionary<string,string>(Task.CompletedFor) };
            Apply(sample, actual);
            var next = Next(sample);
            string source = relative ? "按完成日" : "记作 " + Planner.FormatDate(Target(actual), "M.d");
            return source + (next.HasValue ? " · 下次 " + Planner.FormatDate(next.Value, "M.d") : "");
        }

        internal string Message(DateTime actual)
        {
            string text = Original.HasValue ? "改记为 " + Planner.FormatDate(actual, "M.d") :
                Planner.FormatDate(actual, "M.d") + " 已完成";
            var next = Next(Task);
            return text + (next.HasValue ? " · 下次 " + Planner.FormatDate(next.Value, "yyyy.M.d") : " · " + Task.Text);
        }
    }
}
