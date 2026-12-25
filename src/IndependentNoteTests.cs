using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static partial class ExperienceTests
    {
        internal static void IndependentNotes(string root, Action<bool,string> check)
        {
            var today = DateTime.Today;
            var file = new Persistence(Path.Combine(root, "separate-notes"));
            var store = new NoteStore { Version = 9, Projects = Project.Samples() };
            var old = new Note { Markdown = "甲方的会议记录", Width = 344, Height = 330 };
            var other = new Note { Width = 344, Height = 330 };
            var trash = new Note { Title = "已归档", Trashed = true, Hidden = true };
            var named = new Note { Title = "资料整理", View = "note" };
            store.Notes.AddRange(new[] { old, other, trash, named });
            var project = store.Projects[0].Id;
            var service = new TaskService(store);
            service.Add(new[] { new TaskDraft { Text = "甲方沟通", ProjectId = project } }, today, old.Id);
            service.Add(new[] { new TaskDraft { Text = "乙方日报", ProjectId = project, Repeat = "daily" } }, today, other.Id);
            foreach (string id in new[] { "", "missing", trash.Id })
                service.Add(new[] { new TaskDraft { Text = "旧版待办" } }, today, id);
            file.Save(store);
            byte[] original = File.ReadAllBytes(file.FilePath);
            store = file.Load();
            old = store.Notes[0]; other = store.Notes[1]; trash = store.Notes[2];
            check(store.Version == NoteStore.CurrentVersion && store.TasksFor(old.Id).Count() == 4 &&
                store.TasksFor(other.Id).Single().Text == "乙方日报" && !store.TasksFor(trash.Id).Any() &&
                store.Notes[3].Title == named.Title && old.Title == "便签 1" && other.Title == "便签 2" &&
                File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(file.FilePath), "notes.before-independent-notes.json")).SequenceEqual(original),
                "旧版共享任务按来源回到各自便签，孤立和旧回收站任务保留一份，同名默认便签编号，原文件完整备份");
            var orphan = new NoteStore { Version = 9 };
            orphan.PlannerTasks.Add(new PlannerTask { Text = "保留任务" }); orphan.Normalize();
            check(orphan.DesktopNotes.Single().Id == orphan.PlannerTasks.Single().NoteId,
                "没有普通便签的旧文件仍可重新找到任务");
            var blank = store.CreateBlank();
            old.Left = 40; old.Top = 40;
            Controller.PlaceNewNote(blank, old, new List<Note> { old }, new Rect(0, 0, 1300, 900));
            check(blank.Title == "便签 3" && blank.Id != old.Id && blank.View == "tasks" &&
                String.IsNullOrEmpty(blank.Markdown) && blank.Drafts.Count == 1 && blank.Drafts[0].Text.Length == 0 &&
                blank.ProjectFilter == null && !store.TasksFor(blank.Id).Any() && blank.Left >= old.Left + old.Width,
                "新便签单独命名、任务和笔记均为空，屏幕有空间时与原便签并排");
            var controller = new Controller(Application.Current, store, file, null, false);
            var a = controller.GetWindow(old); var b = controller.GetWindow(other); var c = controller.GetWindow(blank);
            var list = new NotesWindow(controller);
            try
            {
                Func<Window,FrameworkElement> layout = w => {
                    var ui = (FrameworkElement)w.Content;
                    var size = new Size(w.Width, w.Height);
                    ui.Measure(size); ui.Arrange(new Rect(size)); ui.UpdateLayout(); return ui;
                };
                Func<Window,PlannerBoard> board = w => Visible<PlannerBoard>(layout(w)).Single();
                Action<Window,string> click = (w, label) =>
                    Named<Button>(layout(w), label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(board(a).PendingCount == 4 && board(b).PendingCount == 1 && !board(c).HasTasks &&
                    !Visible<TaskRowView>(layout(c)).Any() && Visible<TextBlock>(layout(b)).Any(t => t.Text == other.Title),
                    "三张便签独立显示标题及待办数，新增窗口不会重复第一张的任务");
                var input = Named<TextBox>(layout(c), "新增任务 1");
                input.Text = "丙方核对"; click(c, "添加任务 1");
                input.Text = "丙方草稿";
                var item = store.TasksFor(blank.Id).Single();
                check(item.Text == "丙方核对" && board(c).PendingCount == 1 && board(a).PendingCount == 4 &&
                    !Visible<TaskRowView>(board(b)).Any(r => r.Task == item) && old.Drafts.All(d => d.Text != input.Text),
                    "从新便签输入和保存只影响本张，未提交草稿也独立");
                c.ShowNotes(); c.Editor.Input.AppendText("丙方会议记录"); layout(c);
                c.OpenListMatch(""); layout(c);
                check(blank.View == "note" && blank.Markdown.Contains("丙方会议记录") && old.Markdown == "甲方的会议记录",
                    "列表无搜索词打开保留笔记视图，各自笔记正文互不改写");
                c.FocusComposer(); c.OpenListMatch("");
                check(blank.View == "tasks" && old.View == "tasks" && board(c).PendingCount == 1,
                    "已有笔记正文时，列表普通打开仍保留任务页");
                var target = today.AddDays(15);
                var stage = new PlanStage { Text = "独立阶段", DueOn = Planner.DateKey(target) };
                var plan = controller.Tasks.SavePlan(null, "丙方计划", target.AddDays(10), null,
                    new List<PlanStage> { stage }, today, blank.Id);
                check(!board(a).HasDue && board(c).HasDue && !Planner.HasDayMarker(store, target, old.Id) &&
                    Planner.HasDayMarker(store, target, blank.Id) && !Planner.HasDayMarker(store, target, blank.Id, project),
                    "最早截止、日历标记和分阶段任务仅属于原便签，项目筛选同步生效");
                a.PickProject(null, true, delegate { }, null);
                check(Visible<Button>(layout(a)).Any(x => AutomationProperties.GetName(x).StartsWith("全部项目，未完成 4 项")),
                    "项目选择器只计算当前便签的待办");
                a.FocusComposer();
                controller.Tasks.Complete(item, true, today);
                var leftTask = store.TasksFor(old.Id).First();
                check(Visible<Button>(layout(c)).Any(x => AutomationProperties.GetName(x) == "撤销上次完成或删除") &&
                    !Visible<Button>(layout(a)).Any(x => AutomationProperties.GetName(x) == "撤销上次完成或删除"),
                    "勾选任务只在所属便签显示撤销按钮");
                controller.Tasks.Complete(leftTask, true, today);
                click(c, "撤销上次完成或删除");
                check(!item.Done && leftTask.Done && board(a).PendingCount == 3 && board(c).PendingCount == 2,
                    "两张便签连续勾选，回到原便签撤销不影响另一张");
                c.FilterProjects(project); c.ShowNotes();
                list.Refresh();
                var query = Named<TextBox>(layout(list), "搜索便签");
                query.Text = "独立阶段";
                var results = Visible<Button>(layout(list)).Where(x => AutomationProperties.GetName(x).StartsWith("打开便签：")).ToList();
                c.OpenListMatch(query.Text);
                check(results.Count == 1 && AutomationProperties.GetName(results[0]) == "打开便签：" + blank.Title &&
                    blank.View == "tasks" && blank.ProjectFilter == null &&
                    Visible<TextBlock>(layout(c)).Any(t => t.Text == "独立阶段") &&
                    Visible<Button>(layout(c)).Any(x => AutomationProperties.GetName(x) == "收起阶段：" + plan.Text),
                    "搜索阶段只命中所属便签，切回任务页、解除冲突筛选并展开对应计划");
                var past = today.AddDays(-5);
                var finished = controller.Tasks.Add(new[] { new TaskDraft { Text = "过去的核对" } }, past, blank.Id).Single();
                controller.Tasks.Complete(finished, true, past);
                c.OpenListMatch(finished.Text);
                check(c.SelectedDay == past && Visible<TaskRowView>(layout(c)).Any(r => r.Task == finished),
                    "搜索历史已完成任务打开完成当天并展开已完成组");
                c.OpenListMatch("丙方会议记录"); layout(c);
                bool writing = blank.View == "note";
                c.OpenListMatch("丙方草稿"); layout(c);
                check(writing && blank.View == "tasks" && Named<TextBox>(layout(c), "新增任务 1").Text == "丙方草稿",
                    "搜索笔记和草稿分别进入正确视图，保留原输入");
                c.ShowTasks(today);
                controller.Trash(blank); controller.Flush();
                var reloaded = file.Load();
                var removed = reloaded.Notes.Single(n => n.Id == blank.Id);
                check(removed.Trashed && !reloaded.DesktopNotes.Contains(removed) && reloaded.TasksFor(removed.Id).Count() == 3 &&
                    reloaded.TasksFor(old.Id).Count() == 4 && reloaded.TasksFor(other.Id).Count() == 1 &&
                    removed.Markdown.Contains("丙方会议记录") && removed.Drafts.Single().Text == "丙方草稿",
                    "移入回收站后重开，任务、计划、草稿和笔记仍属原便签，不会再分配到别处");
                // Exercise the same ownership rules on reload, without displaying a desktop window.
                removed.Trashed = false; removed.Hidden = false; file.Save(reloaded);
                var restored = file.Load();
                check(restored.DesktopNotes.Any(n => n.Id == removed.Id) && restored.PlannerTasks.Count == 8 &&
                    restored.TasksFor(blank.Id).Single(t => t.HasStages).Stages.Single().Text == "独立阶段" &&
                    restored.TasksFor(old.Id).Any(t => t.Done) && restored.TasksFor(other.Id).Single().Repeat == "daily",
                    "恢复重开后只回到原便签，其他便签的完成记录和每日任务仍独立");
            }
            finally
            {
                controller.Exiting = true;
                list.Close(); a.Close(); b.Close(); c.Close(); controller.Dispose();
            }
        }
    }
}
