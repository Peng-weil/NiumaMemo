using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LightNote
{
    public sealed partial class TaskComposer
    {
        bool AskForIntent(DraftRow row)
        {
            if (row.Pending != null) { owner.Notice("正在识别，点 AI 可取消"); return true; }
            if (row.Draft.PreviewAttempted || row.Draft.SkipRecognition || row.Draft.Repeat != null ||
                row.Draft.Text.Length > 3000 || !controller.AutomaticRecognition) return false;
            Analyze(row, true);
            return true;
        }

        // Return true for operations that should never fall through to task insertion.
        bool StartCommand(DraftRow row, InputWorkflow flow)
        {
            var c = flow.Intent;
            var d = row.Draft;
            if (flow.Error != null) throw new ArgumentException(flow.Error);
            if (c == null)
                return !flow.UnsupportedRepeat && flow.Rule == null && d.Repeat == null && InputWorkflow.MayNeedModel(d.Text) && AskForIntent(row);
            if (flow.AddsTask) return false;
            string original = d.Text;
            var day = owner.SelectedDay;
            var store = controller.Store;
            var service = controller.Tasks;
            if (d.Repeat != null || (d.DueOn != null && c.Action != "plan"))
                throw new ArgumentException("这条指令不会使用手选的日期或重复方式，请先清除它们");
            if (c.Action == "all")
            {
                ConsumeCommand(row);
                owner.FilterProjects(null);
                controller.SaveCommand();
                return true;
            }
            if (c.Action == "project")
            {
                var project = flow.Project ?? service.CreateProject(flow.PendingProject(store, d));
                ConsumeCommand(row);
                owner.FilterProjects(project.Id);
                owner.Notice((flow.Project == null ? "已新建「" : "已切换到「") + project.Name + "」");
                controller.SaveCommand();
                return true;
            }
            if (c.Action == "openNote")
            {
                var note = NamedNote(c.Target);
                ConsumeCommand(row);
                controller.ShowNote(note);
                controller.SaveCommand();
                return true;
            }
            if (c.Action == "plan")
            {
                if (rows.Count != 1) throw new ArgumentException("请单独输入分阶段任务");
                var existing = c.Target == null ? null : PendingTask(c.Target);
                if (existing != null && existing.Repeat != null)
                    throw new ArgumentException("重复任务不能拆分阶段");
                owner.EditPlan(existing, command: d, planText: c.Value);
                return true;
            }

            // Show the exact resolved record, not a model-generated description.
            string heading, summary, button;
            Action apply;
            if (c.Action == "newNote" || c.Action == "note")
            {
                bool writing = c.Action == "note";
                string name = writing || c.Value == null ? store.NextName() : FreeName(c.Value, null);
                heading = writing ? "新建笔记" : "新建便签"; button = "新建";
                summary = name + (writing ? "\n" + c.Value : "");
                apply = delegate {
                    FreeName(name, null);
                    var note = controller.NewNote();
                    note.Title = name;
                    var window = controller.GetWindow(note);
                    window.RefreshCaption();
                    if (writing) { note.Markdown = c.Value; window.RefreshOpenText(note); window.ShowNotes(); }
                };
            }
            else if (c.Action == "renameNote")
            {
                var note = c.Target == null ? owner.Note : NamedNote(c.Target);
                string old = note.Title, name = FreeName(c.Value, note);
                heading = "便签改名"; button = "保存"; summary = old + "  →  " + name;
                apply = delegate {
                    if (NamedNote(old) != note) throw ChangedTarget();
                    note.Title = FreeName(name, note);
                    controller.GetWindow(note).RefreshCaption();
                };
            }
            else if (c.Action == "renameProject")
            {
                var project = InputWorkflow.FindProject(store, c.Target);
                if (project == null) throw new ArgumentException("找不到这个项目，请核对名称");
                string old = project.Name, name = Project.Validate(store, project, c.Value, project.Color);
                heading = "项目改名"; button = "保存"; summary = old + "  →  " + name + "\n所有便签中的项目名称都会更新";
                apply = delegate {
                    if (project.Name != old || !store.Projects.Contains(project)) throw ChangedTarget();
                    service.EditProject(project, name, project.Color);
                };
            }
            else
            {
                var task = PendingTask(c.Target);
                string title = task.Text, due = task.DueOn, previous = task.ProjectId;
                var project = Project.Find(store, previous);
                summary = (project == null ? "未分类" : project.Name) + "  ·  " + title;
                Action change;
                switch (c.Action)
                {
                    case "complete":
                        heading = "标记完成"; button = "完成";
                        if (task.Repeat != null) summary += "\n仅勾选 " + Planner.DateKey(day);
                        if (task.HasStages) throw new ArgumentException("请逐项勾选阶段，最后一个阶段完成后任务会自动完成");
                        change = delegate { service.Complete(task, true, day); };
                        break;
                    case "remove":
                        if (flow.FromModel) throw new ArgumentException("不能用 AI 删除任务");
                        heading = "删除这条任务？"; button = "删除";
                        if (task.HasStages) summary += "\n包含这条任务的全部阶段";
                        if (task.Repeat != null) summary += "\n会移除整个重复任务";
                        change = delegate { service.Remove(task); };
                        break;
                    case "renameTask":
                        if (String.IsNullOrWhiteSpace(c.Value)) throw new ArgumentException("请填写新的任务名称");
                        heading = "任务改名"; button = "保存"; summary += "\n→  " + c.Value;
                        var caption = TaskCaption.Read(title);
                        change = delegate { service.Rename(task, caption.Compose(c.Value, caption.Detail)); };
                        break;
                    case "move":
                        var destination = flow.Project;
                        string name = destination.Name;
                        heading = "移动任务"; button = "移动"; summary += "\n→  " + name;
                        change = delegate {
                            if (!store.Projects.Contains(destination) || destination.Name != name) throw ChangedTarget();
                            service.SetProject(task, destination.Id);
                            owner.RevealProject(task);
                        };
                        break;
                    case "reschedule":
                        if (task.Repeat != null) throw new ArgumentException("重复任务不能单独设置截止日");
                        var parsed = LocalTaskParser.Parse(c.Value, ReferenceDay);
                        if ((parsed == null || parsed.DueOn == null) && row.Model != null && row.Model.Command != null &&
                            row.Model.Command.Action == "reschedule" && row.Model.Command.Value == c.Value)
                            parsed = row.Model;
                        DateTime next;
                        if (parsed == null || parsed.NeedsDate || parsed.MonthOnly ||
                            !Planner.TryDate(parsed.DueOn, ReferenceDay, out next) || next < ReferenceDay)
                        {
                            if (AskForIntent(row)) return true;
                            throw new ArgumentException("请写明新的截止日期，例如「改到下周五」");
                        }
                        if (task.HasStages && task.Stages.Any(s => s.DueDate > next))
                            throw new ArgumentException("新截止日早于现有阶段，请先编辑阶段");
                        heading = "调整截止日期"; button = "改期";
                        string currentDate = task.MonthOnly && task.DueDate.HasValue ?
                            TaskRecognition.MonthText(task.DueDate.Value) : due ?? "无截止日期";
                        summary += "\n" + currentDate + "  →  " + Planner.DateKey(next);
                        change = delegate { service.SetDeadline(task, next, parsed); owner.RevealProject(task); };
                        break;
                    default: throw new ArgumentException("暂不支持这项操作");
                }
                string repeat = task.Repeat;
                var stages = task.Stages;
                apply = delegate {
                    if (PendingTask(c.Target) != task || task.Text != title || task.DueOn != due ||
                        task.ProjectId != previous || task.Repeat != repeat || task.Stages != stages ||
                        (project != null && !store.Projects.Contains(project))) throw ChangedTarget();
                    change();
                };
            }
            owner.ConfirmWorkflow(heading, summary, button, row.Input, delegate {
                if (owner.SelectedDay != day || !rows.Contains(row) || !owner.Note.Drafts.Contains(d) ||
                    d.Text != original || owner.Note.Trashed) throw ChangedTarget();
                apply();
                ConsumeCommand(row);
                controller.SaveCommand();
            });
            return true;
        }

        static ArgumentException ChangedTarget()
        { return new ArgumentException("内容已变化，请重新核对后再试"); }

        PlannerTask PendingTask(string name)
        {
            // The referent stays in this composer only. A restart, a batch or an
            // unavailable task must never fall back to the first visible row.
            if (new[] { "刚才那条", "刚才那条任务", "刚才的任务", "刚才的待办", "刚才那件事", "上一条", "上一条任务", "上一条待办" }.Contains(name))
            {
                if (lastAdded == null || lastAdded.NoteId != owner.Note.Id || !controller.Store.PlannerTasks.Contains(lastAdded) ||
                    !Planner.IsPending(lastAdded, owner.SelectedDay) || !Project.Matches(owner.Note.ProjectFilter, lastAdded.ProjectId))
                    throw new ArgumentException("没有可用的上一条，请写出任务名称");
                return lastAdded;
            }
            // Never infer the target by ordinal or substring, even when a filter hides a duplicate.
            var hits = controller.Store.TasksFor(owner.Note.Id).Where(t =>
                (InputWorkflow.Same(t.Text, name) || InputWorkflow.Same(TaskCaption.Read(t.Text).Title, name)) &&
                Planner.IsPending(t, owner.SelectedDay)).Take(2).ToArray();
            if (hits.Length != 1)
                throw new ArgumentException(hits.Length == 0 ? "本页找不到这条待办，请核对完整名称" : "本页有同名待办，请在列表中操作");
            return hits[0];
        }
        Note NamedNote(string title)
        {
            var notes = controller.Store.DesktopNotes.Where(n => InputWorkflow.Same(n.Title, title)).Take(2).ToArray();
            if (notes.Length != 1) throw new ArgumentException("请核对便签名称，或从便签列表选择");
            return notes[0];
        }
        string FreeName(string value, Note except)
        {
            if (String.IsNullOrWhiteSpace(value) || value.Length > 80) throw new ArgumentException("便签名称需要 1 至 80 个字");
            if (controller.Store.DesktopNotes.Any(n => n != except && InputWorkflow.Same(n.Title, value)))
                throw new ArgumentException("已有同名便签，请换个名称");
            return value;
        }
        void ConsumeCommand(DraftRow row)
        {
            Cancel(row);
            if (rows.Count > 1) owner.Note.Drafts.Remove(row.Draft);
            else owner.Note.Drafts[0] = new TaskDraft();
            Rebuild(); controller.Changed();
            if (owner.IsActive) FocusFirst();
        }
    }

    public sealed partial class Controller
    {
        internal void SaveCommand() { Changed(); if (persistence != null) Flush(); }
    }

    public sealed partial class NoteWindow
    {
        internal void ConfirmWorkflow(string heading, string summary, string button, IInputElement back, Action confirm)
        {
            var panel = MenuPanel(heading);
            var content = Ui.Text(summary, 13, palette.Ink);
            content.TextWrapping = TextWrapping.Wrap;
            content.Margin = new Thickness(8, 7, 8, 11);
            panel.Children.Add(content);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("取消", "取消指令", delegate { CloseOverlay(true); });
            cancel.Foreground = Ui.Brush(palette.Muted);
            var ok = Ui.Button(button, "确认指令", delegate {
                CloseOverlay(true);
                try { confirm(); } catch (ArgumentException error) { Notice(error.Message); }
            });
            ok.Foreground = Ui.Brush(palette.Paper);
            ok.Background = Ui.Brush(button == "删除" ? "#AD4035" : palette.Accent);
            ok.Margin = new Thickness(8, 0, 6, 0); ok.Padding = new Thickness(14, 3, 14, 3);
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            panel.Children.Add(buttons);
            ShowOverlay(panel, 314, back);
            overlay.UpdateLayout();
            if (IsActive) cancel.Focus();
        }
    }
}
