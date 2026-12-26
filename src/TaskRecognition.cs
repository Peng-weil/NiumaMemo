using System;
using System.Globalization;

namespace LightNote
{
    internal static class TaskRecognition
    {
        // AI supplies the meaning of an unfamiliar time expression. Compute the next
        // occurrence with calendar arithmetic, independent of the year the AI guessed.
        internal static DateTime? NextOccurrence(DateTime proposal, DateTime day, bool monthOnly)
        {
            for (int year = day.Year; year <= Math.Min(9999, day.Year + 8); year++)
            {
                int last = DateTime.DaysInMonth(year, proposal.Month);
                if (!monthOnly && proposal.Day > last) continue;
                DateTime next = new DateTime(year, proposal.Month, monthOnly ? last : proposal.Day);
                if (next >= day.Date) return next;
            }
            return null;
        }

        // A new task never acquires a past date from an automatic suggestion.
        // Keep a date deliberately set in the calendar, including a backdated one.
        internal static TaskDraft Prepare(TaskDraft draft, DateTime day, TaskInsight model)
        {
            string text = (draft.Text ?? "").Trim();
            if (draft.SkipRecognition || draft.Repeat != null || text.Length == 0 || text.Length > 3000) return draft;
            TaskInsight local = LocalTaskParser.Parse(text, day);
            TaskInsight schedule = local != null && local.DueOn != null ? local : model;
            string work = LocalTaskParser.WorkLabel(text);
            if (work == null && model != null && model.ProjectEvent && !String.IsNullOrWhiteSpace(model.DateLabel) &&
                text.Contains(model.DateLabel)) work = model.DateLabel;
            if (local != null && local.DateLabel != null && local.DueOn == null &&
                (model == null || !model.HasTimeEvidence)) schedule = null;
            bool manual = !String.IsNullOrWhiteSpace(draft.DueOn);
            DateTime date = day.Date;
            bool found = !draft.NoAutoDate && schedule != null && Planner.TryDate(schedule.DueOn, day, out date);
            bool needsDate = !manual && !draft.NoAutoDate && schedule != null &&
                (schedule.NeedsDate || (found && date < day.Date));
            bool inferred = found && !needsDate && date >= day.Date;
            string due = manual ? draft.DueOn : inferred ? Planner.DateKey(date) : null;
            string label = work ?? (inferred && due == schedule.DueOn ? schedule.DateLabel : null);
            string metric = local == null ? null : local.Metric;
            if (metric == null && model != null && !String.IsNullOrWhiteSpace(model.Metric) &&
                text.IndexOf(model.Metric, StringComparison.OrdinalIgnoreCase) >= 0) metric = model.Metric;
            if (!inferred && !needsDate && label == null && String.IsNullOrWhiteSpace(metric)) return draft;

            // Only remove a scheduling phrase when we have kept its meaning.
            // Local titles only remove recognized spans. A model-only title has
            // already been checked against exact excerpts from the original.
            string title = text;
            if (inferred && !String.IsNullOrWhiteSpace(schedule.Title) && (schedule == local || schedule.VerifiedTitle))
                title = schedule.Title.Trim();
            else if (!needsDate && work != null && !draft.NoAutoDate && local != null && local.DueOn == null &&
                !String.IsNullOrWhiteSpace(local.Title)) title = local.Title;
            if (inferred && work != null && model != null && model.ProjectEvent && model.VerifiedTitle &&
                model.DateLabel == work && model.DueOn == due && !String.IsNullOrWhiteSpace(model.Title))
                title = model.Title.Trim();
            var insight = new TaskInsight {
                Title = title, DueOn = due, Metric = metric, DateLabel = label, ProjectEvent = work != null,
                MonthOnly = inferred && !manual && schedule.MonthOnly, NeedsDate = needsDate,
                Tentative = inferred && !manual && (schedule.MonthOnly || schedule.Tentative)
            };
            return new TaskDraft {
                CommitId = draft.CommitId, Text = title, DueOn = due, ProjectId = draft.ProjectId, ProjectChosen = draft.ProjectChosen,
                OriginalText = draft.Text, Insight = insight
            };
        }

        public static string MonthText(DateTime date) { return date.ToString("yyyy年M月", CultureInfo.InvariantCulture); }

        public static string DateText(DateTime date, DateTime day, bool detailed)
        {
            bool full = date.Year != day.Year && (detailed || date < day || (date - day).Days > 366);
            return date.ToString(full ? "yyyy.M.d" : "M.d", CultureInfo.InvariantCulture);
        }
    }
}
