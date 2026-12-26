using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    // Calendar schedules always use the original start, including after a
    // short month. Completion-based schedules have just one outstanding date.
    internal static class Recurrence
    {
        internal static bool CalendarMarker(PlannerTask task, DateTime day)
        {
            var parsed = RepeatRule.Parse(task.Repeat);
            if (parsed == null) return false;
            if (parsed.AfterCompletion) return Due(task, parsed, day.Date) == day.Date;
            if (parsed.Interval == 1 && (parsed.Unit == "daily" || parsed.Days == "12345" || parsed.Days == "1234567"))
                return false;
            return Planner.IsPending(task, day);
        }

        // Return a signed offset to the nearest cycle boundary, including today.
        static int Align(int elapsed, int period, bool forward)
        {
            int remainder = elapsed % period;
            if (remainder < 0) remainder += period;
            return forward && remainder != 0 ? period - remainder : -remainder;
        }

        static int WeekOffset(RepeatRule rule, DateTime start, int elapsed, bool forward)
        {
            int period = rule.Interval * 7;
            if (rule.Days.Length == 0) return Align(elapsed, period, forward);

            // Monday = 0. If the start week has no selected days left, count
            // the following Monday as the first week, even for N-week cycles.
            int weekday = ((int)start.DayOfWeek + 6) % 7;
            int monday = -weekday;
            if (rule.Days[rule.Days.Length - 1] - '1' < weekday) monday += 7;
            int best = forward ? period : -period;
            foreach (char selected in rule.Days)
            {
                int first = monday + (selected - '1');
                int offset = Align(elapsed - first, period, forward);
                best = forward ? Math.Min(best, offset) : Math.Max(best, offset);
            }
            return best;
        }

        static DateTime? Find(RepeatRule rule, DateTime start, DateTime day, bool forward)
        {
            if (rule == null || (!forward && day < start)) return null;
            if (day < start) day = start;

            if (rule.Unit == "monthly" || rule.Unit == "yearly")
            {
                int period = rule.Unit == "monthly" ? rule.Interval : 12 * rule.Interval;
                int elapsed = (day.Year - start.Year) * 12 + day.Month - start.Month;
                int months = elapsed - elapsed % period;
                DateTime date = start.AddMonths(months);
                if (forward && date < day) months += period;
                else if (!forward && date > day) months -= period;
                else return date;
                if (months < 0 || months > (9999 - start.Year) * 12 + 12 - start.Month) return null;
                return start.AddMonths(months);
            }

            int days = (day - start).Days;
            int offset = rule.Unit == "daily" ? Align(days, rule.Interval, forward) :
                WeekOffset(rule, start, days, forward);
            if (offset < -days || offset > (DateTime.MaxValue.Date - day).Days) return null;
            return day.AddDays(offset);
        }

        internal static DateTime? Next(string rule, DateTime start, DateTime from)
        {
            var parsed = RepeatRule.Parse(rule);
            if (parsed != null && parsed.AfterCompletion && from.Date > start.Date) return null;
            return Find(parsed, start.Date, from.Date, true);
        }

        internal static DateTime? After(string rule, DateTime completed)
        {
            return After(RepeatRule.Parse(rule), completed.Date);
        }

        static DateTime? After(RepeatRule rule, DateTime completed)
        {
            if (rule == null || !rule.AfterCompletion || completed == DateTime.MaxValue.Date) return null;
            return Find(rule, completed, completed.AddDays(1), true);
        }

        internal static string PlannedDay(PlannerTask task, string actual)
        {
            string planned;
            return task.CompletedFor != null && task.CompletedFor.TryGetValue(actual, out planned) ? planned : actual;
        }

        internal static bool OccurrenceDone(PlannerTask task, DateTime planned)
        {
            if (task == null || task.CompletedDays == null) return false;
            string key = Planner.DateKey(planned);
            if (task.CompletedFor == null) return task.CompletedDays.Contains(key);
            return task.CompletedDays.Any(actual => PlannedDay(task, actual) == key);
        }

        // A rolling check-in can land on a different scheduled date after
        // switching to a fixed calendar. Don't offer two rows on the same day.
        static bool FixedDateTaken(PlannerTask task, DateTime date)
        {
            return OccurrenceDone(task, date) || (task.CompletedFor != null && Planner.DoneOn(task, date));
        }

        // A deliberately backdated first check-in can precede the schedule,
        // even by several intervals. Keep later cycles based on that actual
        // day, without admitting unrelated older check-ins from a past rule.
        static string HistoryStart(PlannerTask task, DateTime start)
        {
            var first = Planner.DateKey(start);
            if (task.CompletedFor == null) return first;
            var earliest = first;
            foreach (var pair in task.CompletedFor)
                if (String.CompareOrdinal(pair.Value, first) >= 0 && String.CompareOrdinal(pair.Key, earliest) < 0 &&
                    task.CompletedDays.Contains(pair.Key)) earliest = pair.Key;
            return earliest;
        }

        // Only the latest actual check-in through the given day anchors the
        // next due date. Dates are ISO keys, possibly unsorted after an edit.
        internal static DateTime? Due(PlannerTask task, DateTime on)
        {
            return task == null ? null : Due(task, RepeatRule.Parse(task.Repeat), on.Date);
        }

        static DateTime? Due(PlannerTask task, RepeatRule rule, DateTime through)
        {
            if (rule == null || !rule.AfterCompletion || task.Done) return null;
            DateTime start = task.ScheduleStart;
            if (task.CompletedDays == null) return start;
            string first = HistoryStart(task, start), end = Planner.DateKey(through), last = null;
            foreach (string key in task.CompletedDays)
                if (String.CompareOrdinal(PlannedDay(task, key), first) >= 0 && String.CompareOrdinal(key, end) <= 0 &&
                    String.CompareOrdinal(key, last) > 0) last = key;
            DateTime completed;
            if (last == null || !Planner.TryDate(last, start, out completed)) return start;
            return After(rule, completed);
        }

        // History can be viewed after a late check-in. That check-in closes
        // the whole interval, including its earlier overdue days.
        static DateTime? OpenDate(PlannerTask task, RepeatRule rule)
        { return Due(task, rule, DateTime.MaxValue.Date); }

        internal static bool IsPending(PlannerTask task, DateTime day)
        {
            var rule = RepeatRule.Parse(task.Repeat);
            if (rule == null) return false;
            if (rule.AfterCompletion) return OpenDate(task, rule) <= day.Date;
            // No need to scan future check-ins just to test this calendar day.
            return Find(rule, task.ScheduleStart, day.Date, true) == day.Date && !FixedDateTaken(task, day);
        }

        internal static DateTime? Next(PlannerTask task, DateTime from)
        {
            if (task == null || task.Done || task.Repeat == null) return null;
            var rule = RepeatRule.Parse(task.Repeat);
            if (rule != null && rule.AfterCompletion)
            {
                var due = OpenDate(task, rule);
                return due < from.Date ? from.Date : due;
            }
            DateTime start = task.ScheduleStart;
            DateTime? next = Find(rule, start, from.Date, true);
            if (!next.HasValue || !FixedDateTaken(task, next.Value)) return next;
            var completed = new HashSet<string>(task.CompletedDays);
            if (task.CompletedFor != null) completed.UnionWith(task.CompletedFor.Values);
            while (next.HasValue && completed.Contains(Planner.DateKey(next.Value)))
            {
                if (next.Value == DateTime.MaxValue.Date) return null;
                next = Find(rule, start, next.Value.AddDays(1), true);
            }
            return next;
        }

        // Most recent real due date, including one already checked off.
        internal static DateTime? Previous(PlannerTask task, DateTime through)
        {
            if (task == null || task.Repeat == null) return null;
            var rule = RepeatRule.Parse(task.Repeat);
            var start = task.ScheduleStart;
            if (rule == null || !rule.AfterCompletion) return Find(rule, start, through.Date, false);
            if (task.CompletedDays == null) return through.Date < start ? (DateTime?)null : start;
            var end = through.Date;
            var first = HistoryStart(task, start);
            foreach (string key in task.CompletedDays.OrderByDescending(k => k, StringComparer.Ordinal))
            {
                DateTime completed;
                if (String.CompareOrdinal(PlannedDay(task, key), first) < 0 ||
                    !Planner.TryDate(key, start, out completed) || completed > end) continue;
                var next = After(rule, completed);
                if (next <= end) return next;
                // Offline devices may have checked off close together. A new
                // check-in supersedes the previous date before it occurred.
                end = completed;
            }
            return end < start ? (DateTime?)null : start;
        }
    }
}
