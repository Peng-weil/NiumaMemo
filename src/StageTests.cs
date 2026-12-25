using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LightNote
{
    internal static class StageTests
    {
        static bool Rejected(Action action)
        {
            try { action(); }
            catch (ArgumentException error) { return !String.IsNullOrWhiteSpace(error.Message); }
            return false;
        }

        public static void Run(string root, Action<bool, string> check)
        {
            var store = new NoteStore { Projects = Project.Samples() };
            var service = new TaskService(store);
            int changes = 0, edits = 0;
            service.Changed += delegate { ++changes; };
            service.Editing += delegate { ++edits; };
            DateTime day = new DateTime(2026, 12, 25), due = new DateTime(2027, 1, 10);
            var research = store.Projects.Last();
            var stages = new List<PlanStage> {
                new PlanStage { Text = "  完成构思  ", DueOn = "2026-12-27" },
                new PlanStage { Text = "完成初稿", DueOn = "2027-01-03" },
                new PlanStage { Text = "定稿", DueOn = "2027-01-09" }
            };
            var plan = service.SavePlan(null, " 写完活动方案 ", due, research.Id, stages, day, "one");
            stages[0].Text = "改动外部草稿"; stages.RemoveAt(1);
            check(changes == 1 && store.PlannerTasks.Single() == plan && plan.Text == "写完活动方案" &&
                plan.HasStages && plan.Stages.Count == 3 && plan.NextStage.Text == "完成构思" &&
                plan.DueDate == due && plan.ActionDate == day.AddDays(2) && plan.ProjectId == research.Id &&
                plan.Stages.All(s => !s.Done) && plan.Stages.Select(s => s.Id).Distinct().Count() == 3 &&
                Planner.LongTerm(store, day).Single() == plan && Planner.HasDayMarker(store, day.AddDays(2)) &&
                Planner.HasDayMarker(store, due.AddDays(-7)) && Planner.HasDayMarker(store, due),
                "跨年计划只占一条待办，阶段与总截止分别标记，外部草稿不再影响计划");

            Func<List<PlanStage>, bool> invalid = list => Rejected(delegate {
                service.SavePlan(plan, "改名", due, null, list, day, "one");
            });
            var first = plan.Stages[0];
            check(invalid(null) && invalid(new List<PlanStage>()) && invalid(new List<PlanStage> { null }) &&
                invalid(new List<PlanStage> { new PlanStage { Text = " ", DueOn = "2027-01-01" } }) &&
                invalid(new List<PlanStage> { new PlanStage { Text = "缺日期" } }) &&
                invalid(new List<PlanStage> { new PlanStage { Text = "日期无效", DueOn = "2026-02-29" } }) &&
                invalid(new List<PlanStage> { new PlanStage { Text = "超期", DueOn = "2027-01-11" } }) &&
                invalid(new List<PlanStage> { plan.Stages[1], first }) &&
                Rejected(delegate { service.SavePlan(null, "", due, null, stages, day, "two"); }) &&
                Rejected(delegate { service.SavePlan(null, "缺日期", default(DateTime), null, stages, day, "two"); }) &&
                Rejected(delegate { service.SavePlan(null, "项目无效", due, "missing", stages, day, "two"); }) &&
                changes == 1 && edits == 0 && plan.NextStage == first && plan.Text == "写完活动方案" && plan.ProjectId == research.Id,
                "阶段空白、缺日期、日期倒序或超出总截止时整笔拒绝，旧内容不变");
            service.SetDeadline(plan, due.AddDays(-2));
            service.SetDeadline(plan, null);
            service.SetRepeat(plan, "daily", day);
            service.SetStageDone(plan, first.Copy(), true, day);
            service.SetStageDone(plan, first, true, day.AddDays(-1));
            check(changes == 1 && plan.DueDate == due && plan.Repeat == null && !first.Done &&
                !service.ApplyRecognition(plan, new TaskDraft { Text = "旧回复", Insight = new TaskInsight() }),
                "分阶段任务不会因清除截止、错误改期、重复设置、旧阶段引用或后台回复而损坏");

            var tick = day.AddDays(1);
            service.SetStageDone(plan, first, true, tick);
            service.SetStageDone(plan, first, true, tick);
            check(changes == 2 && first.CompletedOn == Planner.DateKey(tick) && plan.NextStage == plan.Stages[1] &&
                plan.ActionDate == due.AddDays(-7) && !plan.Done && Planner.HasDayMarker(store, tick) &&
                !Planner.Completed(store, tick).Any() && service.UndoLabel.Contains("阶段") &&
                service.CompletionMessage.Contains(first.Text) && service.UndoCompletion() && !first.Done &&
                !Planner.HasDayMarker(store, tick) && plan.NextStage == first && !service.UndoCompletion(),
                "勾选阶段仅推进下一步，撤销恢复原进度，日历标记跟随真实完成日");
            service.SetStageDone(plan, first, true, tick);
            service.SetStageDone(plan, first, false, tick.AddDays(3));
            check(!first.Done && service.UndoCompletion() && first.CompletedOn == Planner.DateKey(tick),
                "跨日取消阶段完成后撤销，恢复当时的完成日期");
            service.Complete(plan, true, tick);
            service.SetStageDone(plan, plan.Stages[1], true, tick);
            check(plan.Done && plan.NextStage == plan.Stages[1] && service.UndoCompletion() && !plan.Done && first.Done,
                "主动提前完成总任务不会代勾后续阶段，重开后进度保留");

            long order = plan.Order;
            var copied = plan.Stages.Select(s => s.Copy()).ToList();
            service.SetStageDone(plan, plan.Stages[1], true, due.AddDays(-7));
            copied[2].CompletedOn = Planner.DateKey(tick);
            copied.Last().DueOn = Planner.DateKey(due);
            var last = copied.Last().Copy(); last.Text = "提交"; copied.Add(last);
            var updated = service.SavePlan(plan, "修改方案", due, research.Id, copied, day.AddDays(5), "one");
            check(updated == plan && plan.Order == order && plan.NoteId == "one" && plan.StartDate == day &&
                plan.Stages[0].Id == first.Id && plan.Stages[0].Done && plan.Stages.Select(s => s.Id).Distinct().Count() == 4 &&
                plan.NextStage == plan.Stages[2] && plan.ActionDate == due && !service.CanUndoCompletion,
                "修改计划允许同日多阶段，保留原任务身份、进度及排序，清除已失效的撤销引用");
            check(plan.Stages[1].CompletedOn == Planner.DateKey(due.AddDays(-7)) && !plan.Stages[2].Done && !plan.Stages[3].Done,
                "在同一便签编辑和推进阶段，旧编辑框不会覆盖实时勾选或取消记录");
            service.SetStageDone(plan, plan.Stages[2], true, due);
            service.SetStageDone(plan, plan.Stages[3], true, due);
            check(plan.NextStage == null && plan.ActionDate == due && !plan.Done && Planner.IsPending(plan, due.AddDays(1)),
                "阶段全部完成后保留总任务，待手动确认完成");

            var disk = new Persistence(Path.Combine(root, "stages"));
            disk.Save(store);
            var reopened = disk.Load().PlannerTasks.Single();
            check(reopened.Id == plan.Id && reopened.ProjectId == research.Id && reopened.DueDate == due &&
                reopened.Stages.Select(s => s.Id).SequenceEqual(plan.Stages.Select(s => s.Id)) &&
                reopened.Stages.Select(s => s.CompletedOn).SequenceEqual(plan.Stages.Select(s => s.CompletedOn)) &&
                reopened.NextStage == null && !reopened.Done, "重新打开仍保留总截止、各阶段顺序、独立完成记录与项目");
            service.Remove(plan); service.RemoveProject(research);
            check(!store.PlannerTasks.Any() && service.UndoCompletion() && store.PlannerTasks.Single() == plan &&
                plan.ProjectId == null && plan.Stages.Count == 4 && plan.Stages.All(s => s.Done),
                "整条计划删除后可撤销，原项目已删除时恢复为未分类");

            var older = service.Add(new[] { new TaskDraft { Text = "旧任务" }, new TaskDraft { Text = "日报", Repeat = "daily" } }, day, "old");
            older[0].OriginalText = "原始内容";
            bool rejected = Rejected(delegate { service.SavePlan(older[1], "日报", due, null, stages, day, "old"); });
            string id = older[0].Id;
            int before = edits;
            var split = service.SavePlan(older[0], "旧任务", due, null, stages, day.AddDays(1), "old");
            check(rejected && older[1].Repeat == "daily" && !older[1].HasStages && older[1].ActionDate == null &&
                before + 1 == edits && split == older[0] && split.Id == id && split.NoteId == "old" &&
                split.OriginalText == "原始内容" && split.Order == 1 && Planner.LongTerm(store, day).Contains(split) &&
                !Planner.Daily(store, day).Contains(split), "旧任务可原位拆分，保留原文和所属便签，重复任务不被改写");
        }
    }
}
