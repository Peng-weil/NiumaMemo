using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightNote
{
    public sealed partial class NoteWindow
    {
        TaskReview reviewEditor;
        UIElement reviewPlate;
        IInputElement reviewReturn;

        internal bool OverlayOpen { get { return overlay != null && overlay.Visibility == Visibility.Visible; } }

        bool KeepReviewOpen(bool restoreFocus)
        {
            if (reviewEditor == null) return false;
            if (restoreFocus && reviewPlate != null)
            {
                openCommands = null;
                var focus = returnFocus;
                overlay.Children.Clear();
                overlay.Children.Add(reviewPlate);
                reviewPlate = null;
                returnFocus = reviewReturn;
                reviewReturn = null;
                if (focus != null) Keyboard.Focus(focus);
                return true;
            }
            reviewEditor = null;
            reviewPlate = null;
            reviewReturn = null;
            return false;
        }

        internal void ReviewTask(TextBox input, DateTime reference, TaskDraft prepared, Project pending,
            string status, Action<TaskDraft, Project, Action> accept, string headline = null)
        {
            ShowTaskReview(input, reference, input.Text, prepared, pending, status, accept, null, headline);
        }

        internal void EditTask(PlannerTask task, IInputElement back, bool focusDetail = false)
        {
            if (OverlayOpen || task == null || task.NoteId != Note.Id || !controller.Store.PlannerTasks.Contains(task)) return;
            if (task.HasStages && !task.Done) { EditPlan(task, focusDetail: focusDetail); return; }

            // Edit a detached snapshot. A delayed recognition result should never
            // replace what the user is reviewing or change it after cancellation.
            if (controller.RecognitionStatus(task) != null)
            {
                controller.CancelRecognition(task);
                RefreshPlanner();
            }
            var day = selectedDay;
            var snapshot = ArchiveJson.Copy(task);
            var draft = TaskService.EditDraft(snapshot);
            ShowTaskReview(back, controller.SchedulingDay(day), snapshot.OriginalText ?? snapshot.Text,
                draft, null, null, delegate(TaskDraft result, Project project, Action close) {
                    if (selectedDay != day || !controller.Store.PlannerTasks.Contains(task) ||
                        task.NoteId != Note.Id || !ArchiveJson.Same(task, snapshot))
                        throw new ArgumentException("任务或日期已变化，请重新打开编辑。");
                    controller.Tasks.UpdateTask(task, result, project, day);
                    close();
                    RevealProject(task);
                    if (task.Repeat != null && (snapshot.Repeat != task.Repeat || task.ScheduleStart != snapshot.ScheduleStart))
                    {
                        var next = Recurrence.Next(task, day);
                        if (next.HasValue) Notice(WorkDates.RuleLabel(task.Repeat) + (next == day
                            ? " · 本次待完成" : " · 下次 " + Planner.FormatDate(next.Value, "yyyy.M.d")));
                    }
                    if (!ArchiveJson.Same(task, snapshot)) controller.SaveCommand();
            }, snapshot, focusDetail: focusDetail);
        }

        void ShowTaskReview(IInputElement back, DateTime reference, string original, TaskDraft prepared,
            Project pending, string status, Action<TaskDraft, Project, Action> accept, PlannerTask existing,
            string headline = null, bool focusDetail = false)
        {
            // A slow reply must not displace an open picker or a different editor.
            if (OverlayOpen) return;
            TaskReview editor = null;
            editor = new TaskReview(this, controller.Store, palette, reference, original, prepared, pending, status,
                delegate(TaskDraft result) {
                    if (reviewEditor != editor || reviewPlate != null) return;
                    accept(result, editor.PendingProject, delegate { CloseOverlay(existing != null); });
                }, delegate { if (reviewEditor == editor) CloseOverlay(true); }, existing, headline);
            reviewEditor = editor;
            ShowOverlay(editor, 390, back, focusDetail && editor.DetailField.Text.Length > 0 ? editor.DetailField : editor.TitleField);
        }
    }

    public sealed partial class TaskComposer
    {
        bool ReviewBeforeSubmit(DraftRow row, InputWorkflow flow, SubmittedTask item)
        {
            if (owner.OverlayOpen || row.Pending != null) return true;
            if (item.Source.SkipRecognition) return false;
            if (item.Automatic && controller.AutomaticRecognition)
            {
                Analyze(row);
                return true;
            }
            var parsed = item.Prepared;
            if (!flow.UnsupportedRepeat && parsed.Repeat == null && row.Model == null && !row.Draft.PreviewAttempted && flow.Intent == null &&
                parsed.Text == row.Draft.Text.Trim() && parsed.DueOn == row.Draft.DueOn &&
                (parsed.Insight == null || (!parsed.Insight.NeedsDate && MemoTag.Recognized(parsed.Insight).Count == 0)))
                return false;
            Review(row, flow, item, null);
            return true;
        }

        void Review(DraftRow row, InputWorkflow flow, SubmittedTask item, string status)
        {
            if (flow.Error != null) { owner.Notice(flow.Error); return; }
            if (owner.OverlayOpen || !rows.Contains(row) || !flow.AddsTask) return;
            var pending = flow.Proposed;
            if (pending == null && !String.IsNullOrWhiteSpace(flow.SuggestedName))
            {
                try { pending = InputWorkflow.NewProject(controller.Store, row.Draft, flow.SuggestedName); }
                catch (ArgumentException) { /* An optional suggestion must not block an ordinary task. */ }
            }
            var original = row.Draft.Text;
            var selectedDay = owner.SelectedDay;
            if (item.Prepared.Insight != null && item.Prepared.Insight.NeedsDate)
                status = "日期需要核对，已保留原文";
            if (flow.UnsupportedRepeat)
                status = "暂不支持这种周期，未设重复。可手动选择或拆成多条。";
            owner.ReviewTask(row.Input, item.ReferenceDay, item.Prepared, pending, status,
                delegate(TaskDraft result, Project chosen, Action close) {
                    if (!rows.Contains(row) || !owner.Note.Drafts.Contains(row.Draft) || row.Draft.Text != original ||
                        row.Draft.CommitId != result.CommitId || owner.SelectedDay != selectedDay || ReferenceDay != item.ReferenceDay)
                        throw new ArgumentException("输入或日期已变化，请返回重新核对");
                    var projects = new List<Project>();
                    if (chosen != null && result.ProjectId == chosen.Id) projects.Add(chosen);
                    var added = controller.Tasks.Add(new[] { result }, selectedDay, owner.Note.Id, projects);
                    close();
                    // Never feed the user's final title or their cleared fields
                    // through recognition again, even when the provider is enabled.
                    var accepted = new SubmittedTask { Source = result, Prepared = result, ReferenceDay = item.ReferenceDay };
                    FinishSubmission(new[] { row }, false, new List<SubmittedTask> { accepted }, projects, added);
                }, row.Model == null ? null : row.Model.Headline);
        }
    }
}
