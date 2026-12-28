using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Documents;

namespace LightNote
{
    static class SelfTests
    {
        static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        static string DocumentText(MarkdownEditor editor)
        { string text = MarkdownEditor.Normalize(new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text); return text.EndsWith("\n") ? text.Substring(0, text.Length - 1) : text; }
        public static int Run(string directory, string report)
        {
            List<string> results = new List<string>();
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application {
                    ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                Ui.Initialize(app);
                string root = Path.Combine(directory, "self-test-" + Guid.NewGuid().ToString("N").Substring(0, 16)); Directory.CreateDirectory(root);
                Persistence persistence = new Persistence(Path.Combine(root, "roundtrip")); NoteStore store = Demo.Store();
                store.Notes[0].Title = "中文、emoji 🌱 与 \"引号\""; store.Notes[0].FontSize = 23; store.Notes[0].Theme = "dark";
                string source = "## 中文 🌱\n\n- [ ] **待办**\n- [x] 完成\n\n`code`\n结尾保留空格  \n"; store.Notes[0].Markdown = source;
                persistence.Save(store); NoteStore restored = persistence.Load();
                Require(restored.Notes[0].Markdown == source && restored.Notes[0].Title == store.Notes[0].Title && restored.Notes[0].FontSize == 23 && restored.Notes[0].Theme == "dark", "Markdown or appearance round-trip failed");
                results.Add("PASS Unicode, emoji, Markdown whitespace and appearance survive saving and reopening.");
                store.Notes[0].Title = "第二次保存"; persistence.Save(store); Require(File.Exists(persistence.BackupPath), "Backup missing");
                Persistence previous = new Persistence(Path.Combine(root, "backup-copy")); Directory.CreateDirectory(Path.GetDirectoryName(previous.FilePath)); File.Copy(persistence.BackupPath, previous.FilePath);
                Require(previous.Load().Notes[0].Title == restored.Notes[0].Title, "Backup is not previous successful state"); results.Add("PASS Atomic save preserves the previous successful snapshot.");
                File.WriteAllText(persistence.FilePath, "broken-json", Encoding.UTF8);
                Require(persistence.Load().Notes[0].Markdown == source && persistence.Recovered && Directory.GetFiles(Path.GetDirectoryName(persistence.FilePath), "notes.unreadable-*.json").Length == 1, "Recovery lost source or damaged original");
                results.Add("PASS Recovery restores backup and retains the damaged original.");
                Persistence broken = new Persistence(Path.Combine(root, "no-backup")); Directory.CreateDirectory(Path.GetDirectoryName(broken.FilePath)); File.WriteAllText(broken.FilePath, "keep-me");
                bool rejected = false; try { broken.Load(); } catch (IOException) { rejected = true; } Require(rejected && File.ReadAllText(broken.FilePath) == "keep-me", "Unrecoverable file changed"); results.Add("PASS Unrecoverable data is preserved without replacement.");
                Persistence legacy = new Persistence(Path.Combine(root, "migration"));
                Note old = new Note { Markdown = null, Mode = "tasks", Body = "原来的笔记", Tasks = new List<TaskItem> { new TaskItem { Text = "已完成\n第二行", Done = true }, new TaskItem { Text = "未完成" } } };
                legacy.Save(new NoteStore { Version = 1, Notes = new List<Note> { old } }); string original = File.ReadAllText(legacy.FilePath);
                NoteStore migrated = legacy.Load(); Require(migrated.Version == NoteStore.CurrentVersion && migrated.Notes[0].Markdown == "- [x] 已完成\n  第二行\n- [ ] 未完成\n\n原来的笔记", "Legacy content not combined correctly");
                Require(File.ReadAllText(Path.Combine(Path.GetDirectoryName(legacy.FilePath), "notes.before-markdown.json")) == original, "Migration snapshot not exact");
                legacy.Save(migrated); Require(legacy.Load().Notes[0].Markdown == migrated.Notes[0].Markdown, "Migration duplicated content"); results.Add("PASS Legacy checklist and free notes migrate once, with an exact permanent original snapshot.");
                Note textFirst = new Note { Markdown = null, Mode = "text", Body = "正文", Tasks = new List<TaskItem> { new TaskItem { Text = "保留清单" } } }; textFirst.Normalize(); Require(textFirst.Markdown == "正文\n\n- [ ] 保留清单", "Inactive checklist lost"); results.Add("PASS Inactive legacy mode content is retained.");
                Note invalid = new Note { Width = Double.NaN, Height = Double.PositiveInfinity, FontSize = Double.NaN, Tasks = null, Body = null }; invalid.Normalize();
                Require(invalid.Width >= 350 && invalid.Height >= 300 && invalid.FontSize == 14 && invalid.Markdown == "", "Safe defaults failed"); results.Add("PASS Empty and incomplete notes open with valid defaults.");
                Persistence future = new Persistence(Path.Combine(root, "future")); NoteStore futureStore = Demo.Store(); future.Save(futureStore); futureStore.Version = NoteStore.CurrentVersion + 1; future.Save(futureStore);
                string futureRaw = File.ReadAllText(future.FilePath); bool refused = false; try { future.Load(); } catch (UnsupportedDataVersionException) { refused = true; }
                Require(refused && File.ReadAllText(future.FilePath) == futureRaw, "Newer data overwritten"); results.Add("PASS Newer data version is refused without rewriting.");
                List<MdLine> parsed = MarkdownSyntax.Parse("# 标题\n- [x] 完成\n2. 项目\n> 引用\n```text\n# code\n```\n**bold** *italic* ~~strike~~ `literal` [link](https://example.com)");
                Require(parsed[0].Heading == 1 && parsed[1].Task && parsed[1].Checked && parsed[2].Continuation == "3. " && parsed[3].Quote && parsed[5].Code && parsed[5].Heading == 0, "Block parsing or code isolation failed");
                Require(new[] { "bold", "italic", "strike", "code", "link" }.All(k => parsed[7].Spans.Any(s => s.Kind == k)), "Inline formatting missing"); results.Add("PASS Markdown block and inline formats, code isolation and list continuation parse correctly.");
                MarkdownEditor editor = new MarkdownEditor(); editor.LoadMarkdown(source); int changed = 0; editor.SourceChanged += delegate { changed++; };
                for (int i = 0; i < 3; i++) editor.RefreshFormatting();
                Require(DocumentText(editor) == source && editor.Markdown == source && changed == 0, "Formatting changes source or triggers autosave"); results.Add("PASS Rich formatting retains exact source and does not generate edit notifications.");
                editor.ToggleTask(2); Require(editor.Markdown.Contains("- [x] **待办**"), "Task toggle failed"); editor.UndoEdit(); Require(editor.Markdown == source, "Checkbox undo loses data"); editor.RedoEdit(); Require(editor.Markdown.Contains("- [x] **待办**"), "Checkbox redo failed"); results.Add("PASS Checkbox toggle, undo and redo preserve Markdown.");
                editor.LoadMarkdown("中文 🌱"); editor.SelectAll(); editor.WrapSelection("**"); Require(editor.Markdown == "**中文 🌱**", "Rich bold command not serialized as Markdown");
                editor.UndoEdit(); Require(editor.Markdown == "中文 🌱", "Formatting undo failed"); editor.RedoEdit(); Require(DocumentText(editor) == "**中文 🌱**", "Formatting redo changes document text"); results.Add("PASS Formatting shortcuts write Markdown and support undo and redo.");
                editor.LoadMarkdown(""); editor.PrefixLine("- [ ] "); Require(editor.Markdown == "- [ ] ", "Empty editor task creation failed");
                editor.Selection.Select(editor.Document.ContentEnd, editor.Document.ContentEnd); editor.Selection.Text = "输入测试";
                Require(editor.Markdown.Contains("输入测试"), "Native rich-text edits do not update source"); editor.RefreshFormatting(); Require(DocumentText(editor) == editor.Markdown, "Native edits diverge from saved source"); results.Add("PASS Empty-note editing and native Chinese text edits update saved source.");
                DateTime today = new DateTime(2026, 11, 17), deadline = new DateTime(2026, 12, 10);
                PlannerTask daily = new PlannerTask { Text = "当日任务", CreatedOn = Planner.DateKey(today) };
                PlannerTask longTask = new PlannerTask { Text = "长期任务", CreatedOn = Planner.DateKey(today), DueOn = Planner.DateKey(deadline) };
                PlannerTask futureTask = new PlannerTask { Text = "明天开始", CreatedOn = Planner.DateKey(today.AddDays(1)) };
                NoteStore plan = new NoteStore { PlannerTasks = new List<PlannerTask> { daily, longTask, futureTask } };
                Require(Planner.Daily(plan, today).SequenceEqual(new[] { daily }) && Planner.LongTerm(plan, today).SequenceEqual(new[] { longTask }), "Undated and dated tasks not classified exclusively");
                Require(Planner.Daily(plan, today.AddDays(1)).Contains(daily) && Planner.Daily(plan, deadline).Contains(daily), "Undated unfinished tasks do not carry forward");
                Require(!Planner.Daily(plan, today).Contains(futureTask) && Planner.Daily(plan, today.AddDays(1)).Contains(futureTask), "Future record date leaks into today"); results.Add("PASS Daily tasks carry forward until completion, while future entries wait for their record date.");
                foreach (DateTime checkDay in new[] { today, deadline.AddDays(-1), deadline, deadline.AddDays(1) }) Require(Planner.LongTerm(plan, checkDay).Contains(longTask), "Deadline task disappears before completion");
                Require(Planner.DueLabel(longTask, deadline.AddDays(1)).Contains("逾期"), "Overdue task not identified"); results.Add("PASS A December 10 deadline remains visible every day, including after the deadline while unfinished.");
                Planner.Complete(longTask, true, today); Planner.Complete(daily, true, today);
                Require(Planner.LongTerm(plan, deadline).Count == 0 && !Planner.Daily(plan, deadline).Contains(daily) && longTask.CompletedOn == Planner.DateKey(today), "Completed tasks remain active");
                Planner.Complete(longTask, false, today); Require(Planner.LongTerm(plan, deadline).Contains(longTask) && longTask.CompletedOn == null, "Completion reversal loses task");
                longTask.DueOn = null; Require(Planner.LongTerm(plan, today).Count == 0 && Planner.Daily(plan, today).Contains(longTask), "Removing deadline does not reclassify task"); results.Add("PASS Completion, reversal and changing a deadline update the correct list without duplication.");
                DateTime parsedDate; Require(Planner.TryDate("12.10", today, out parsedDate) && parsedDate == deadline, "Month.day date parsing failed");
                Require(Planner.TryDate("2027-01-02", today, out parsedDate) && parsedDate.Year == 2027 && !Planner.TryDate("13.40", today, out parsedDate), "Explicit or invalid dates mishandled");
                Require(Planner.TryDate("2.29", new DateTime(2028, 1, 1), out parsedDate) && !Planner.TryDate("2.29", today, out parsedDate), "Leap year follows host instead of selected year"); results.Add("PASS Short deadlines, explicit years, invalid dates and leap years are handled deterministically.");
                Note journal = Planner.JournalPage(plan, today, new Note()); string journalSource = journal.Markdown; journal.Markdown += "保留原文"; plan.Notes.Add(journal);
                Require(Object.ReferenceEquals(journal, Planner.JournalPage(plan, today, new Note())) && journal.Markdown.EndsWith("保留原文") && plan.Notes.Count == 1, "Reopening log duplicates or resets content");
                Require(journalSource == "" && journal.JournalDate == Planner.DateKey(today) && Planner.HasDayMarker(plan, today), "Dated journal template or calendar marker missing"); results.Add("PASS Calendar journals are dated, editable and reused without resetting existing content.");
                DoubleTabGesture gesture = new DoubleTabGesture(); DateTime tick = new DateTime(2026, 11, 17, 10, 0, 0);
                Require(!gesture.Press(tick, false) && !gesture.Press(tick.AddMilliseconds(50), true) && gesture.Press(tick.AddMilliseconds(200), false), "Double Tab includes a held key or misses two presses");
                Require(!gesture.Press(tick.AddSeconds(1), false) && !gesture.Press(tick.AddSeconds(2), false), "Separated Tab presses trigger template menu"); gesture.Reset(); Require(!gesture.Press(tick.AddSeconds(3), false), "Gesture reset failed"); results.Add("PASS Double Tab requires two distinct rapid presses and ignores key-repeat.");
                Persistence planPersistence = new Persistence(Path.Combine(root, "planner")); planPersistence.Save(plan); NoteStore reopenedPlan = planPersistence.Load();
                Require(reopenedPlan.PlannerTasks.Count == 3 && reopenedPlan.PlannerTasks.First(t => t.Id == daily.Id).Done && reopenedPlan.Notes[0].JournalDate == Planner.DateKey(today), "Planner state or journal association lost on reopening"); results.Add("PASS Task dates, completion and journal associations survive reopening.");
                NoteStore commands = new NoteStore(); TaskService service = new TaskService(commands); int notifications = 0; service.Changed += delegate { notifications++; };
                List<PlannerTask> added = service.Add(new[] { new TaskDraft { Text = " A " }, new TaskDraft { Text = "B" }, new TaskDraft { Text = "C" } }, today, "note");
                Require(added.Count == 3 && commands.PlannerTasks.Count == 3 && notifications == 1 && added[0].Text == "A", "Batch creation not atomic or not trimmed"); results.Add("PASS A three-task template commits once and creates three stable records.");
                bool invalidRejected = false; try { service.Add(new[] { new TaskDraft { Text = "D" }, new TaskDraft { Text = "E", DueOn = "invalid" } }, today, "note"); } catch (ArgumentException) { invalidRejected = true; }
                Require(invalidRejected && commands.PlannerTasks.Count == 3, "Invalid batch leaves a partial task behind"); results.Add("PASS Invalid task batches preserve all existing tasks without partial insertion.");
                Require(service.Move(added[2].Id, added[0].Id, false) && Planner.Daily(commands, today).Select(t => t.Text).SequenceEqual(new[] { "C", "A", "B" }), "Manual reorder does not control displayed order");
                PlannerTask datedTask = service.Add(new[] { new TaskDraft { Text = "D", DueOn = Planner.DateKey(deadline) } }, today, "note")[0];
                Require(!service.Move(added[0].Id, datedTask.Id, false) && !service.Move("missing", added[0].Id, false), "Cross-category drop changes a deadline"); results.Add("PASS Drag reorder changes order inside a group and refuses cross-group or unknown drops.");
                long priorOrder = added[0].Order; string priorId = added[0].Id; service.Complete(added[0], true, today); Require(service.CanUndoCompletion && !Planner.Daily(commands, today).Contains(added[0]), "Completion not removed or no undo provided");
                Require(service.UndoCompletion() && added[0].Id == priorId && added[0].Order == priorOrder && Planner.Daily(commands, today).Contains(added[0]), "Undo completion loses identity or position"); results.Add("PASS Completion undo restores the same task and its previous position.");
                service.SetDeadline(added[0], deadline); Require(Planner.LongTerm(commands, today).Last() == added[0] && !Planner.Daily(commands, today).Contains(added[0]), "Date editing fails to reclassify task");
                service.SetDeadline(added[0], null); Require(Planner.Daily(commands, today).Last() == added[0] && commands.PlannerTasks.Count == 4, "Clearing deadline duplicates task"); results.Add("PASS Editing or clearing a deadline reclassifies one existing record.");
                Require(service.Rename(added[1], "  修改后的任务  ") && added[1].Text == "修改后的任务" && !service.Rename(added[1], "  ") && commands.PlannerTasks.Contains(added[1]), "Inline rename accepts empty content or replaces identity"); results.Add("PASS Inline rename retains record identity and rejects empty names.");
                Note draftNote = new Note { Left = 263, Top = 142, Width = 460, Height = 570, Drafts = new List<TaskDraft> { new TaskDraft { Text = "尚未提交的输入", DueOn = Planner.DateKey(deadline) } } }; commands.Notes.Add(draftNote);
                Persistence orderedFile = new Persistence(Path.Combine(root, "inline")); orderedFile.Save(commands); NoteStore orderedReopen = orderedFile.Load(); new TaskService(orderedReopen);
                Require(Planner.Daily(orderedReopen, today).Select(t => t.Id).SequenceEqual(Planner.Daily(commands, today).Select(t => t.Id)), "Reopening discards manual order"); results.Add("PASS Manual task order survives saving and reopening.");
                Require(orderedReopen.Notes[0].Drafts[0].Text == "尚未提交的输入" && orderedReopen.Notes[0].Drafts[0].DueOn == Planner.DateKey(deadline) && orderedReopen.Notes[0].Left == 263 && orderedReopen.Notes[0].Top == 142, "Draft or window position lost"); results.Add("PASS Unsubmitted input, draft deadline and window position survive reopening.");
                NoteStore versionThree = new NoteStore { Version = 3, Notes = new List<Note> { new Note { Markdown = "旧笔记保留" } }, PlannerTasks = new List<PlannerTask> { new PlannerTask { Text = "旧任务" } } }; Persistence oldUi = new Persistence(Path.Combine(root, "v3-migration")); oldUi.Save(versionThree); string beforeUi = File.ReadAllText(oldUi.FilePath); NoteStore upgraded = oldUi.Load();
                Require(upgraded.Version == NoteStore.CurrentVersion && upgraded.PlannerTasks[0].Text == "旧任务" && upgraded.Notes[0].Markdown == "旧笔记保留" && File.ReadAllText(Path.Combine(Path.GetDirectoryName(oldUi.FilePath), "notes.before-inline-flow.json")) == beforeUi, "Flow migration loses records or original snapshot"); results.Add("PASS The previous workflow migrates with notes, tasks and an exact original snapshot.");
                Note hiddenJournal = Planner.JournalPage(commands, today, new Note()); commands.Notes.Add(hiddenJournal); Require(hiddenJournal.Hidden && Object.ReferenceEquals(hiddenJournal, Planner.JournalPage(commands, today, new Note())), "Diary entry creates a visible duplicate note"); results.Add("PASS Inline journals reuse one dated record and stay out of desktop-window startup.");
                Action<bool, string> check = delegate(bool ok, string message) { Require(ok, message); results.Add("PASS " + message); };
                CalendarPanel.RunDateTests(check);
                ExperienceTests.CleanInstall(root, check);
                ExperienceTests.TaskGuide(root, check);
                NoteUndoTests.Run(check);
                NoteLookupTests.Run(check);
                RoutineTests.Run(check);
                RecurrenceTests.Run(check);
                RecurrenceTests.Archive(root, check);
                ActualDayTests.Run(check);
                ActualDayArchiveTests.Run(root, check);
                CompletionCalendarTests.Run(check);
                RepeatParserTests.Run(check);
                QuickNoteTests.Run(check);
                WorkflowTests.Run(root, check);
                ProjectTests.Run(root, check);
                ProjectOrderTests.Run(check);
                ProjectLifecycleTests.Run(check);
                ProjectRoutingTests.Run(root, check);
                TaskReviewTests.Run(root, check);
                TaskUpdateTests.Run(check);
                TaskEditFlowTests.Run(root, check);
                ReviewRepeatTests.Run(root, check);
                RepeatFlowTests.Run(root, check);
                CustomRepeatFlowTests.Run(root, check);
                CompletionDateFlowTests.Run(root, check);
                ProjectPlanTests.Run(root, check);
                TagEditorTests.Run(check);
                TagWorkflowTests.Run(root, check);
                TagArchiveTests.Run(root, check);
                SemanticTagTests.Run(root, check);
                ProjectPhraseTests.Run(check);
                ModelCommandTests.Run(root, check);
                ProjectWorkflowTests.Run(check);
                LocalTaskParserTests.Run(check);
                ModelClientTests.Run(root, check);
                RecognitionWorkflowTests.Run(root, check);
                FrameTests.Run(root, check);
                PanelsTests.Run(check);
                ExperienceTests.Run(root, check);
                ExperienceTests.TaskPresentation(root, check);
                ExperienceTests.IndependentNotes(root, check);
                StageTests.Run(root, check);
                PlanDatesTests.Run(check);
                ExperienceTests.PlanFlow(root, check);
                MonthUiTests.Run(root, check);
                ScheduleTests.Run(root, check);
                JumpTests.Run(root, check);
                BackgroundTests.Run(root, check);
                ModelSettingsTests.Run(root, check);
                StressTests.Run(root, check);
                ArchiveFileTests.Run(root, check);
                TaskMergeTests.Run(check);
                ArchiveStressTests.Run(root, check);
                ArchiveWorkflowTests.Run(root, check);
                ExperienceTests.ArchiveUi(root, check);
                results.Add("ALL " + results.Count + " CHECKS PASSED"); File.WriteAllLines(report, results, new UTF8Encoding(true)); return 0;
            }
            catch (Exception error) { results.Add("FAIL " + error.ToString()); File.WriteAllLines(report, results, new UTF8Encoding(true)); return 1; }
        }
    }
}
