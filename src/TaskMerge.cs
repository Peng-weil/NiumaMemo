using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    // Compare with the last shared task, never the two computers' clocks.
    internal static class TaskMerge
    {
        internal static PlannerTask Combine(PlannerTask baseline, PlannerTask local, PlannerTask incoming,
                                            Func<string, string, string, bool> chooseIncoming)
        {
            var result = ArchiveJson.Copy(local);
            result.NoteId = Field("所属便签", baseline.NoteId, local.NoteId, incoming.NoteId, chooseIncoming);
            result.ProjectId = Field("所属项目", baseline.ProjectId, local.ProjectId, incoming.ProjectId, chooseIncoming, "未分类");
            result.CreatedOn = Field("创建日期", baseline.CreatedOn, local.CreatedOn, incoming.CreatedOn, chooseIncoming);
            result.OriginalText = Field("任务原文", baseline.OriginalText, local.OriginalText, incoming.OriginalText, chooseIncoming);
            var title = Pick("任务名称", baseline, local, incoming, t => new { t.Text, t.Metric },
                t => t.Text + (String.IsNullOrEmpty(t.Metric) ? "" : " · " + t.Metric), chooseIncoming);
            result.Text = title.Text;
            result.Metric = title.Metric;
            result.Order = Pick("任务位置", baseline.Order, local.Order, incoming.Order,
                n => n, n => "第 " + n + " 项", chooseIncoming);

            // A due date, its precision, and the badge derived from it travel together.
            var schedule = Pick(local.Repeat == null && incoming.Repeat == null ? "截止日期" : "重复安排", baseline, local, incoming,
                t => new { t.DueOn, t.DateLabel, t.ProjectEvent, t.MonthOnly, t.Tentative, t.Repeat, t.ScheduleFrom },
                Schedule, chooseIncoming);
            List<PlanStage> stages;
            if (!CombineStages(baseline, local, incoming, chooseIncoming, out stages) ||
                (stages != null && (schedule.Repeat != null || schedule.DueOn == null ||
                    String.CompareOrdinal(stages.Last().DueOn, schedule.DueOn) > 0)))
            {
                // Neither branch is invalid on its own. Combining e.g. a shortened
                // deadline and a new late stage would create an impossible plan.
                schedule = chooseIncoming("阶段和总截止无法同时保留，选择一套安排", Plan(local), Plan(incoming))
                    ? incoming : local;
                var merged = Rows(stages).ToDictionary(s => s.Id);
                stages = schedule.HasStages ? schedule.Stages.Select(s => {
                    PlanStage combined;
                    if (!merged.TryGetValue(s.Id, out combined)) return s.Copy();
                    var copy = combined.Copy();
                    copy.DueOn = s.DueOn;
                    copy.DateLabel = s.DateLabel;
                    return copy;
                }).ToList() : null;
            }
            result.Stages = stages;
            result.DueOn = schedule.DueOn;
            result.DateLabel = schedule.DateLabel;
            result.Tentative = schedule.Tentative;
            result.MonthOnly = schedule.MonthOnly;
            result.ProjectEvent = schedule.ProjectEvent;
            result.ScheduleFrom = schedule.ScheduleFrom;
            result.Repeat = schedule.Repeat;
            CombineDays(result, baseline, local, incoming, chooseIncoming);
            return result;
        }

        static T Pick<T, K>(string field, T basis, T a, T b, Func<T, K> key, Func<T, string> display,
                            Func<string, string, string, bool> choose)
        {
            if (Object.Equals(key(a), key(b)) || Object.Equals(key(b), key(basis))) return a;
            if (Object.Equals(key(a), key(basis))) return b;
            return choose(field, display(a), display(b)) ? b : a;
        }

        static string Field(string field, string basis, string a, string b,
                            Func<string, string, string, bool> choose, string empty = "无")
        {
            return Pick(field, basis, a, b, x => x, x => String.IsNullOrEmpty(x) ? empty : x, choose);
        }

        static string Schedule(PlannerTask t)
        {
            string value = Planner.IsRepeat(t.Repeat) ? WorkDates.RuleLabel(t.Repeat) :
                t.DueOn == null ? "无截止日" : t.MonthOnly ? t.DueOn.Substring(0, 7) :
                (t.Tentative ? "计划 " : "") + t.DueOn;
            if (t.DateLabel != null) value += " · " + t.DateLabel;
            if (t.ScheduleFrom != null) value += "（从 " + t.ScheduleFrom + " 起）";
            return value;
        }

        static string Plan(PlannerTask t)
        {
            return Schedule(t) + String.Concat(Rows(t.Stages).Select(s => "\n" + Stage(s)));
        }

        static string Stage(PlanStage stage)
        {
            return stage == null ? "删除阶段" : stage.Text + " · " + stage.DueOn +
                (stage.Done ? "（完成于 " + stage.CompletedOn + "）" : "");
        }

        static HashSet<string> Days(PlannerTask task)
        {
            var result = new HashSet<string>(task.CompletedDays ?? new List<string>());
            if (task.Done && task.CompletedOn != null) result.Add(task.CompletedOn);
            return result;
        }

        static void CombineDays(PlannerTask result, PlannerTask basis, PlannerTask a, PlannerTask b,
                                Func<string, string, string, bool> choose)
        {
            // A change in recurrence may move the same tick between CompletedOn
            // and CompletedDays. Merge the underlying dates before storing them.
            var before = Days(basis);
            var left = Days(a);
            var right = Days(b);
            var days = new HashSet<string>(left);
            days.UnionWith(right);
            days.RemoveWhere(d => before.Contains(d) && (!left.Contains(d) || !right.Contains(d)));
            string active = null;
            if (result.Repeat == null)
            {
                active = Field("任务完成日", basis.CompletedOn, a.CompletedOn, b.CompletedOn, choose, "未完成");
                if (a.CompletedOn != b.CompletedOn && a.CompletedOn != basis.CompletedOn && b.CompletedOn != basis.CompletedOn)
                {
                    // Two different one-off completions are alternatives, not two checks.
                    days.Remove(active == a.CompletedOn ? b.CompletedOn : a.CompletedOn);
                }
                if (active == null && basis.Repeat != null) active = result.ScheduleFrom;
                if (active == null || !days.Remove(active)) active = null;
            }
            result.Done = active != null;
            result.CompletedOn = active;
            result.CompletedDays = days.Count == 0 ? null : days.OrderBy(d => d, StringComparer.Ordinal).ToList();
        }

        static IEnumerable<PlanStage> Rows(List<PlanStage> stages)
        {
            return stages ?? Enumerable.Empty<PlanStage>();
        }

        static PlanStage MergeRow(PlanStage basis, PlanStage a, PlanStage b, Func<string, string, string, bool> choose)
        {
            if (ArchiveJson.Same(a, b) || ArchiveJson.Same(b, basis)) return a == null ? null : a.Copy();
            if (ArchiveJson.Same(a, basis)) return b == null ? null : b.Copy();
            if (basis == null || a == null || b == null)
            {
                var kept = choose("阶段「" + (basis ?? a).Text + "」", Stage(a), Stage(b)) ? b : a;
                return kept == null ? null : kept.Copy();
            }
            var prefix = "阶段「" + basis.Text + "」的";
            var stage = Pick(prefix + "截止日", basis, a, b, s => new { s.DueOn, s.DateLabel },
                s => s.DueOn + (s.DateLabel == null ? "" : " · " + s.DateLabel), choose).Copy();
            stage.Text = Field(prefix + "名称", basis.Text, a.Text, b.Text, choose);
            stage.OriginalText = Field(prefix + "原文", basis.OriginalText, a.OriginalText, b.OriginalText, choose);
            stage.CompletedOn = Field(prefix + "完成日", basis.CompletedOn, a.CompletedOn, b.CompletedOn, choose, "未完成");
            return stage;
        }

        static bool CombineStages(PlannerTask basis, PlannerTask a, PlannerTask b, Func<string, string, string, bool> choose,
                                  out List<PlanStage> stages)
        {
            stages = null;
            if (!a.HasStages && !b.HasStages) return true;
            var before = Rows(basis.Stages).ToDictionary(s => s.Id);
            var left = Rows(a.Stages).ToDictionary(s => s.Id);
            var right = Rows(b.Stages).ToDictionary(s => s.Id);
            var retained = new Dictionary<string, PlanStage>();
            foreach (var id in left.Keys.Union(right.Keys))
            {
                PlanStage original, first, second;
                before.TryGetValue(id, out original);
                left.TryGetValue(id, out first);
                right.TryGetValue(id, out second);
                var row = MergeRow(original, first, second, choose);
                if (row != null) retained.Add(id, row);
            }
            if (retained.Count == 0) return !a.HasStages || !b.HasStages;

            // A single-sided reorder wins. Preserve insertions before their next
            // shared neighbour, including rows with identical deadline dates.
            var shared = new HashSet<string>(left.Keys.Intersect(right.Keys));
            Func<PlannerTask, IEnumerable<string>> common = t => Rows(t.Stages).Select(s => s.Id).Where(shared.Contains);
            var primary = a;
            var other = b;
            bool compatible = true;
            if (!common(a).SequenceEqual(common(b)) && !common(b).SequenceEqual(common(basis)))
            {
                compatible = common(a).SequenceEqual(common(basis));
                primary = b;
                other = a;
            }
            var ordered = new LinkedList<PlanStage>();
            var nodes = new Dictionary<string, LinkedListNode<PlanStage>>();
            foreach (var row in Rows(primary.Stages))
                if (retained.ContainsKey(row.Id)) nodes[row.Id] = ordered.AddLast(retained[row.Id]);
            LinkedListNode<PlanStage> anchor = null;
            foreach (var row in Rows(other.Stages).Reverse())
            {
                if (!retained.ContainsKey(row.Id)) continue;
                if (nodes.ContainsKey(row.Id)) anchor = nodes[row.Id];
                else anchor = anchor == null ? ordered.AddLast(retained[row.Id]) : ordered.AddBefore(anchor, retained[row.Id]);
            }
            stages = ordered.OrderBy(s => s.DueOn, StringComparer.Ordinal).ToList();
            return compatible && stages.Select(s => s.Id).Where(shared.Contains).SequenceEqual(common(primary));
        }
    }
}
