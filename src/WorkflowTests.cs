using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace LightNote
{
    static class WorkflowTests
    {
        static T Find<T>(DependencyObject element, string label) where T : FrameworkElement
        {
            T control = element as T;
            if (control != null && AutomationProperties.GetName(control) == label) return control;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); ++i)
            {
                T child = Find<T>(VisualTreeHelper.GetChild(element, i), label);
                if (child != null) return child;
            }
            return null;
        }

        static void CheckEntry(string root, Action<bool, string> check)
        {
            Note note = new Note();
            note.Normalize();
            var sample = new NoteStore { Notes = new List<Note> { note } };
            var controller = new Controller(Application.Current, sample, new Persistence(Path.Combine(root, "batch")), null, false);
            var window = new NoteWindow(controller, note);
            try
            {
                var content = (FrameworkElement)window.Content;
                content.Measure(new Size(370, 410)); content.Arrange(new Rect(0, 0, 370, 410)); content.UpdateLayout();
                var box = Find<TextBox>(content, "新增任务 1");
                var data = new DataObject(DataFormats.UnicodeText, "确认会场\r\n\r\n收集问题\n发会议邀请");
                var paste = new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText);
                box.RaiseEvent(paste);
                check(paste.CommandCancelled && sample.PlannerTasks.Count == 0 &&
                    note.Drafts.Select(d => d.Text).SequenceEqual(new[] { "确认会场", "收集问题", "发会议邀请" }),
                    "A multiline paste in the native task field produces editable rows, never immediate submissions.");
                note.Drafts[1].DueOn = Planner.DateKey(DateTime.Today.AddDays(2));
                note.Drafts[2].Repeat = "daily";
                Find<Button>(content, "添加全部草稿任务").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(sample.PlannerTasks.Count == 3 && note.Drafts.Count == 1 && note.Drafts[0].Text == "" &&
                    sample.PlannerTasks[2].Repeat == "daily" && Planner.LongTerm(sample, DateTime.Today).Single().Text == "收集问题",
                    "Adding all rows applies their independent dates and schedules, then leaves one blank input.");
                window.ShowJournalFor(Planner.JournalPage(sample, DateTime.Today, note));
                window.ShowTasks(DateTime.Today.AddDays(-1));
                window.ShowTasks(DateTime.Today);
                check(sample.Notes.Count == 1, "Browsing journal days alone never creates empty pages.");
                window.Editor.Input.Selection.Text = "会议反馈";
                window.ShowNotes();
                window.Editor.Input.Selection.Text = "跨日笔记";
                window.ShowJournalFor(Planner.JournalPage(sample, DateTime.Today, note));
                check(sample.Notes.Count == 2 && sample.Notes[1].Markdown == "会议反馈" && note.Markdown == "跨日笔记",
                    "Writing a journal creates one dated page and does not change the general note.");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }

        public static void Run(string root, Action<bool, string> check)
        {
            var day = new DateTime(2026, 12, 27);
            var store = new NoteStore();
            var tasks = new TaskService(store);
            var entries = tasks.Add(new[] {
                new TaskDraft { Text = "持续跟进" },
                new TaskDraft { Text = "已逾期", DueOn = "2026-12-26" },
                new TaskDraft { Text = "第七天", DueOn = "2027-01-03" },
                new TaskDraft { Text = "第八天", DueOn = "2027-01-04" }
            }, day, "n");
            var groups = WorkDates.ForDay(store, day);
            check(groups[WorkGroup.Undated].Single() == entries[0] && !groups[WorkGroup.Daily].Any() &&
                  groups[WorkGroup.Soon].SequenceEqual(new[] { entries[1], entries[2] }) &&
                  groups[WorkGroup.Later].Single() == entries[3] &&
                  groups.Values.SelectMany(items => items).Distinct().Count() == 4,
                  "Overdue, seven-day and long-term tasks have exactly one group across a year boundary.");
            var tomorrow = WorkDates.ForDay(store, day.AddDays(1));
            check(tomorrow[WorkGroup.Undated].Single() == entries[0] && !tomorrow[WorkGroup.Daily].Any() &&
                  tomorrow[WorkGroup.Soon].Contains(entries[3]) && tomorrow[WorkGroup.Later].Count == 0 &&
                  entries[3].DueOn == "2027-01-04" && store.PlannerTasks.Count == 4,
                  "The eighth-day deadline enters the seven-day view without changing or copying the task.");
            tasks.Complete(entries[1], true, day);
            check(WorkDates.ForDay(store, day)[WorkGroup.Finished].Single() == entries[1] &&
                  WorkDates.ForDay(store, day.AddDays(1))[WorkGroup.Finished].Count == 0 && tasks.UndoCompletion() &&
                  WorkDates.ForDay(store, day)[WorkGroup.Soon].First() == entries[1],
                  "The completed section is dated and undo restores the original overdue row.");

            var original = new TaskDraft { Text = "未完成的草稿", Repeat = "weekdays" };
            var dateOnly = new TaskDraft { DueOn = "2027-01-03" };
            var inputs = new List<TaskDraft> { original, new TaskDraft(), dateOnly };
            check(TaskComposer.PrependDrafts(inputs, "  定会议室\r\n\n 收集问题 \r  \n") && inputs.Count == 4 &&
                  inputs[0].Text == "定会议室" && inputs[1].Text == "收集问题" &&
                  inputs[2] == original && inputs[3] == dateOnly && inputs[0].Repeat == null && inputs[1].DueOn == null,
                  "Selected lines become independent drafts without losing a pending name, rule or date.");
            var prior = inputs.ToArray();
            check(!TaskComposer.PrependDrafts(inputs, " \r\n ") &&
                  !TaskComposer.PrependDrafts(inputs, String.Join("\n", Enumerable.Repeat("x", 101))) &&
                  prior.SequenceEqual(inputs), "Blank or oversized selections cannot replace existing drafts.");

            var files = new Persistence(Path.Combine(root, "rich-upgrade"));
            var memo = new Note { Markdown = "## 老便签\n\n- 保留我", Drafts = inputs };
            var legacy = new NoteStore { Version = 4, Notes = new List<Note> { memo }, PlannerTasks = entries };
            files.Save(legacy);
            byte[] snapshot = File.ReadAllBytes(files.FilePath);
            var loaded = files.Load();
            string backup = Path.Combine(Path.GetDirectoryName(files.FilePath), "notes.before-rich-text.json");
            check(loaded.Version == NoteStore.CurrentVersion && File.ReadAllBytes(backup).SequenceEqual(snapshot) &&
                  loaded.Notes[0].Markdown == memo.Markdown && loaded.PlannerTasks.Select(t => t.Id).SequenceEqual(entries.Select(t => t.Id)),
                  "V4 migration preserves an exact original file, Markdown source and stable task IDs.");
            var editor = new QuickNoteEditor();
            editor.LoadNote(loaded.Notes[0]);
            editor.Measure(new Size(320, 200)); editor.Arrange(new Rect(0, 0, 320, 200)); editor.UpdateLayout();
            editor.Input.Selection.Text = "补充";
            editor.Input.SelectAll(); EditingCommands.ToggleItalic.Execute(null, editor.Input);
            files.Save(loaded);
            var saved = files.Load().Notes.Single();
            editor.LoadNote(saved);
            string visible;
            string rich = NoteFormat.Write(editor.Input.Document, out visible);
            check(visible.Contains("补充") && saved.Markdown == visible && saved.RichText == rich &&
                  saved.Drafts[2].Repeat == "weekdays" && saved.Drafts[3].DueOn == "2027-01-03" &&
                  File.ReadAllBytes(backup).SequenceEqual(snapshot),
                  "Formatted edits, draft rules and draft deadlines reopen while the original V4 file stays intact.");
            CheckEntry(root, check);
        }
    }
}
