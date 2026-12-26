using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace LightNote
{
    internal static class ArchiveJson
    {
        internal static byte[] Bytes<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                return stream.ToArray();
            }
        }
        internal static T Read<T>(byte[] bytes)
        {
            using (var stream = new MemoryStream(bytes, false))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
        internal static T Copy<T>(T value) { return Read<T>(Bytes(value)); }
        internal static bool Same<T>(T a, T b)
        {
            return Object.ReferenceEquals(a, b) ||
                (!Object.ReferenceEquals(a, null) && !Object.ReferenceEquals(b, null) && Bytes(a).SequenceEqual(Bytes(b)));
        }
    }

    // Only this local checkpoint contains a path. It is saved atomically with notes.json.
    [DataContract]
    internal sealed class ArchiveLink
    {
        [DataMember(IsRequired = true)] internal string Path, Id, Head, Last;
        [DataMember(IsRequired = true)] internal ArchiveContents Basis;
        [DataMember] internal bool Encrypted;
    }

    // Explicit allowlist. Never transport device preferences, window state, filters or credentials.
    [DataContract]
    internal sealed class ArchiveNote
    {
        [DataMember(IsRequired = true)] internal string Id, Title, Created, Markdown;
        [DataMember] internal string JournalDate, RichText;
        [DataMember(IsRequired = true)] internal bool Trashed;
        [DataMember(IsRequired = true)] internal List<TaskDraft> Drafts;
        internal static ArchiveNote Capture(Note note)
        {
            return new ArchiveNote { Id = note.Id, Title = note.Title, Created = note.Created,
                Markdown = note.Markdown ?? "", RichText = note.RichText, JournalDate = note.JournalDate,
                Trashed = note.Trashed, Drafts = note.Drafts };
        }
        internal Note Build(Note previous, NoteStore store)
        {
            var note = previous ?? new Note { Id = Id, Theme = store.DefaultTheme, Font = store.DefaultFont,
                FontSize = store.DefaultFontSize, Bold = store.DefaultBold, Hidden = true,
                View = !String.IsNullOrEmpty(Markdown) && !store.PlannerTasks.Any(t => t.NoteId == Id) ? "note" : "tasks" };
            note.Title = Title; note.Created = Created; note.Markdown = Markdown; note.RichText = RichText;
            note.JournalDate = JournalDate; note.Trashed = Trashed; note.Drafts = Drafts;
            if (Trashed || !String.IsNullOrEmpty(JournalDate)) note.Hidden = true;
            return note;
        }
    }

    [DataContract]
    internal sealed class ArchiveContents
    {
        [DataMember(IsRequired = true)] internal List<ArchiveNote> Notes = new List<ArchiveNote>();
        [DataMember(IsRequired = true)] internal List<PlannerTask> Tasks = new List<PlannerTask>();
        [DataMember(IsRequired = true)] internal List<Project> Projects = new List<Project>();

        // Borrowed references, for comparisons/serialization only.
        internal static ArchiveContents Capture(NoteStore store)
        {
            return new ArchiveContents { Notes = store.Notes.Select(ArchiveNote.Capture).ToList(),
                Tasks = store.PlannerTasks, Projects = store.Projects };
        }
        // Compare old checkpoints, local tasks and incoming tasks in the same
        // representation. Keep the original bytes for revision checks and backups.
        internal ArchiveContents ForMerge()
        {
            if (!Tasks.Any(t => (!t.Done && t.HasStages && t.NextStage == null) ||
                (t.Tags == null && !String.IsNullOrEmpty(t.DateLabel) && !String.IsNullOrEmpty(t.OriginalText)))) return this;
            var copy = new ArchiveContents { Notes = Notes, Projects = Projects, Tasks = ArchiveJson.Copy(Tasks) };
            foreach (var task in copy.Tasks)
            {
                MemoTag.Upgrade(task);
                if (!task.Done) task.RefreshStageCompletion();
            }
            return copy;
        }
        internal bool InitialBlank
        {
            get
            {
                if (Projects.Count != 0 || Tasks.Count != 0 || Notes.Count != 1) return false;
                var n = Notes[0];
                return !n.Trashed && String.IsNullOrEmpty(n.JournalDate) && (n.Title == "便签" || n.Title == "便签 1") &&
                    String.IsNullOrEmpty(n.Markdown) && String.IsNullOrEmpty(n.RichText) &&
                    n.Drafts.Count == 1 && ArchiveJson.Same(n.Drafts[0], new TaskDraft());
            }
        }
        internal NoteStore Materialize(NoteStore original)
        {
            var store = ArchiveJson.Copy(original);
            var old = store.Notes.ToDictionary(n => n.Id);
            var data = ArchiveJson.Copy(this);
            store.PlannerTasks = data.Tasks; store.Projects = data.Projects;
            foreach (var task in store.PlannerTasks) MemoTag.Upgrade(task);
            store.Notes = data.Notes.Select(n => n.Build(old.ContainsKey(n.Id) ? old[n.Id] : null, store)).ToList();
            if (ArchiveContents.Capture(original).InitialBlank && store.DesktopNotes.Any() && !old.ContainsKey(store.DesktopNotes.First().Id))
            {
                var first = store.DesktopNotes.First(); var blank = original.Notes[0];
                first.Left = blank.Left; first.Top = blank.Top; first.Width = blank.Width; first.Height = blank.Height;
                first.Pinned = blank.Pinned; first.Theme = blank.Theme; first.Font = blank.Font;
                first.FontSize = blank.FontSize; first.Bold = blank.Bold;
            }
            store.Normalize();
            new TaskService(store); // settle colliding order numbers from independent additions once
            if (store.PlannerTasks.Count > 0 || store.Projects.Count > 0) store.TaskGuideDismissed = true;
            if (!store.DesktopNotes.Any(n => n.Id == store.LastNoteId))
                store.LastNoteId = store.DesktopNotes.Select(n => n.Id).FirstOrDefault();
            if (!store.DesktopNotes.Any(n => !n.Hidden))
            {
                var first = store.DesktopNotes.FirstOrDefault(n => n.Id == store.LastNoteId);
                if (first != null) first.Hidden = false;
            }
            return store;
        }
        static HashSet<string> Keys<T>(List<T> list, Func<T,string> id) where T:class
        {
            var ids = new HashSet<string>();
            Need(list != null);
            foreach (var item in list)
                Need(item != null && !String.IsNullOrWhiteSpace(id(item)) && id(item).Length <= 128 && ids.Add(id(item)));
            return ids;
        }
        internal static void Need(bool valid)
        {
            if (!valid) throw new InvalidDataException("存档内容不完整或记录不一致，未进行同步。请检查文件或换用备份。");
        }
        static bool Day(string value)
        {
            DateTime d;
            return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }
        internal void Validate()
        {
            Keys(Notes, n => n.Id); Keys(Tasks, t => t.Id);
            var projects = Keys(Projects, p => p.Id);
            var owners = new HashSet<string>(Notes.Where(n => String.IsNullOrEmpty(n.JournalDate)).Select(n => n.Id));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Projects)
                Need(Project.DefaultId(p.Id) != null && !String.IsNullOrWhiteSpace(p.Name) && names.Add(p.Name.Trim()) && p.Color >= 0 && p.Color < 8);
            foreach (var n in Notes)
            {
                Need(n.Title != null && n.Markdown != null && n.Drafts != null && n.Drafts.Count > 0 &&
                    (String.IsNullOrEmpty(n.JournalDate) || Day(n.JournalDate)));
                foreach (var d in n.Drafts)
                    Need(d != null && d.Text != null && MemoTag.Valid(d.Tags) && (d.ProjectId == null || projects.Contains(d.ProjectId)) &&
                        (d.OverrideForProject == null || (d.ProjectChosen && d.OverrideForProject.Length <= 3000)) &&
                        (d.ScheduleFrom == null || (d.Repeat != null && Day(d.ScheduleFrom))) &&
                        (d.DueOn == null || Day(d.DueOn)) && (d.Repeat == null || (d.DueOn == null && Planner.IsRepeat(d.Repeat))));
            }
            foreach (var t in Tasks)
            {
                Need(owners.Contains(t.NoteId) && MemoTag.Valid(t.Tags) && (t.ProjectId == null || projects.Contains(t.ProjectId)) &&
                    t.Text != null && Day(t.CreatedOn) && (t.DueOn == null || Day(t.DueOn)) &&
                    (t.Repeat == null || (t.DueOn == null && !t.HasStages && Planner.IsRepeat(t.Repeat))) &&
                    (t.CompletedOn == null || Day(t.CompletedOn)) && (!t.Done || t.CompletedOn != null) &&
                    (t.ScheduleFrom == null || (Day(t.ScheduleFrom) && String.CompareOrdinal(t.ScheduleFrom, t.CreatedOn) >= 0)) &&
                    (t.CompletedDays == null || t.CompletedDays.All(Day)));
                if (t.CompletedFor != null)
                {
                    // An early check-in may even predate creation. Each link
                    // belongs to a real entry in this routine's history.
                    Need(t.Repeat != null && t.CompletedDays != null && t.CompletedFor.Count > 0);
                    var actual = new HashSet<string>(t.CompletedDays);
                    foreach (var pair in t.CompletedFor)
                        Need(actual.Contains(pair.Key) && Day(pair.Value) && pair.Key != pair.Value);
                }
                if (!t.HasStages) continue;
                Keys(t.Stages, s => s.Id);
                Need(t.DueOn != null);
                string previous = "";
                foreach (var stage in t.Stages)
                {
                    Need(!String.IsNullOrWhiteSpace(stage.Text) && Day(stage.DueOn) &&
                        (stage.CompletedOn == null || Day(stage.CompletedOn)) &&
                        String.CompareOrdinal(previous, stage.DueOn) <= 0 && String.CompareOrdinal(stage.DueOn, t.DueOn) <= 0);
                    previous = stage.DueOn;
                }
            }
        }
        static int Differences<T>(List<T> prior, List<T> next, Func<T,string> key)
        {
            var old = prior.ToDictionary(key);
            int changes = 0;
            foreach (var row in next)
            {
                T original;
                if (!old.TryGetValue(key(row), out original) || !ArchiveJson.Same(original, row)) changes++;
                old.Remove(key(row));
            }
            return changes + old.Count;
        }
        internal int Changes(ArchiveContents other)
        {
            return Differences(Notes, other.Notes, n => n.Id) + Differences(Tasks, other.Tasks, t => t.Id)
                + Differences(Projects, other.Projects, p => p.Id);
        }
        internal string Summary()
        {
            return Notes.Count + " 张便签（含回收站） · " + Tasks.Count + " 条任务 · " + Projects.Count + " 个项目";
        }
    }

    [DataContract]
    internal sealed class ArchiveDocument
    {
        [DataMember(IsRequired = true)] internal int Format = 1;
        [DataMember(IsRequired = true)] internal string Id = Guid.NewGuid().ToString("N");
        [DataMember(IsRequired = true)] internal string Head = Guid.NewGuid().ToString("N");
        [DataMember(IsRequired = true)] internal bool Backup;
        [DataMember(IsRequired = true)] internal string Saved = Stamp();
        [DataMember(IsRequired = true)] internal ArchiveContents Data;
        // The file holds only revision identifiers and deleted IDs, never old task text.
        [DataMember(IsRequired = true)] internal List<string> Previous = new List<string>();
        [DataMember(IsRequired = true)] internal List<string> Removed = new List<string>();
        internal static string Stamp() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        internal static ArchiveDocument Load(byte[] encoded, string password)
        {
            byte[] raw = ArchiveFile.Decode(encoded, password);
            ArchiveDocument file;
            try { file = ArchiveJson.Read<ArchiveDocument>(raw); }
            catch (SerializationException ex) { throw new InvalidDataException("无法读取存档内容，请检查文件是否完整。", ex); }
            ArchiveContents.Need(file != null && file.Data != null && file.Previous != null && file.Removed != null);
            if (file.Format < 1 || file.Format > 6) throw new InvalidDataException("此版本无法读取该存档，请检查软件版本。");
            Guid id;
            ArchiveContents.Need(Guid.TryParseExact(file.Id, "N", out id) && Guid.TryParseExact(file.Head, "N", out id) &&
                !file.Previous.Contains(file.Head) && file.Previous.All(x => Guid.TryParseExact(x, "N", out id)));
            file.Data.Validate();
            ArchiveContents.Need(file.Format >= 6 || !file.Data.Tasks.Any(t => t.CompletedFor != null));
            return file;
        }
    }
}
