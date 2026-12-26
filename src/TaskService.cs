using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    public sealed class TaskService
    {
        readonly NoteStore store;
        sealed class UndoStep
        {
            public PlannerTask Task;
            public PlanStage Stage;
            public string PreviousStageCompletion;
            public DateTime Day;
            public int RemovedIndex;
            public int Revision;
        }
        readonly Dictionary<string, UndoStep> undoByNote = new Dictionary<string, UndoStep>(StringComparer.Ordinal);
        string lastUndoNote;
        public event EventHandler Changed;
        internal event Action<PlannerTask> Editing;
        void BeforeEdit(PlannerTask task) { if (Editing != null) Editing(task); }
        UndoStep StepFor(string noteId)
        {
            UndoStep step;
            return undoByNote.TryGetValue(noteId ?? "", out step) ? step : null;
        }
        internal bool CanUndoFor(string noteId)
        {
            var step = StepFor(noteId);
            return step != null && step.Task != null;
        }
        internal int UndoRevisionFor(string noteId)
        {
            var step = StepFor(noteId);
            return step == null ? 0 : step.Revision;
        }
        internal string UndoLabelFor(string noteId)
        {
            var step = StepFor(noteId);
            if (step == null || step.Task == null) return "";
            if (step.Stage != null) return step.Stage.Done ? "撤销阶段完成" : "恢复阶段完成";
            return step.RemovedIndex < 0 ? "撤销完成" : "撤销删除";
        }
        internal string CompletionMessageFor(string noteId)
        {
            var step = StepFor(noteId);
            if (step == null || step.Task == null) return "";
            if (step.Stage != null) return (step.Stage.Done ? "已完成阶段：" : "已重开阶段：") + step.Stage.Text;
            return (step.RemovedIndex < 0 ? "已完成：" : "已删除：") + step.Task.Text;
        }
        void SetUndo(PlannerTask task, int index = -1, PlanStage stage = null, DateTime day = default(DateTime))
        {
            lastUndoNote = task.NoteId ?? "";
            undoByNote[lastUndoNote] = new UndoStep {
                Task = task, RemovedIndex = index, Stage = stage, Day = day.Date,
                PreviousStageCompletion = stage == null ? null : stage.CompletedOn,
                Revision = UndoRevisionFor(lastUndoNote) + 1
            };
            UndoRevision++;
        }
        void ClearUndo(string noteId)
        {
            // Retain the revision so the originating window dismisses its notice.
            undoByNote[noteId ?? ""] = new UndoStep { Revision = UndoRevisionFor(noteId) + 1 };
            UndoRevision++;
        }
        // Existing single-note callers use the last action. Windows always pass an explicit note ID.
        public int UndoRevision { get; private set; }
        public bool CanUndoCompletion { get { return CanUndoFor(lastUndoNote); } }
        internal string UndoLabel { get { return UndoLabelFor(lastUndoNote); } }
        public string CompletionMessage { get { return CompletionMessageFor(lastUndoNote); } }
        public bool UndoCompletion() { return UndoCompletion(lastUndoNote); }
        internal void ResetHistory() { undoByNote.Clear(); lastUndoNote = null; UndoRevision++; }
        public TaskService(NoteStore store)
        {
            this.store = store;
            foreach (var group in store.PlannerTasks.GroupBy(t => new { Note = t.NoteId ?? "", Dated = t.DueDate.HasValue }))
            {
                if (group.Any(t => t.Order <= 0) || group.Select(t => t.Order).Distinct().Count() != group.Count())
                {
                    IEnumerable<PlannerTask> ordered = group.All(t => t.Order <= 0) ? (group.Key.Dated ? group.OrderBy(t => t.DueDate).ThenBy(t => t.StartDate) : group.OrderBy(t => t.StartDate)) : group.OrderBy(t => t.Order <= 0 ? Int64.MaxValue : t.Order);
                    long order = 0; foreach (PlannerTask task in ordered.ToList()) task.Order = ++order;
                }
            }
        }
        IEnumerable<PlannerTask> OrderGroup(string noteId, bool dated)
        { return store.PlannerTasks.Where(t => (t.NoteId ?? "") == (noteId ?? "") && t.DueDate.HasValue == dated); }
        long NextOrder(string noteId, bool dated)
        { return OrderGroup(noteId, dated).Select(t => t.Order).DefaultIfEmpty(0).Max() + 1; }
        void Notify() { if (Changed != null) Changed(this, EventArgs.Empty); }
        void CheckProjectId(string id)
        {
            if (id != null && Project.Find(store, id) == null) throw new ArgumentException("找不到这个项目，请重新选择。");
        }
        public Project CreateProject(string name, int color)
        {
            var project = new Project { Name = Project.Validate(store, null, name, color), Color = color };
            store.Projects.Add(project);
            Notify();
            return project;
        }
        public void EditProject(Project project, string name, int color)
        {
            if (project == null || !store.Projects.Contains(project)) throw new ArgumentException("找不到这个项目，请重新选择。");
            name = Project.Validate(store, project, name, color);
            if (project.Name == name && project.Color == color) return;
            project.Name = name;
            project.Color = color;
            Notify();
        }
        public void SetProject(PlannerTask task, string projectId)
        {
            if (task == null || !store.PlannerTasks.Contains(task) || task.ProjectId == projectId) return;
            CheckProjectId(projectId);
            task.ProjectId = projectId;
            Notify();
        }
        public void RemoveProject(Project project)
        {
            if (project == null || !store.Projects.Remove(project)) return;
            foreach (PlannerTask task in store.PlannerTasks)
                if (task.ProjectId == project.Id) task.ProjectId = null;
            // Deleted tasks may be waiting in several notes' undo buffers.
            foreach (var step in undoByNote.Values)
                if (step.Task != null && step.Task.ProjectId == project.Id) step.Task.ProjectId = null;
            foreach (Note note in store.Notes)
            {
                if (note.ProjectFilter == project.Id) note.ProjectFilter = null;
                foreach (TaskDraft draft in note.Drafts)
                {
                    if (draft.ProjectId != project.Id) continue;
                    draft.ProjectId = null;
                    draft.ProjectChosen = true;
                }
            }
            Notify();
        }
        public List<PlannerTask> Add(IEnumerable<TaskDraft> drafts, DateTime day, string noteId)
        {
            List<TaskDraft> valid = drafts.Where(d => !String.IsNullOrWhiteSpace(d.Text)).ToList();
            foreach (TaskDraft draft in valid)
            {
                CheckProjectId(draft.ProjectId);
                DateTime date;
                if (!String.IsNullOrEmpty(draft.DueOn) && !Planner.TryDate(draft.DueOn, day, out date)) throw new ArgumentException("截止日期无效");
                if (!String.IsNullOrEmpty(draft.Repeat) && !Planner.IsRepeat(draft.Repeat)) throw new ArgumentException("重复方式无效");
                if (!String.IsNullOrEmpty(draft.DueOn) && Planner.IsRepeat(draft.Repeat)) throw new ArgumentException("重复任务不能同时设置一次性截止日期");
            }
            List<PlannerTask> added = new List<PlannerTask>();
            foreach (TaskDraft draft in valid)
            {
                DateTime due; bool dated = Planner.TryDate(draft.DueOn, day, out due);
                PlannerTask task = new PlannerTask { Text = draft.Text.Trim(), CreatedOn = Planner.DateKey(day), DueOn = dated ? Planner.DateKey(due) : null,
                    Repeat = Planner.IsRepeat(draft.Repeat) ? draft.Repeat : null, ProjectId = draft.ProjectId,
                    NoteId = noteId ?? "", Order = NextOrder(noteId, dated) };
                if (draft.CommitId != null && !store.PlannerTasks.Any(t => t.Id == draft.CommitId)) task.Id = draft.CommitId;
                CopyInsight(task, draft);
                store.PlannerTasks.Add(task); added.Add(task);
            }
            if (added.Count > 0) Notify(); return added;
        }
        public PlannerTask SavePlan(PlannerTask existing, string title, DateTime due, string projectId,
                                    List<PlanStage> stages, DateTime day, string noteId, string sourceTitle = null, string calendarLabel = null,
                                    string draftId = null)
        {
            if (existing != null)
            {
                if (!store.PlannerTasks.Contains(existing) || (existing.NoteId ?? "") != (noteId ?? ""))
                    throw new ArgumentException("当前便签中找不到这条任务。");
                if (existing.Done) throw new ArgumentException("请先取消总任务的完成状态。");
                if (existing.Repeat != null) throw new ArgumentException("请先取消任务的重复安排。");
            }
            if (String.IsNullOrWhiteSpace(title)) throw new ArgumentException("请填写总任务名称。");
            if (due.Date == DateTime.MinValue) throw new ArgumentException("请设置总截止日。");
            CheckProjectId(projectId);
            // Validate a detached copy before changing any live task or cancelling recognition.
            List<PlanStage> prepared = PlanStage.Prepare(stages, due);
            PlannerTask task = existing ?? new PlannerTask { CreatedOn = Planner.DateKey(day), NoteId = noteId ?? "" };
            if (existing == null && draftId != null && !store.PlannerTasks.Any(t => t.Id == draftId)) task.Id = draftId;
            if (task.HasStages)
            {
                // The editor owns names and dates; the live task owns completions.
                var progress = task.Stages.ToDictionary(s => s.Id, s => s.CompletedOn);
                foreach (PlanStage stage in prepared)
                {
                    string completed;
                    stage.CompletedOn = progress.TryGetValue(stage.Id, out completed) ? completed : null;
                }
            }
            if (existing != null)
            {
                BeforeEdit(task);
                var step = StepFor(task.NoteId);
                if (step != null && step.Task == task && step.Stage != null) ClearUndo(task.NoteId);
            }
            if (!task.DueDate.HasValue) task.Order = NextOrder(task.NoteId, true);
            string deadline = Planner.DateKey(due);
            if (task.DueOn != deadline && !task.ProjectEvent) task.DateLabel = LocalTaskParser.WorkLabel(task.DateLabel);
            if (calendarLabel != null && !task.ProjectEvent) task.DateLabel = calendarLabel;
            task.Text = title.Trim();
            task.ProjectId = projectId;
            task.DueOn = deadline;
            task.MonthOnly = task.Tentative = false;
            task.Stages = prepared;
            if (!String.IsNullOrEmpty(sourceTitle) && task.Text != sourceTitle && String.IsNullOrEmpty(task.OriginalText))
                task.OriginalText = sourceTitle;
            if (existing == null) store.PlannerTasks.Add(task);
            Notify();
            return task;
        }
        public void SetStageDone(PlannerTask task, PlanStage stage, bool done, DateTime day)
        {
            if (task == null || stage == null || !store.PlannerTasks.Contains(task) || !task.HasStages ||
                !task.Stages.Contains(stage) || stage.Done == done || !Planner.IsPending(task, day)) return;
            BeforeEdit(task);
            SetUndo(task, stage: stage);
            stage.CompletedOn = done ? Planner.DateKey(day) : null;
            Notify();
        }
        static void CopyInsight(PlannerTask task, TaskDraft draft)
        {
            if (draft.Insight == null) return;
            task.OriginalText = draft.OriginalText;
            task.Metric = draft.Insight.Metric;
            task.DateLabel = draft.Insight.DateLabel;
            task.MonthOnly = task.DueOn != null && draft.Insight.MonthOnly;
            task.ProjectEvent = draft.Insight.ProjectEvent && task.DateLabel != null;
            task.Tentative = task.DueOn != null && (task.MonthOnly || draft.Insight.Tentative);
        }

        // Merge only recognition fields. Identity, manual ordering, project and
        // completion history always belong to the task that was committed locally.
        internal bool ApplyRecognition(PlannerTask task, TaskDraft result)
        {
            if (!store.PlannerTasks.Contains(task) || task.Done || task.Repeat != null || task.HasStages ||
                result.Insight == null || result.Insight.NeedsDate || String.IsNullOrWhiteSpace(result.Text)) return false;
            if (task.Text == result.Text && task.DueOn == result.DueOn && task.DateLabel == result.Insight.DateLabel &&
                task.Metric == result.Insight.Metric && task.MonthOnly == result.Insight.MonthOnly &&
                task.Tentative == result.Insight.Tentative && task.ProjectEvent == result.Insight.ProjectEvent) return false;
            if ((task.DueOn == null) != (result.DueOn == null)) task.Order = NextOrder(task.NoteId, result.DueOn != null);
            task.Text = result.Text;
            task.DueOn = result.DueOn;
            CopyInsight(task, result);
            Notify();
            return true;
        }

        public bool Rename(PlannerTask task, string text)
        {
            if (!store.PlannerTasks.Contains(task) || String.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            if (task.Text != text)
            {
                BeforeEdit(task);
                if (task.ProjectEvent || LocalTaskParser.WorkLabel(task.DateLabel) != null)
                {
                    // A separate badge is independent of a short, editable title.
                    string next = LocalTaskParser.WorkLabel(text);
                    if (next != null || (task.DateLabel != null && task.Text.Contains(task.DateLabel)))
                        task.DateLabel = next;
                    task.ProjectEvent = task.DateLabel != null;
                }
                task.Text = text;
                if (task.Metric != null)
                {
                    TaskInsight revised = LocalTaskParser.Parse(text, task.StartDate);
                    task.Metric = revised == null ? null : revised.Metric;
                }
                Notify();
            }
            return true;
        }
        public void SetDeadline(PlannerTask task, DateTime? date)
        {
            if (!store.PlannerTasks.Contains(task) || Planner.IsRepeat(task.Repeat)) return;
            if (task.HasStages && (!date.HasValue || task.Stages.Any(s => s.DueDate > date.Value.Date))) return;
            bool oldGroup = task.DueDate.HasValue; string value = date.HasValue ? Planner.DateKey(date.Value) : null;
            if (task.DueOn == value && !task.MonthOnly) return;
            BeforeEdit(task);
            if (oldGroup != date.HasValue) task.Order = NextOrder(task.NoteId, date.HasValue);
            task.DueOn = value;
            if (!task.ProjectEvent) task.DateLabel = LocalTaskParser.WorkLabel(task.DateLabel);
            if (task.MonthOnly || !date.HasValue) task.Tentative = false;
            task.MonthOnly = false;
            Notify();
        }
        public void SetRepeat(PlannerTask task, string repeat, DateTime day)
        {
            if (String.IsNullOrEmpty(repeat)) repeat = null;
            if (!store.PlannerTasks.Contains(task) || task.HasStages || task.Repeat == repeat || day.Date < task.StartDate) return;
            if (repeat != null && !Planner.IsRepeat(repeat)) return;
            BeforeEdit(task);
            if (task.DueDate.HasValue) { task.Order = NextOrder(task.NoteId, false); task.DueOn = null; task.MonthOnly = task.Tentative = false; }
            if (repeat != null && !task.ProjectEvent) task.DateLabel = null;

            // Keep the selected day's state when switching schedule. Completions
            // from other days remain visible on their original dates.
            Planner.ArchiveCompletion(task);
            task.ScheduleFrom = Planner.DateKey(day);
            task.Repeat = repeat;
            if (repeat == null && Planner.DoneOn(task, day))
            {
                task.CompletedDays.Remove(task.ScheduleFrom);
                task.Done = true;
                task.CompletedOn = task.ScheduleFrom;
            }
            Notify();
        }
        public void Complete(PlannerTask task, bool done, DateTime day)
        {
            if (!store.PlannerTasks.Contains(task) || Planner.DoneOn(task, day) == done) return;
            if (done)
            {
                if (!Planner.IsPending(task, day)) return;
                SetUndo(task, day: day);
            }
            else
            {
                var step = StepFor(task.NoteId);
                if (step != null && step.Task == task && step.Stage == null && step.Day == day.Date) ClearUndo(task.NoteId);
            }
            BeforeEdit(task);
            Planner.Complete(task, done, day); Notify();
        }
        public void Remove(PlannerTask task)
        {
            int index = store.PlannerTasks.IndexOf(task);
            if (index < 0) return;
            BeforeEdit(task);
            SetUndo(task, index);
            store.PlannerTasks.RemoveAt(index); Notify();
        }
        internal bool UndoCompletion(string noteId)
        {
            var step = StepFor(noteId);
            if (step == null || step.Task == null) return false;
            var task = step.Task;
            if (step.Stage != null)
            {
                if (!store.PlannerTasks.Contains(task) || !task.HasStages || !task.Stages.Contains(step.Stage))
                { ClearUndo(noteId); Notify(); return false; }
                step.Stage.CompletedOn = step.PreviousStageCompletion;
            }
            else if (step.RemovedIndex >= 0)
            {
                // Reuse the original position even if a new task has taken its order.
                var group = OrderGroup(noteId, task.DueDate.HasValue);
                if (group.Any(t => t.Order == task.Order))
                    foreach (PlannerTask t in group.Where(t => t.Order >= task.Order)) t.Order++;
                store.PlannerTasks.Insert(Math.Min(step.RemovedIndex, store.PlannerTasks.Count), task);
            }
            else Planner.Complete(task, false, step.Day);
            ClearUndo(noteId); Notify(); return true;
        }
        public bool Move(string sourceId, string targetId, bool after, DateTime day)
        {
            PlannerTask source = store.PlannerTasks.FirstOrDefault(t => t.Id == sourceId), target = store.PlannerTasks.FirstOrDefault(t => t.Id == targetId);
            return source != null && target != null && Planner.IsPending(source, day) && Planner.IsPending(target, day) && Move(sourceId, targetId, after);
        }
        public bool Move(string sourceId, string targetId, bool after)
        {
            PlannerTask source = store.PlannerTasks.FirstOrDefault(t => t.Id == sourceId), target = store.PlannerTasks.FirstOrDefault(t => t.Id == targetId);
            if (source == null || target == null || source == target || source.Done || target.Done ||
                (source.NoteId ?? "") != (target.NoteId ?? "") || source.DueDate.HasValue != target.DueDate.HasValue) return false;
            List<PlannerTask> ordered = OrderGroup(source.NoteId, source.DueDate.HasValue).OrderBy(t => t.Order).ToList();
            ordered.Remove(source); int index = ordered.IndexOf(target) + (after ? 1 : 0); ordered.Insert(index, source);
            long order = 0; foreach (PlannerTask task in ordered) task.Order = ++order;
            Notify(); return true;
        }
    }
}
