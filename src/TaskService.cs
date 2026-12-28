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
            public string PreviousPlanCompletion;
            public DateTime Day;
            public CompletionDate ActualDate;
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
        internal PlannerTask UndoTargetFor(string noteId)
        {
            var step = StepFor(noteId);
            return step == null ? null : step.Task;
        }
        internal bool CanUndoFor(string noteId) { return UndoTargetFor(noteId) != null; }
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
            if (step.ActualDate != null && step.ActualDate.Original.HasValue) return "撤销完成日期修改";
            return step.RemovedIndex < 0 ? "撤销完成" : "撤销删除";
        }
        internal string CompletionMessageFor(string noteId)
        {
            var step = StepFor(noteId);
            if (step == null || step.Task == null) return "";
            if (step.Stage != null && step.Stage.Done && step.Task.Done)
                return "已完成全部阶段 · " + TaskCaption.Read(step.Task.Text).Title;
            if (step.Stage != null) return (step.Stage.Done ? "已完成阶段：" : "已重开阶段：") + step.Stage.Text;
            if (step.ActualDate != null) return step.ActualDate.Message(step.Day);
            return (step.RemovedIndex < 0 ? "已完成：" : "已删除：") + TaskCaption.Read(step.Task.Text).Title;
        }
        void SetUndo(PlannerTask task, int index = -1, PlanStage stage = null, DateTime day = default(DateTime))
        {
            lastUndoNote = task.NoteId ?? "";
            undoByNote[lastUndoNote] = new UndoStep {
                Task = task, RemovedIndex = index, Stage = stage, Day = day.Date,
                PreviousStageCompletion = stage == null ? null : stage.CompletedOn,
                PreviousPlanCompletion = task.CompletedOn,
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
        void CheckProjectChoice(string id, Project pending)
        {
            if (pending == null) { CheckProjectId(id); return; }
            if (pending.Id != id || Project.DefaultId(id) == null || Project.Find(store, id) != null)
                throw new ArgumentException("项目已有更新，请重新选择。");
            pending.Name = Project.Validate(store, null, pending.Name, pending.Color);
        }
        public Project CreateProject(string name, int color)
        {
            return CreateProject(new Project { Name = name, Color = color });
        }
        internal Project CreateProject(Project project)
        {
            if (project == null || Project.DefaultId(project.Id) == null || Project.Find(store, project.Id) != null)
                throw new ArgumentException("项目已变化，请重新选择");
            project.Name = Project.Validate(store, null, project.Name, project.Color);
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
            var remaining = new HashSet<string>(store.Projects.Select(p => p.Id));
            foreach (Note note in store.Notes)
            {
                if (note.ProjectFilter == project.Id) note.ProjectFilter = null;
                ProjectOrder.Prune(note, remaining);
                foreach (TaskDraft draft in note.Drafts)
                    if (draft.ProjectId == project.Id) Project.Detach(draft);
            }
            Notify();
        }
        static DateTime ValidateDraft(TaskDraft draft, DateTime day, DateTime created)
        {
            if (!MemoTag.Valid(draft.Tags)) throw new ArgumentException("请检查标签名称、分类和数量。");
            DateTime date;
            if (!String.IsNullOrEmpty(draft.DueOn) && !Planner.TryDate(draft.DueOn, day, out date)) throw new ArgumentException("截止日期无效");
            if (!String.IsNullOrEmpty(draft.Repeat) && !Planner.IsRepeat(draft.Repeat)) throw new ArgumentException("重复方式无效");
            if (!String.IsNullOrEmpty(draft.DueOn) && Planner.IsRepeat(draft.Repeat)) throw new ArgumentException("重复任务不能同时设置一次性截止日期");
            if (draft.ScheduleFrom == null) return day.Date;
            if (!Planner.IsRepeat(draft.Repeat) || !Planner.TryDate(draft.ScheduleFrom, day, out date) ||
                Planner.DateKey(date) != draft.ScheduleFrom || date < created.Date)
                throw new ArgumentException("重复任务的开始日期不能早于创建日期");
            return date;
        }
        public List<PlannerTask> Add(IEnumerable<TaskDraft> drafts, DateTime day, string noteId)
        {
            return Add(drafts, day, noteId, new List<Project>());
        }
        internal List<PlannerTask> Add(IEnumerable<TaskDraft> drafts, DateTime day, string noteId, IList<Project> newProjects)
        {
            List<TaskDraft> valid = drafts.Where(d => !String.IsNullOrWhiteSpace(d.Text)).ToList();
            // A project and its first task appear together, after the whole batch validates.
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>();
            foreach (var project in newProjects)
            {
                if (project == null || Project.DefaultId(project.Id) == null || !ids.Add(project.Id) ||
                    Project.Find(store, project.Id) != null)
                    throw new ArgumentException("新增项目与现有项目冲突，请重新选择。");
                project.Name = Project.Validate(store, null, project.Name, project.Color);
                if (!names.Add(project.Name) || !valid.Any(d => d.ProjectId == project.Id))
                    throw new ArgumentException("请核对新增项目及任务归属。");
            }
            foreach (TaskDraft draft in valid)
            {
                if (!ids.Contains(draft.ProjectId)) CheckProjectId(draft.ProjectId);
                ValidateDraft(draft, day, day);
            }
            List<PlannerTask> added = new List<PlannerTask>();
            store.Projects.AddRange(newProjects);
            foreach (TaskDraft draft in valid)
            {
                DateTime due; bool dated = Planner.TryDate(draft.DueOn, day, out due);
                PlannerTask task = new PlannerTask { Text = draft.Text.Trim(), CreatedOn = Planner.DateKey(day), DueOn = dated ? Planner.DateKey(due) : null,
                    Repeat = Planner.IsRepeat(draft.Repeat) ? draft.Repeat : null, ScheduleFrom = draft.ScheduleFrom, ProjectId = draft.ProjectId,
                    NoteId = noteId ?? "", Order = NextOrder(noteId, dated) };
                if (draft.CommitId != null && !store.PlannerTasks.Any(t => t.Id == draft.CommitId)) task.Id = draft.CommitId;
                CopyInsight(task, draft);
                store.PlannerTasks.Add(task); added.Add(task);
            }
            if (added.Count > 0) Notify(); return added;
        }

        // Populate the review form from stored fields, without reinterpreting the
        // title. In particular hidden tags and explicit empty lists belong to the user.
        internal static TaskDraft EditDraft(PlannerTask task)
        {
            var tags = MemoTag.CopyOf(MemoTag.Read(task));
            return new TaskDraft {
                CommitId = task.Id, Text = task.Text, OriginalText = task.OriginalText,
                DueOn = task.DueOn, Repeat = task.Repeat,
                ScheduleFrom = task.Repeat == null ? null : Planner.DateKey(task.ScheduleStart),
                ProjectId = Project.DefaultId(task.ProjectId), ProjectChosen = true, Tags = tags,
                Insight = new TaskInsight {
                    Title = task.Text, Metric = task.Metric, Tags = MemoTag.CopyOf(tags),
                    DateLabel = task.DateLabel, ProjectEvent = task.ProjectEvent,
                    DueOn = task.DueOn, MonthOnly = task.MonthOnly, Tentative = task.Tentative
                }
            };
        }

        internal void UpdateTask(PlannerTask task, TaskDraft result, Project pending, DateTime day)
        {
            if (task == null || result == null || !store.PlannerTasks.Contains(task) || task.Id != result.CommitId)
                throw new ArgumentException("任务已变化，请重新打开。");
            if (task.HasStages && !task.Done) throw new ArgumentException("请在分阶段任务中编辑。");
            if (String.IsNullOrWhiteSpace(result.Text)) throw new ArgumentException("请填写任务标题。");
            string text = result.Text.Trim();
            string repeat = String.IsNullOrEmpty(result.Repeat) ? null : result.Repeat;
            DateTime anchor = ValidateDraft(result, day, task.StartDate);
            if (repeat != null && result.ScheduleFrom == null && task.Repeat != null) anchor = task.ScheduleStart;
            bool scheduleChanged = repeat != task.Repeat || (repeat != null && anchor != task.ScheduleStart);
            if (scheduleChanged && (task.Done || Planner.DoneOn(task, day) || day.Date < task.StartDate))
                throw new ArgumentException("请从待办或下次重复中修改重复安排。");

            DateTime date;
            string due = Planner.TryDate(result.DueOn, day, out date) ? Planner.DateKey(date) : null;
            var insight = result.Insight;
            bool hasPrecision = due != null && insight != null && insight.DueOn == due;
            bool monthOnly = hasPrecision && insight.MonthOnly;
            bool tentative = hasPrecision && (monthOnly || insight.Tentative);
            if (task.HasStages && (task.DueOn != due || task.MonthOnly != monthOnly || task.Tentative != tentative))
                throw new ArgumentException("已完成的分阶段任务不能修改总截止日期。");
            string projectId = Project.DefaultId(result.ProjectId);
            if (pending != null && pending.Id != projectId) pending = null;
            CheckProjectChoice(projectId, pending);

            var originalTags = MemoTag.Read(task);
            var tags = MemoTag.ForDate(result.Tags ?? originalTags, due);
            bool tagsChanged = !MemoTag.Same(originalTags, tags);
            if (!scheduleChanged && !tagsChanged && task.Text == text && task.ProjectId == projectId &&
                task.DueOn == due && task.MonthOnly == monthOnly && task.Tentative == tentative) return;

            // Nothing above this point mutates the task, its history or project list.
            BeforeEdit(task);
            if ((task.DueOn == null) != (due == null)) task.Order = NextOrder(task.NoteId, due != null);
            if (scheduleChanged) ApplyRepeat(task, repeat, day, anchor);
            if (task.Text != text && task.Metric != null && !text.Contains(task.Metric)) task.Metric = null;
            if (task.Text != text && String.IsNullOrWhiteSpace(task.OriginalText)) task.OriginalText = task.Text;
            task.Text = text;
            task.ProjectId = projectId;
            task.DueOn = due;
            task.MonthOnly = monthOnly;
            task.Tentative = tentative;
            if (tagsChanged)
            {
                var primary = tags.Where(t => !t.Hidden).OrderBy(t => t.Kind == "node" ? 0 : 1).FirstOrDefault();
                task.Tags = tags;
                task.DateLabel = primary == null ? null : primary.Text;
                task.ProjectEvent = primary != null && primary.Kind == "node";
            }
            if (pending != null) store.Projects.Add(pending);
            Notify();
        }

        public PlannerTask SavePlan(PlannerTask existing, string title, DateTime due, string projectId,
                                    List<PlanStage> stages, DateTime day, string noteId, string sourceTitle = null, string calendarLabel = null,
                                    string draftId = null)
        {
            return SavePlan(existing, title, due, projectId, stages, day, noteId, sourceTitle, calendarLabel, draftId, null, null);
        }
        internal PlannerTask SavePlan(PlannerTask existing, string title, DateTime due, string projectId,
            List<PlanStage> stages, DateTime day, string noteId, string sourceTitle, string calendarLabel,
            string draftId, Project pendingProject, List<MemoTag> draftTags)
        {
            if (existing != null)
            {
                if (!store.PlannerTasks.Contains(existing) || (existing.NoteId ?? "") != (noteId ?? ""))
                    throw new ArgumentException("当前便签中找不到这条任务。");
                if (existing.Done) throw new ArgumentException(existing.HasStages && !existing.ClosedEarly ?
                    "请先取消一个阶段的完成状态。" : "请先重新打开任务。");
                if (existing.Repeat != null) throw new ArgumentException("请先取消任务的重复安排。");
            }
            if (String.IsNullOrWhiteSpace(title)) throw new ArgumentException("请填写总任务名称。");
            if (due.Date == DateTime.MinValue) throw new ArgumentException("请设置总截止日。");
            CheckProjectChoice(projectId, pendingProject);
            if (!MemoTag.Valid(draftTags)) throw new ArgumentException("请检查草稿标签。");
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
            string previousDue = task.DueOn;
            if (task.DueOn != deadline && !task.ProjectEvent) task.DateLabel = LocalTaskParser.WorkLabel(task.DateLabel);
            if (calendarLabel != null && !task.ProjectEvent) task.DateLabel = calendarLabel;
            task.Text = title.Trim();
            task.ProjectId = projectId;
            task.DueOn = deadline;
            MemoTag.Reschedule(task, previousDue, calendarLabel);
            task.MonthOnly = task.Tentative = false;
            task.Stages = prepared;
            task.RefreshStageCompletion();
            if (!String.IsNullOrEmpty(sourceTitle) && task.Text != sourceTitle && String.IsNullOrEmpty(task.OriginalText))
                task.OriginalText = sourceTitle;
            if (draftTags != null) task.Tags = MemoTag.ForDate(draftTags, deadline);
            // No observable project until its complete plan is valid.
            if (pendingProject != null) store.Projects.Add(pendingProject);
            if (existing == null) store.PlannerTasks.Add(task);
            Notify();
            return task;
        }
        public void SetStageDone(PlannerTask task, PlanStage stage, bool done, DateTime day)
        {
            if (task == null || stage == null || !store.PlannerTasks.Contains(task) || !task.HasStages ||
                !task.Stages.Contains(stage) || stage.Done == done) return;
            if (task.Done)
            {
                if (done || task.ClosedEarly || day.Date < task.ScheduleStart ||
                    (task.CompletedDays != null && task.CompletedDays.Contains(Planner.DateKey(day)))) return;
            }
            else if (!Planner.IsPending(task, day)) return;
            BeforeEdit(task);
            SetUndo(task, stage: stage);
            stage.CompletedOn = done ? Planner.DateKey(day) : null;
            task.RefreshStageCompletion();
            Notify();
        }
        static void CopyInsight(PlannerTask task, TaskDraft draft)
        {
            task.OriginalText = draft.OriginalText;
            var tags = draft.Tags ?? MemoTag.Recognized(draft.Insight);
            task.Tags = tags.Count == 0 && draft.Tags == null ? null : MemoTag.ForDate(tags, task.DueOn);
            if (draft.Insight == null) return;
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
            if (MemoTag.Same(MemoTag.Read(task), result.Tags ?? MemoTag.Recognized(result.Insight)) &&
                task.Text == result.Text && task.DueOn == result.DueOn && task.DateLabel == result.Insight.DateLabel &&
                task.Metric == result.Insight.Metric && task.MonthOnly == result.Insight.MonthOnly &&
                task.Tentative == result.Insight.Tentative && task.ProjectEvent == result.Insight.ProjectEvent) return false;
            if ((task.DueOn == null) != (result.DueOn == null)) task.Order = NextOrder(task.NoteId, result.DueOn != null);
            task.Text = result.Text;
            task.DueOn = result.DueOn;
            CopyInsight(task, result);
            Notify();
            return true;
        }

        internal void SetTags(PlannerTask task, List<MemoTag> tags)
        {
            if (!store.PlannerTasks.Contains(task)) throw new ArgumentException("任务已变化，请重新打开。");
            var next = MemoTag.Edited(MemoTag.Read(task), tags);
            BeforeEdit(task);
            task.Tags = next;
            Notify();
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
        { SetDeadline(task, date, null); }

        internal void SetDeadline(PlannerTask task, DateTime? date, TaskInsight schedule)
        {
            if (!store.PlannerTasks.Contains(task) || Planner.IsRepeat(task.Repeat)) return;
            if (task.HasStages && (!date.HasValue || task.Stages.Any(s => s.DueDate > date.Value.Date))) return;
            bool oldGroup = task.DueDate.HasValue; string value = date.HasValue ? Planner.DateKey(date.Value) : null;
            // Confirming even the suggested day in the calendar makes it a firm deadline.
            if (task.DueOn == value && !task.MonthOnly && !task.Tentative && schedule == null) return;
            BeforeEdit(task);
            if (oldGroup != date.HasValue) task.Order = NextOrder(task.NoteId, date.HasValue);
            var previous = task.DueOn;
            task.DueOn = value;
            MemoTag.Reschedule(task, previous, schedule == null ? null : schedule.DateLabel);
            if (!task.ProjectEvent && (previous != value || schedule != null))
                task.DateLabel = schedule == null ? LocalTaskParser.WorkLabel(task.DateLabel) : schedule.DateLabel;
            task.Tentative = date.HasValue && schedule != null && schedule.Tentative;
            task.MonthOnly = false;
            Notify();
        }
        public void SetRepeat(PlannerTask task, string repeat, DateTime day, DateTime? start = null)
        {
            if (String.IsNullOrEmpty(repeat)) repeat = null;
            if (!store.PlannerTasks.Contains(task) || task.HasStages || day.Date < task.StartDate) return;
            if (repeat != null && !Planner.IsRepeat(repeat)) return;
            DateTime anchor = repeat == null || !start.HasValue ? day.Date : start.Value.Date;
            if (anchor < task.StartDate) throw new ArgumentException("重复任务的开始日期不能早于创建日期");
            if (task.Repeat == repeat && (repeat == null || !start.HasValue || task.ScheduleStart == anchor)) return;
            BeforeEdit(task);
            if (task.DueDate.HasValue)
            {
                task.Order = NextOrder(task.NoteId, false);
                var previous = task.DueOn;
                task.DueOn = null; task.MonthOnly = task.Tentative = false;
                MemoTag.Reschedule(task, previous, null);
            }
            if (repeat != null && !task.ProjectEvent) task.DateLabel = null;
            ApplyRepeat(task, repeat, day, anchor);
            Notify();
        }

        void ApplyRepeat(PlannerTask task, string repeat, DateTime day, DateTime anchor)
        {
            // Keep the selected day's state when switching schedule. Completions
            // from other days remain visible on their original dates.
            Planner.ArchiveCompletion(task);
            if (!CompletionDate.SameSchedule(task, repeat, anchor)) task.CompletedFor = null;
            var step = StepFor(task.NoteId);
            if (step != null && step.Task == task && step.ActualDate != null) ClearUndo(task.NoteId);
            task.ScheduleFrom = Planner.DateKey(anchor);
            task.Repeat = repeat;
            if (repeat == null && Planner.DoneOn(task, day))
            {
                task.CompletedDays.Remove(task.ScheduleFrom);
                task.Done = true;
                task.CompletedOn = task.ScheduleFrom;
            }
        }
        internal bool CompleteOn(CompletionDate choice, DateTime actual)
        {
            actual = actual.Date;
            if (choice == null || !store.PlannerTasks.Contains(choice.Task) || !choice.Current() ||
                choice.Error(actual) != null) return false;
            if (choice.Original == actual) return true;
            var task = choice.Task;
            BeforeEdit(task);
            SetUndo(task, day: actual);
            StepFor(task.NoteId).ActualDate = choice;
            choice.Apply(task, actual);
            Notify();
            return true;
        }
        internal bool HasActualDateNotice(string noteId)
        {
            var step = StepFor(noteId);
            return step != null && step.ActualDate != null;
        }
        public void Complete(PlannerTask task, bool done, DateTime day)
        {
            if (!done && task != null && task.Done) day = WorkDates.FinishedOn(task, day) ?? day;
            if (!store.PlannerTasks.Contains(task) || !Planner.CanToggleCompletion(task, done, day)) return;
            if (done)
            {
                SetUndo(task, day: day);
            }
            else
            {
                var step = StepFor(task.NoteId);
                if (step != null && step.Task == task && step.Stage == null &&
                    (step.Day == day.Date || step.ActualDate != null)) ClearUndo(task.NoteId);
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
                task.CompletedOn = step.PreviousPlanCompletion;
                task.Done = task.CompletedOn != null;
            }
            else if (step.RemovedIndex >= 0)
            {
                // Reuse the original position even if a new task has taken its order.
                var group = OrderGroup(noteId, task.DueDate.HasValue);
                if (group.Any(t => t.Order == task.Order))
                    foreach (PlannerTask t in group.Where(t => t.Order >= task.Order)) t.Order++;
                store.PlannerTasks.Insert(Math.Min(step.RemovedIndex, store.PlannerTasks.Count), task);
            }
            else if (step.ActualDate != null) step.ActualDate.Undo(step.Day);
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
                (source.NoteId ?? "") != (target.NoteId ?? "") || source.DueDate.HasValue != target.DueDate.HasValue ||
                (source.Repeat == null) != (target.Repeat == null)) return false;
            List<PlannerTask> ordered = OrderGroup(source.NoteId, source.DueDate.HasValue).OrderBy(t => t.Order).ToList();
            if (source.DueDate.HasValue)
            {
                var note = store.Notes.FirstOrDefault(n => n.Id == source.NoteId);
                if (note != null && !note.ManualDeadlineOrder)
                {
                    // Start from the visible order. Sorting a tie should not disable date ordering.
                    ordered = WorkDates.ByDeadline(ordered).ToList();
                    if (ordered.IndexOf(source) == ordered.IndexOf(target) + (after ? 1 : -1)) return true;
                    note.ManualDeadlineOrder = WorkDates.Deadline(source) != WorkDates.Deadline(target) ||
                        source.MonthOnly != target.MonthOnly || source.Tentative != target.Tentative;
                }
            }
            ordered.Remove(source); int index = ordered.IndexOf(target) + (after ? 1 : 0); ordered.Insert(index, source);
            long order = 0; foreach (PlannerTask task in ordered) task.Order = ++order;
            Notify(); return true;
        }
    }
}
