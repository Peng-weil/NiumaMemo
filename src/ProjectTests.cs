using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;

namespace LightNote
{
    public static class ProjectTests
    {
        static bool Rejected(Action action)
        {
            try { action(); }
            catch (ArgumentException error) { return !String.IsNullOrWhiteSpace(error.Message); }
            return false;
        }

        static NoteStore Reopen(NoteStore store)
        {
            var serializer = new DataContractJsonSerializer(typeof(NoteStore));
            using (var buffer = new MemoryStream())
            {
                serializer.WriteObject(buffer, store);
                buffer.Position = 0;
                NoteStore loaded = (NoteStore)serializer.ReadObject(buffer);
                loaded.Normalize();
                return loaded;
            }
        }

        public static void Run(Action<bool, string> check)
        {
            var store = new NoteStore { Projects = Project.Samples() };
            var tasks = new TaskService(store);
            int changes = 0;
            tasks.Changed += delegate { changes++; };
            var sampleNames = new[] { "原型", "设计", "开发", "运维", "调研" };
            check(store.Projects.Select(p => p.Name).SequenceEqual(sampleNames) &&
                  store.Projects.Select(p => p.Color).SequenceEqual(Enumerable.Range(0, 5)) &&
                  store.Projects.Select(p => p.Id).Distinct().Count() == 5 &&
                  store.DefaultTheme == "slate" && store.DefaultFontSize == 14,
                  "Only test and demo fixtures request the sample projects, each with its own ID and color.");

            var mine = tasks.CreateProject("  Atlas  ", 7);
            string originalId = mine.Id;
            check(mine.Name == "Atlas" && mine.Color == 7 && Project.Find(store, originalId) == mine &&
                  Project.Matches(null, originalId) && Project.Matches(null, null) && Project.Matches("-", null) &&
                  !Project.Matches("-", originalId) && !Project.Matches(originalId, null) && Project.Matches(originalId, originalId) &&
                  Project.DefaultId(null) == null && Project.DefaultId("-") == null && Project.DefaultId(originalId) == originalId,
                  "All, unclassified and individual filters match the expected tasks and supply safe draft defaults.");

            check(new[] { " ", "全部", "全部项目", "未分类", "-", " atlas ", new string('中', 25) }
                      .All(name => Rejected(delegate { tasks.CreateProject(name, 0); })) &&
                  Rejected(delegate { tasks.EditProject(mine, "调研", 0); }) &&
                  Rejected(delegate { tasks.EditProject(mine, "另一个名字", 8); }) &&
                  Rejected(delegate { tasks.CreateProject("另一个名字", -1); }) &&
                  mine.Name == "Atlas" && mine.Color == 7 && changes == 1,
                  "Invalid names, duplicates and colors are rejected before any project change or notification.");

            DateTime day = new DateTime(2027, 1, 8);
            var note = new Note { ProjectFilter = originalId };
            var other = new Note { ProjectFilter = "-" };
            store.Notes.Add(note);
            store.Notes.Add(other);
            var draft = new TaskDraft { Text = "例行核对", Repeat = "weekdays", ProjectId = originalId };
            note.Drafts.Add(draft);
            var dated = new TaskDraft { Text = "核对记录", DueOn = Planner.DateKey(day.AddDays(3)), ProjectId = originalId };
            var rows = tasks.Add(new[] { draft, dated, new TaskDraft { Text = "补充记录" } }, day, note.Id);
            tasks.EditProject(mine, " Atlas 新版 ", 6);
            check(mine.Id == originalId && mine.Name == "Atlas 新版" && mine.Color == 6 &&
                  rows[0].ProjectId == originalId && rows[1].ProjectId == originalId && rows[2].ProjectId == null &&
                  note.ProjectFilter == originalId && changes == 3,
                  "Renaming and recoloring a project keeps task, draft and filter associations stable.");

            check(Rejected(delegate { tasks.Add(new[] { draft, new TaskDraft { Text = "无效", ProjectId = "missing" } }, day, note.Id); }) &&
                  Rejected(delegate { tasks.SetProject(rows[1], "-"); }) && store.PlannerTasks.Count == 3 &&
                  rows[1].ProjectId == originalId && changes == 3,
                  "Unknown project references and filter tokens cannot be saved, including inside batch input.");

            tasks.Complete(rows[0], true, day);
            string otherId = store.Projects[0].Id;
            tasks.SetProject(rows[2], otherId);
            var saved = Reopen(store);
            check(saved.Notes[0].ProjectFilter == originalId && saved.Notes[0].Drafts[0].ProjectId == originalId &&
                  saved.Notes[1].ProjectFilter == "-" && saved.PlannerTasks[2].ProjectId == otherId &&
                  Project.Find(saved, originalId).Color == 6 && Planner.DoneOn(saved.PlannerTasks[0], day) &&
                  tasks.CanUndoCompletion && changes == 5,
                  "Selected filters, tasks, draft assignments and project colors survive serialization without consuming undo.");

            tasks.Remove(rows[1]);
            tasks.RemoveProject(mine);
            check(changes == 7 && Project.Find(store, originalId) == null && note.ProjectFilter == null &&
                  other.ProjectFilter == "-" && draft.ProjectId == null && draft.ProjectChosen && draft.Repeat == "weekdays" &&
                  rows[0].ProjectId == null && rows[0].Repeat == "weekdays" && Planner.DoneOn(rows[0], day) &&
                  rows[2].ProjectId == otherId && store.PlannerTasks.Count == 2,
                  "Removing a project clears only its references, preserving tasks, recurrence, history and draft text.");
            check(tasks.UndoCompletion() && store.PlannerTasks.Count == 3 && store.PlannerTasks[1] == rows[1] &&
                  rows[1].ProjectId == null && rows[1].DueOn == dated.DueOn && Reopen(store).Notes[0].Drafts[0].ProjectChosen,
                  "Undoing a task deletion after removing its project restores the task unclassified with its deadline intact.");

            foreach (Project project in store.Projects.ToArray()) tasks.RemoveProject(project);
            var empty = Reopen(store);
            empty.Normalize();
            check(empty.Projects.Count == 0 && empty.PlannerTasks.Count == 3 && empty.PlannerTasks.All(task => task.ProjectId == null),
                  "An intentionally empty project list remains empty on reopening and never drops the original tasks.");

            var custom = new NoteStore { Version = 5, DefaultTheme = "cream", DefaultFont = "KaiTi", DefaultFontSize = 16 };
            custom.Notes.AddRange(new[] { new Note { Theme = "cream", FontSize = 16, Font = "KaiTi" },
                new Note { Theme = "cream", FontSize = 16, Bold = true }, new Note { Theme = "cream", FontSize = 17 },
                new Note { Theme = "sage", FontSize = 16 }, new Note { Theme = null, FontSize = 0 } });
            custom.Normalize();
            check(custom.DefaultTheme == "cream" && custom.DefaultFont == "KaiTi" && custom.DefaultFontSize == 16 &&
                  custom.Notes[0].Theme == "cream" && custom.Notes[0].Font == "KaiTi" && custom.Notes[1].Theme == "cream" &&
                  custom.Notes[1].Bold && custom.Notes[2].FontSize == 17 && custom.Notes[3].Theme == "sage" &&
                  custom.Notes[4].Theme == "slate" && custom.Notes[4].FontSize == 14,
                  "Personalized fonts, sizes, weights and colors are untouched by the change in defaults.");
        }

        public static void Run(string root, Action<bool, string> check)
        {
            Run(check);
            string folder = Path.Combine(root, "projects-v5");
            Directory.CreateDirectory(folder);
            var files = new Persistence(folder);
            const string old = @"{""Version"":5,""DefaultTheme"":""cream"",""DefaultFont"":""Microsoft YaHei UI"",""DefaultFontSize"":16,
                ""Notes"":[{""Theme"":""cream"",""Font"":""Microsoft YaHei UI"",""FontSize"":16,""Markdown"":""保留文本"",""RichText"":""saved"",
                ""Drafts"":[{""Text"":""待补充"",""Repeat"":""daily""}]}],
                ""PlannerTasks"":[{""Id"":""a"",""Text"":""旧任务"",""CreatedOn"":""2027-01-08"",""DueOn"":""2027-01-15""}]}";
            byte[] snapshot = Encoding.UTF8.GetBytes(old);
            File.WriteAllBytes(files.FilePath, snapshot);
            var store = files.Load();
            string backup = Path.Combine(folder, "notes.before-projects.json");
            check(store.Version == NoteStore.CurrentVersion && store.Projects.Count == 0 &&
                  store.DefaultTheme == "slate" && store.DefaultFontSize == 14 && store.Notes[0].Theme == "slate" &&
                  store.Notes[0].FontSize == 14 && store.Notes[0].Markdown == "保留文本" && store.Notes[0].RichText == "saved" &&
                  store.Notes[0].Drafts[0].Repeat == "daily" && store.PlannerTasks[0].ProjectId == null &&
                  store.PlannerTasks[0].Id == "a" && store.PlannerTasks[0].DueOn == "2027-01-15" &&
                  File.ReadAllBytes(backup).SequenceEqual(snapshot),
                  "V5 migration preserves the original bytes and tasks without inventing projects.");
            store.Projects.Clear();
            store.Notes[0].Theme = "cream";
            store.Notes[0].FontSize = 16;
            files.Save(store);
            var reopened = files.Load();
            check(reopened.Projects.Count == 0 && reopened.Notes[0].Theme == "cream" && reopened.Notes[0].FontSize == 16 &&
                  File.ReadAllBytes(backup).SequenceEqual(snapshot),
                  "Later saves preserve a deliberate return to the old style, the empty project list and the permanent snapshot.");
        }
    }
}
