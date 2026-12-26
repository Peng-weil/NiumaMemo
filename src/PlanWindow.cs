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

        internal void EditPlan(PlannerTask task, string stageId = null)
        {
            if (task != null && (task.NoteId != Note.Id || task.Done || task.Repeat != null || !controller.Store.PlannerTasks.Contains(task))) return;
            board.CommitEditing();
            if (task != null) { controller.CancelRecognition(task); RefreshPlanner(); }
            var draft = task == null && Note.Drafts.Count == 1 && Note.Drafts[0].Repeat == null ? Note.Drafts[0] : null;
            string text = task != null ? task.Text : draft == null ? "" : draft.Text;
            string project = task != null ? task.ProjectId :
                draft != null && (draft.ProjectChosen || !String.IsNullOrWhiteSpace(text)) ? draft.ProjectId : Project.DefaultId(Note.ProjectFilter);
            DateTime date;
            DateTime? due = task != null ? (task.MonthOnly ? null : task.DueDate) :
                draft != null && Planner.TryDate(draft.DueOn, selectedDay, out date) ? (DateTime?)date : null;
            var originalStages = task == null ? null : task.Stages;
            string originalDue = task == null ? null : task.DueOn;
            bool originalMonth = task != null && task.MonthOnly;
            var reference = controller.SchedulingDay(selectedDay);
            var editor = new PlanEditor(this, controller, palette, reference, text, due, project, originalStages,
                task != null && !task.ProjectEvent ? task.DateLabel : null,
                delegate { CloseOverlay(true); },
                delegate(string title, DateTime finalDate, string projectId, List<PlanStage> stages)
                {
                    if (task != null && (!Object.ReferenceEquals(originalStages, task.Stages) || task.Text != text || task.ProjectId != project || task.DueOn != originalDue || task.MonthOnly != originalMonth))
                        throw new ArgumentException("任务已有更新，请重新打开。");
                    string original = planEditor.SourceTitle ?? (task == null ? text.Trim() : null);
                    bool consume = task == null && draft != null && draft.Text == text;
                    var saved = controller.Tasks.SavePlan(task, title, finalDate, projectId, stages, selectedDay, Note.Id,
                        original, planEditor.CalendarLabel, consume ? draft.CommitId : null);
                    if (consume) composer.ConsumePlanDraft(draft);
                    CloseOverlay(false);
                    controller.Flush();
                    AfterAdd(new List<PlannerTask> { saved });
                    if (task == null) composer.FocusFirst();
                });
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
