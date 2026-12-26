using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightNote
{
    public sealed partial class NoteWindow
    {
        PlanEditor planEditor;
        UIElement planPlate;
        IInputElement planReturn;

        // A calendar or project list temporarily replaces the form. Bring the same
        // controls back so text selection, undo, dates and scroll position survive.
        bool KeepPlanOpen(bool restoreFocus)
        {
            if (planEditor == null) return false;
            if (restoreFocus && planPlate != null)
            {
                var focus = returnFocus;
                overlay.Children.Clear();
                overlay.Children.Add(planPlate);
                planPlate = null;
                returnFocus = planReturn; planReturn = null;
                if (focus != null) Keyboard.Focus(focus);
                return true;
            }
            if (restoreFocus && planEditor.ConfirmDiscard()) return true;
            planPlate = null; planReturn = null; planEditor = null;
            return false;
        }

        internal bool CheckPlanBeforeExit()
        {
            if (planEditor == null || !planEditor.HasChanges) return true;
            if (!IsVisible) controller.ShowNote(Note);
            Activate();
            if (planPlate != null) CloseOverlay(true);
            planEditor.WarnDiscard();
            return false;
        }
        bool LeavePopup()
        {
            if (planEditor != null && planEditor.HasChanges)
            {
                if (planPlate != null) CloseOverlay(true);
                planEditor.WarnDiscard();
                return false;
            }
            if (overlay.Visibility == Visibility.Visible) CloseOverlay(false);
            return true;
        }

        internal void EditPlan(PlannerTask task, string stageId = null, TaskDraft command = null, string planText = null)
        {
            if (task != null && (task.NoteId != Note.Id || task.Done || task.Repeat != null || !controller.Store.PlannerTasks.Contains(task))) return;
            board.CommitEditing();
            if (task != null) { controller.CancelRecognition(task); RefreshPlanner(); }
            var draft = task == null && Note.Drafts.Count == 1 && Note.Drafts[0].Repeat == null ? Note.Drafts[0] : null;
            string commandSource = command == null ? null : command.Text;
            string draftSource = draft == null ? null : draft.Text;
            var flow = draft == null ? null : composer.CurrentWorkflow(draft);
            if (flow != null && flow.Error != null) { Notice(flow.Error); return; }
            var intent = flow == null ? null : flow.Intent;
            if (intent != null && !flow.AddsTask && intent.Action != "project")
            {
                if (intent.Action != "plan" || intent.Target != null)
                { Notice("请先确认输入框中的指令，或清空后再创建分阶段任务"); return; }
                planText = intent.Value;
            }
            bool routed = intent != null && intent.ProjectName != null;
            Project pending = flow != null && flow.CreatesProject ? flow.PendingProject(controller.Store, draft) : null;
            var parts = planText == null ? null : planText.Split(new[] { '；', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim()).Where(part => part.Length > 0).ToArray();
            if (parts != null && (parts.Length == 0 || parts.Length > 101))
            { Notice("请填写总任务，最多可附带 100 个阶段"); return; }
            string text = task != null ? task.Text : parts != null ? parts[0] :
                routed ? (intent.Action == "project" ? "" : flow.Body) : draftSource ?? "";
            string project = task != null ? task.ProjectId : pending != null ? pending.Id :
                draft != null && (draft.ProjectChosen || !String.IsNullOrWhiteSpace(draftSource))
                    ? flow.Source(draft).ProjectId : Project.DefaultId(Note.ProjectFilter);
            DateTime date;
            DateTime? due = task != null ? (task.MonthOnly ? null : task.DueDate) :
                draft != null && Planner.TryDate(draft.DueOn, selectedDay, out date) ? (DateTime?)date : null;
            var originalStages = task == null ? null : task.Stages;
            var initial = parts == null ? null : parts.Skip(1).Select(part => new PlanStage { Text = part }).ToList();
            string originalDue = task == null ? null : task.DueOn;
            bool originalMonth = task != null && task.MonthOnly;
            var reference = controller.SchedulingDay(selectedDay);
            var editor = new PlanEditor(this, controller, palette, reference, text, due, project, originalStages,
                task == null ? null : MemoTag.Read(task).Where(t => t.Kind == "time" && !t.Hidden &&
                    t.LinkedDue != null && t.LinkedDue == task.DueOn && HolidayCalendar.IsLabel(t.Text)).Select(t => t.Text).FirstOrDefault(),
                delegate { CloseOverlay(true); },
                delegate(string title, DateTime finalDate, string projectId, List<PlanStage> stages)
                {
                    // Removing a project clears the live task's link globally. This
                    // is safe to accept, including a new choice made in the editor.
                    bool removed = task != null && task.ProjectId == null && project != null && Project.Find(controller.Store, project) == null;
                    if (task != null && (!Object.ReferenceEquals(originalStages, task.Stages) || task.Text != text ||
                        (task.ProjectId != project && !removed) || task.DueOn != originalDue || task.MonthOnly != originalMonth))
                        throw new ArgumentException("任务已有更新，请重新打开。");
                    string original = task == null && (command != null || routed || parts != null) ? commandSource ?? draftSource :
                        planEditor.SourceTitle ?? (task == null ? text.Trim() : null);
                    if (command != null && (!Note.Drafts.Contains(command) || command.Text != commandSource))
                        throw new ArgumentException("输入内容已变化，请重新打开。");
                    bool consume = draft != null && Note.Drafts.Contains(draft) && draft.Text == draftSource;
                    var creating = planEditor.PendingProject;
                    bool explicitRoute = routed || projectId != project || (draft != null && draft.ProjectChosen);
                    var saved = controller.Tasks.SavePlan(task, title, finalDate, projectId, stages, selectedDay, Note.Id,
                        original, planEditor.CalendarLabel, consume ? draft.CommitId : null, creating, consume ? draft.Tags : null);
                    if (command != null) composer.ConsumePlanDraft(command);
                    else if (consume) composer.ConsumePlanDraft(draft);
                    CloseOverlay(false);
                    AfterAdd(new List<PlannerTask> { saved }, creating == null ? null : new List<Project> { creating }, explicitRoute);
                    controller.Flush();
                    if (task == null) composer.FocusFirst();
                }, initial, pending, existingTask: task != null);
            ShowOverlay(editor, 410, quickAction);
            planEditor = editor;
            editor.Start(stageId);
        }

        internal void ConfirmPlanDone(PlannerTask task, DateTime day, IInputElement back)
        {
            var panel = MenuPanel("提前完成总任务？");
            var info = Ui.Text("还有 " + task.Stages.Count(s => !s.Done) + " 个阶段未完成。完成总任务后，未完成的阶段会保留进度并一起移出待办。", 12, palette.Muted);
            info.TextWrapping = TextWrapping.Wrap; info.Margin = new Thickness(8, 6, 8, 10); panel.Children.Add(info);
            MenuAction(panel, "继续执行", "继续执行", delegate { Keyboard.Focus(back); });
            MenuAction(panel, "完成总任务", "确认完成总任务", delegate { controller.Tasks.Complete(task, true, day); });
            ShowOverlay(panel, 274, back);
        }
    }

    public sealed partial class TaskComposer
    {
        internal void ConsumePlanDraft(TaskDraft draft)
        {
            if (owner.Note.Drafts.Count != 1 || owner.Note.Drafts[0] != draft) return;
            owner.Note.Drafts.Clear();
            Rebuild(); controller.Changed();
        }
    }
}
