using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    internal static class NoteUndoTests
    {
        internal static void Run(Action<bool, string> check)
        {
            var day = new DateTime(2027, 6, 7);
            var due = day.AddDays(10);
            var store = new NoteStore { Projects = Project.Samples() };
            var a = new Note { Id = "a" };
            var b = new Note { Id = "b" };
            store.Notes.AddRange(new[] { a, b });
            var tasks = new TaskService(store);
            var project = store.Projects.First();
            var left = tasks.Add(new[] { new TaskDraft { Text = "记录进度", Repeat = "daily" },
                new TaskDraft { Text = "核实数据", ProjectId = project.Id } }, day, a.Id);
            var right = tasks.Add(new[] { new TaskDraft { Text = "审核材料" },
                new TaskDraft { Text = "整理资料", ProjectId = project.Id } }, day, b.Id);
            check(left[0].Order == 1 && right[0].Order == 1 && left[1].Order == 2 && right[1].Order == 2 &&
                !tasks.Move(left[1].Id, right[0].Id, true, day) && !tasks.Move(right[1].Id, left[1].Id, false) &&
                !tasks.Move(left[1].Id, left[0].Id, false, day) && left[0].Order == 1 && left[1].Order == 2 &&
                tasks.Move(right[1].Id, right[0].Id, false, day) && right[0].Order == 2 && right[1].Order == 1,
                "便签分别排序，拖动只改变本签同一组任务，跨签或跨组拖动无效");

            tasks.Complete(left[0], true, day);
            int first = tasks.UndoRevisionFor(a.Id);
            check(first > 0 && tasks.CanUndoFor(a.Id) && !tasks.CanUndoFor(b.Id) &&
                !tasks.UndoCompletion(b.Id) && tasks.UndoRevisionFor(b.Id) == 0 &&
                tasks.CompletionMessageFor(b.Id) == "" && tasks.UndoLabelFor(b.Id) == "" &&
                Planner.DoneOn(left[0], day), "空便签的菜单和撤销操作不涉及其他便签");
            tasks.Complete(right[0], true, day);
            int second = tasks.UndoRevisionFor(b.Id);
            check(tasks.UndoRevisionFor(a.Id) == first && tasks.CompletionMessageFor(a.Id).Contains(left[0].Text) &&
                tasks.CompletionMessageFor(b.Id).Contains(right[0].Text) &&
                tasks.UndoCompletion(a.Id) && !Planner.DoneOn(left[0], day) && !tasks.CanUndoFor(a.Id) &&
                tasks.UndoRevisionFor(a.Id) > first && tasks.UndoRevisionFor(b.Id) == second && right[0].Done &&
                tasks.UndoCompletion(b.Id) && !right[0].Done, "交替勾选普通和重复任务后，每张便签分别撤销并更新自己的提示");

            tasks.Move(right[0].Id, right[1].Id, false);
            tasks.Remove(left[1]); tasks.Remove(right[1]);
            tasks.RemoveProject(project);
            var addedA = tasks.Add(new[] { new TaskDraft { Text = "新材料" } }, day, a.Id).Single();
            var addedB = tasks.Add(new[] { new TaskDraft { Text = "新记录" } }, day, b.Id).Single();
            check(addedA.Order == 2 && addedB.Order == 2 && tasks.UndoLabelFor(a.Id) == "撤销删除" &&
                tasks.UndoCompletion(a.Id) && addedA.Order == 3 && left[1].Order == 2 && left[1].ProjectId == null &&
                addedB.Order == 2 && !store.PlannerTasks.Contains(right[1]) && tasks.UndoCompletion(b.Id) &&
                addedB.Order == 3 && right[1].Order == 2 && right[1].ProjectId == null && addedA.Order == 3 &&
                store.PlannerTasks.Count == 6,
                "两张便签删除任务后移除项目，再分别撤销，原位置只在本签让位且已删除项目不会复活");

            var stages = new List<PlanStage> { new PlanStage { Text = "初稿", DueOn = Planner.DateKey(day.AddDays(2)) },
                new PlanStage { Text = "复核", DueOn = Planner.DateKey(due) } };
            var plan = tasks.SavePlan(null, "完成报告", due, null, stages, day, a.Id);
            var stage = plan.Stages[0];
            tasks.SetStageDone(plan, stage, true, day);
            tasks.Complete(right[0], true, day);
            bool rejected = false;
            try { tasks.SavePlan(plan, "错误更新", due, null, stages, day, b.Id); }
            catch (ArgumentException) { rejected = true; }
            check(rejected && plan.Text == "完成报告" && plan.NoteId == a.Id && plan.Stages[0] == stage &&
                stage.Done && tasks.UndoLabelFor(a.Id) == "撤销阶段完成" && tasks.UndoLabelFor(b.Id) == "撤销完成" &&
                tasks.UndoCompletion(a.Id) && !stage.Done && right[0].Done && tasks.CanUndoFor(b.Id),
                "跨签修改计划被拒绝，阶段和另一张便签的完成状态可独立撤销");
            tasks.SetStageDone(plan, stage, true, day);
            tasks.SavePlan(plan, "修改报告", due, null, stages, day, a.Id);
            check(!tasks.CanUndoFor(a.Id) && plan.Stages[0].Done && tasks.UndoCompletion(b.Id) && !right[0].Done,
                "编辑计划只移除本签失效的阶段撤销，不清除其他便签的历史");

            tasks.SetDeadline(addedB, due);
            tasks.ApplyRecognition(addedA, new TaskDraft { Text = "新材料", DueOn = Planner.DateKey(due),
                Insight = new TaskInsight() });
            check(addedB.Order == 1 && plan.Order == 1 && addedA.Order == 2,
                "手选截止日和自动识别日期都在所属便签内排序");
            tasks.SetRepeat(addedB, "daily", day);
            var reopened = new TaskService(store);
            check(addedB.Order == 3 && plan.Order == 1 && addedA.Order == 2 &&
                left[0].Order == 1 && right[0].Order == 1 && !reopened.CanUndoFor(b.Id),
                "重复任务移回本签的待办顺序，重建任务服务时跨签同号不触发重排");
        }
    }
}
