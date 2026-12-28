using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    internal static class TaskUpdateTests
    {
        static bool Rejected(Action action)
        {
            try { action(); }
            catch (ArgumentException e) { return !String.IsNullOrWhiteSpace(e.Message); }
            return false;
        }

        internal static void Run(Action<bool,string> check)
        {
            var day = new DateTime(2027, 3, 1);
            var store = new NoteStore { Projects = Project.Samples() };
            var note = store.CreateBlank();
            var service = new TaskService(store);
            var task = service.Add(new[] { new TaskDraft { Text = "校对两份材料", DueOn = "2027-04-30",
                OriginalText = "四月份校对两份材料", ProjectId = store.Projects[0].Id,
                Insight = new TaskInsight { Metric = "两份", MonthOnly = true, Tentative = true },
                Tags = new List<MemoTag> { new MemoTag("time", "五一前") { LinkedDue = "2027-04-30" },
                    new MemoTag("node", "送审") { Hidden = true }, new MemoTag("time", "春季") }
            } }, day, note.Id).Single();
            var before = ArchiveJson.Copy(task);
            int changes = 0, edits = 0, projects = store.Projects.Count;
            service.Changed += delegate { changes++; };
            service.Editing += delegate { edits++; };
            var draft = TaskService.EditDraft(task);
            service.UpdateTask(task, draft, null, day);
            check(ArchiveJson.Same(task, before) && draft.CommitId == task.Id && edits == 0 && changes == 0,
                "不改变内容直接更新，原记录、标签、顺序和同步状态均不变化");
            draft.Text = "整理两份材料";
            draft.Tags[1].Text = "内部送审";
            draft.Insight.Tags[0].Hidden = true;
            var pending = InputWorkflow.NewProject(store, draft, "排版");
            draft.ProjectId = pending.Id;
            draft.Repeat = "daily";
            check(Rejected(() => service.UpdateTask(task, draft, pending, day)) && ArchiveJson.Same(task, before) &&
                store.Projects.Count == projects && edits == 0 && changes == 0,
                "无效更新整笔拒绝，草稿标签与新增项目尚未进入原任务");
            draft.Repeat = null;
            var conflict = new Project { Id = pending.Id, Name = store.Projects.First().Name };
            check(Rejected(() => service.UpdateTask(task, draft, conflict, day)) &&
                Rejected(() => service.UpdateTask(task, draft, null, day)) && ArchiveJson.Same(task, before) &&
                edits == 0 && changes == 0, "重名或失效项目不能使其余修改部分写入");
            service.UpdateTask(task, draft, pending, day);
            draft.Tags.Clear();
            check(edits == 1 && changes == 1 && store.PlannerTasks.Single() == task && task.Id == before.Id &&
                task.Order == before.Order && task.NoteId == before.NoteId && task.CreatedOn == before.CreatedOn &&
                task.Metric == before.Metric && task.OriginalText == before.OriginalText && task.MonthOnly && task.Tentative &&
                task.ProjectId == pending.Id && store.Projects.Count == projects + 1 && task.Tags[1].Text == "内部送审" &&
                task.Tags[1].Hidden && !task.Tags[0].Hidden, "一次通知更新任务及项目，保留弹性月份、指标、原文和隐藏选择");
            draft = TaskService.EditDraft(task);
            draft.DueOn = "2027-05-03";
            service.UpdateTask(task, draft, null, day);
            check(!task.Tentative && !task.MonthOnly && task.DueOn == draft.DueOn && task.Tags.Count == 2 &&
                task.Tags.First().Hidden && task.Tags.Last().Text == "春季", "改为具体日期只移除与旧日期绑定的标签");

            var repeat = service.Add(new[] { new TaskDraft { Text = "整理日志", Repeat = "after:weekly:2" } }, day, note.Id).Single();
            var early = day.AddDays(-1);
            service.CompleteOn(CompletionDate.For(repeat, day, day), early);
            draft = TaskService.EditDraft(repeat);
            var same = ArchiveJson.Copy(repeat);
            var later = day.AddDays(5);
            service.UpdateTask(repeat, draft, null, later);
            check(ArchiveJson.Same(repeat, same) && repeat.ScheduleFrom == null && draft.ScheduleFrom == repeat.CreatedOn,
                "旧重复任务回填实际起点，未更改时不补写开始日期");
            draft.Repeat = "weekly:2";
            draft.ScheduleFrom = Planner.DateKey(early);
            check(Rejected(() => service.UpdateTask(repeat, draft, null, later)), "重复起点不得早于创建日");
            draft.ScheduleFrom = repeat.CreatedOn;
            check(Rejected(() => service.UpdateTask(repeat, draft, null, early)) && ArchiveJson.Same(repeat, same),
                "历史打卡日只允许改内容，不允许重排周期");
            service.UpdateTask(repeat, draft, null, later);
            check(repeat.CompletedFor[Planner.DateKey(early)] == repeat.CreatedOn &&
                Recurrence.Next(repeat, later) == day.AddDays(14) && !service.CanUndoCompletion,
                "仅切换起算方式保留提前完成关系，撤销不能覆盖新计划");
            draft = TaskService.EditDraft(repeat);
            draft.Repeat = draft.ScheduleFrom = null;
            draft.DueOn = "2027-03-15";
            service.UpdateTask(repeat, draft, null, later);
            check(repeat.Repeat == null && repeat.DueOn == draft.DueOn && repeat.CompletedFor == null &&
                Planner.DoneOn(repeat, early) && Planner.IsPending(repeat, later) && repeat.Order != task.Order,
                "重复转单次任务时保留打卡历史，移入日期组且顺序不冲突");
            service.Complete(repeat, true, later);
            draft.DueOn = null; draft.Repeat = "daily";
            check(Rejected(() => service.UpdateTask(repeat, draft, null, later)) && repeat.Done && repeat.Repeat == null,
                "普通已完成任务不能误变成循环任务");
            draft.Repeat = null;
            service.UpdateTask(repeat, draft, null, later);
            check(repeat.DueOn == null && repeat.Done && repeat.CompletedOn == Planner.DateKey(later) &&
                service.UndoCompletion() && Planner.DoneOn(repeat, early) && !repeat.Done,
                "已完成任务清除日期不改打卡，撤销只重开最后一次完成");
            service.Remove(repeat);
            check(Rejected(() => service.UpdateTask(repeat, draft, null, later)) &&
                Rejected(() => service.UpdateTask(task, draft, null, day)) && store.PlannerTasks.Single() == task,
                "删除后的旧表单或错配任务不会复活任务或改动另一条任务");

            var stages = new List<PlanStage> { new PlanStage { Text = "准备", DueOn = "2027-03-02" } };
            var plan = service.SavePlan(null, "检查清单", later, null, stages, day, note.Id);
            pending = new Project { Name = "检查" };
            draft = TaskService.EditDraft(plan);
            draft.Tags.Add(new MemoTag("time", "旧节点") { LinkedDue = plan.DueOn });
            draft.Tags.Add(new MemoTag("node", "复核"));
            check(Rejected(() => service.UpdateTask(plan, draft, null, day)) &&
                Rejected(() => service.SavePlan(plan, plan.Text, day, pending.Id, stages, day, note.Id,
                    null, null, null, pending, draft.Tags)) && Project.Find(store, pending.Id) == null,
                "未完成计划通过阶段编辑器更新，阶段验证失败不写入暂存项目");
            service.SavePlan(plan, plan.Text, later.AddDays(1), pending.Id, stages, day, note.Id,
                null, null, null, pending, draft.Tags);
            check(plan.ProjectId == pending.Id && Project.Find(store, pending.Id) == pending &&
                plan.Tags.Single().Text == "复核", "编辑现有计划时一并添加新项目并按最终总截止整理标签");
            service.SetStageDone(plan, plan.Stages.Single(), true, day);
            var stage = plan.Stages.Single();
            draft = TaskService.EditDraft(plan);
            draft.Text = "核验清单"; draft.Tags.Clear(); draft.ProjectId = null; draft.DueOn = null;
            check(Rejected(() => service.UpdateTask(plan, draft, null, day)) && plan.Text != draft.Text && plan.Done,
                "已完成计划不可清除总截止日期");
            draft.DueOn = plan.DueOn;
            service.UpdateTask(plan, draft, null, day);
            check(plan.Text == draft.Text && plan.Tags.Count == 0 && plan.ProjectId == null &&
                plan.Done && plan.CompletedOn == Planner.DateKey(day) && stage.Done && plan.Stages.Single() == stage &&
                service.UndoCompletion() && !stage.Done && !plan.Done,
                "已完成计划仅修改标题、项目和标签，原阶段及其撤销仍生效");
        }
    }
}
