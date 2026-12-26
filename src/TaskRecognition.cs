using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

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
            bool hasPrefix = model != null && model.VerifiedTitle && !String.IsNullOrEmpty(model.RequestPrefix) &&
                text.StartsWith(model.RequestPrefix, StringComparison.Ordinal) && text.Length > model.RequestPrefix.Length;
            if (hasPrefix) text = text.Substring(model.RequestPrefix.Length);
            TaskInsight local = LocalTaskParser.Parse(text, day);
            TaskInsight schedule = local != null && local.DueOn != null ? local : model;
            if (local != null && local.DateLabel != null && local.DueOn == null &&
                (model == null || !model.HasTimeEvidence)) schedule = null;
            bool manual = !String.IsNullOrWhiteSpace(draft.DueOn);
            DateTime date = day.Date;
            bool found = !draft.NoAutoDate && schedule != null && Planner.TryDate(schedule.DueOn, day, out date);
            bool needsDate = !manual && !draft.NoAutoDate && schedule != null &&
                (schedule.NeedsDate || (found && date < day.Date));
            bool inferred = found && !needsDate && date >= day.Date;
            string due = manual ? draft.DueOn : inferred ? Planner.DateKey(date) : null;
            // A model can distinguish a product code from a milestone. Allow it
            // to correct a local guess only when every word is accounted for.
            bool semantic = model != null && model.SemanticNodes && !needsDate && !draft.NoAutoDate &&
                model.DueOn == due && !text.Contains("【") && !text.Contains("[");
            var tags = new List<MemoTag>();
            foreach (var source in new[] { local, model })
            {
                if (source == null) continue;
                foreach (var tag in MemoTag.Recognized(source))
                {
                    if (tag.Kind == "time" && (!inferred || due != source.DueOn ||
                        (source != schedule && tags.Any(t => t.Kind == "time")))) continue;
                    if (tag.Kind == "node" && !text.Contains(tag.Text)) continue;
                    if (tag.Kind == "node" && semantic && source == local &&
                        (source.Title.Contains(tag.Text) || LocalTaskParser.WorkLabel(tag.Text) != tag.Text)) continue;
                    LocalTaskParser.AddTag(tags, tag.Kind, tag.Text);
                }
            }
            string work = tags.Where(t => t.Kind == "node").Select(t => t.Text).FirstOrDefault();
            string label = work ?? tags.Select(t => t.Text).FirstOrDefault();
            string metric = local == null ? null : local.Metric;
            if (metric == null && model != null && !String.IsNullOrWhiteSpace(model.Metric) &&
                text.IndexOf(model.Metric, StringComparison.OrdinalIgnoreCase) >= 0) metric = model.Metric;
            if (!hasPrefix && !inferred && !needsDate && label == null && String.IsNullOrWhiteSpace(metric) &&
                !(semantic && local != null && local.ProjectEvent)) return draft;

            // Only remove a scheduling phrase when we have kept its meaning.
            // Local titles only remove recognized spans. A model-only title has
            // already been checked against exact excerpts from the original.
            string title = text;
            if (inferred && !String.IsNullOrWhiteSpace(schedule.Title) && (schedule == local || schedule.VerifiedTitle))
                title = schedule.Title.Trim();
            else if (!needsDate && work != null && !draft.NoAutoDate && local != null && local.DueOn == null &&
                !String.IsNullOrWhiteSpace(local.Title)) title = local.Title;
            if (semantic) title = model.Title;
            else if (!needsDate && work != null && model != null && model.ProjectEvent && model.VerifiedTitle &&
                model.DateLabel == work && model.DueOn == due && !String.IsNullOrWhiteSpace(model.Title))
                title = model.Title.Trim();
            if (!needsDate) title = LocalTaskParser.TaggedTitle(title, tags);
            var insight = new TaskInsight {
                Title = title, DueOn = due, Metric = metric, DateLabel = label, ProjectEvent = work != null, Tags = tags,
                MonthOnly = inferred && !manual && schedule.MonthOnly, NeedsDate = needsDate,
                Tentative = inferred && !manual && (schedule.MonthOnly || schedule.Tentative)
            };
            return new TaskDraft {
                CommitId = draft.CommitId, Text = title, DueOn = due, ProjectId = draft.ProjectId, ProjectChosen = draft.ProjectChosen,
                OriginalText = draft.OriginalText ?? draft.Text, Insight = insight, Tags = MemoTag.CopyOf(draft.Tags)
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
