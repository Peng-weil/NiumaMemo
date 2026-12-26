using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace LightNote
{
    [DataContract]
    public sealed class TaskDraft
    {
        // Only non-empty drafts get an identity. Committing the same shared draft
        // offline on two machines must create the same logical task on both.
        [DataMember(EmitDefaultValue = false)] internal string CommitId;
        [DataMember(EmitDefaultValue = false)] internal List<MemoTag> Tags;
        internal void Track()
        {
            if (String.IsNullOrWhiteSpace(Text)) CommitId = null;
            else if (String.IsNullOrEmpty(CommitId)) CommitId = Guid.NewGuid().ToString("N");
        }
        [DataMember] public string Text = "";
        [DataMember(EmitDefaultValue = false)] public string DueOn;
        [DataMember(EmitDefaultValue = false)] public string Repeat;
        [DataMember(EmitDefaultValue = false)] public string ScheduleFrom;
        [DataMember(EmitDefaultValue = false)] public string ProjectId;
        [DataMember(EmitDefaultValue = false)] public bool ProjectChosen;
        // A choice made after seeing a route only overrides that particular
        // instruction. An older selection is the fallback for ordinary text.
        [DataMember(EmitDefaultValue = false)] internal string OverrideForProject;
        [DataMember(EmitDefaultValue = false)] public bool SkipRecognition;
        [DataMember(EmitDefaultValue = false)] public bool NoAutoDate;
        // Only present on the copy passed to TaskService.Add.
        internal bool PreviewAttempted;
        internal TaskInsight Insight;
        internal string OriginalText;
    }
    public sealed class UnsupportedDataVersionException : IOException
    { public UnsupportedDataVersionException() : base("数据来自更新版本的牛马备忘录，请使用更新版本打开。") { } }
    [DataContract]
    public sealed class TaskItem
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Text = "";
        [DataMember] public bool Done;
    }

    [DataContract]
    public sealed class Note
    {
        internal bool NewJournal;
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Title = "便签";
        [DataMember(EmitDefaultValue = false)] public string Markdown;
        [DataMember(EmitDefaultValue = false)] public string RichText;
        [DataMember(EmitDefaultValue = false)] public string JournalDate;
        [DataMember] public string View = "tasks";
        [DataMember(EmitDefaultValue = false)] public string ProjectFilter;
        // Per-note view preferences. ArchiveNote deliberately excludes these.
        [DataMember(EmitDefaultValue = false)] internal bool GroupByProject;
        [DataMember(EmitDefaultValue = false)] internal bool ManualDeadlineOrder;
        [DataMember(EmitDefaultValue = false)] internal List<string> ProjectOrder;
        [DataMember] public List<TaskDraft> Drafts = new List<TaskDraft>();
        [DataMember] public string Body = "";
        [DataMember] public string Mode = "markdown";
        [DataMember] public List<TaskItem> Tasks = new List<TaskItem>();
        [DataMember] public string Theme = "slate";
        [DataMember] public string Font = "Microsoft YaHei UI";
        [DataMember] public double FontSize = 14;
        [DataMember] public bool Bold;
        [DataMember] public bool Pinned;
        [DataMember] public bool Hidden;
        [DataMember] public bool Trashed;
        [DataMember] public double Left = 180;
        [DataMember] public double Top = 120;
        internal const double MinNoteWidth = 344, MinNoteHeight = 300, MaxNoteSize = 1600;
        [DataMember] public double Width = 420;
        [DataMember] public double Height = 544;
        [DataMember] public string Created = Planner.DateKey(DateTime.Today);
        public int Total { get { return Tasks.Count(t => !String.IsNullOrWhiteSpace(t.Text)); } }
        public int Completed { get { return Tasks.Count(t => !String.IsNullOrWhiteSpace(t.Text) && t.Done); } }
        public string DisplayTitle { get { return String.IsNullOrWhiteSpace(Title) ? "无标题便签" : Title; } }
        public string Preview
        {
            get
            {
                string value = Markdown ?? Body ?? "";
                return String.IsNullOrWhiteSpace(value) ? "还没有内容" : value.Replace('\r', ' ').Replace('\n', ' ');
            }
        }
        public void Normalize()
        {
            if (String.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("N");
            Title = Title ?? ""; Body = Body ?? "";
            if (View == "journal") View = "note";
            if (View != "note") View = "tasks";
            if (Drafts == null) Drafts = new List<TaskDraft>();
            Drafts = Drafts.Where(d => d != null).ToList();
            foreach (TaskDraft draft in Drafts)
            {
                draft.Text = draft.Text ?? "";
                if (!MemoTag.Valid(draft.Tags)) throw new SerializationException("草稿标签格式有误。");
                draft.Track();
                if (!Planner.IsRepeat(draft.Repeat)) draft.Repeat = null;
                DateTime due;
                draft.DueOn = Planner.TryDate(draft.DueOn, DateTime.Today, out due) ? Planner.DateKey(due) : null;
                if (draft.DueOn != null) draft.Repeat = null;
                draft.ScheduleFrom = draft.Repeat != null && Planner.TryDate(draft.ScheduleFrom, DateTime.Today, out due)
                    ? Planner.DateKey(due) : null;
            }
            if (Drafts.Count == 0) Drafts.Add(new TaskDraft());
            if (String.IsNullOrWhiteSpace(Theme)) Theme = "slate";
            if (String.IsNullOrWhiteSpace(Font)) Font = "Microsoft YaHei UI";
            if (Double.IsNaN(FontSize) || Double.IsInfinity(FontSize) || FontSize <= 0) FontSize = 14;
            FontSize = Math.Max(12, Math.Min(30, FontSize));
            if (Double.IsNaN(Width) || Double.IsInfinity(Width)) Width = 412;
            if (Double.IsNaN(Height) || Double.IsInfinity(Height)) Height = 510;
            Width = Math.Max(MinNoteWidth, Math.Min(MaxNoteSize, Width));
            Height = Math.Max(MinNoteHeight, Math.Min(MaxNoteSize, Height));
            if (Double.IsNaN(Left) || Double.IsInfinity(Left)) Left = 180;
            if (Double.IsNaN(Top) || Double.IsInfinity(Top)) Top = 120;
            if (Tasks == null) Tasks = new List<TaskItem>();
            Tasks = Tasks.Where(t => t != null).ToList();
            foreach (TaskItem item in Tasks)
            {
                if (String.IsNullOrWhiteSpace(item.Id)) item.Id = Guid.NewGuid().ToString("N");
                item.Text = item.Text ?? "";
            }
            if (Markdown == null)
            {
                string checklist = String.Join("\n", Tasks.Where(t => !String.IsNullOrWhiteSpace(t.Text)).Select(t => "- [" + (t.Done ? "x" : " ") + "] " + t.Text.Replace("\r\n", "\n").Replace("\n", "\n  ")));
                Markdown = Mode == "text" ? Body : checklist;
                string other = Mode == "text" ? checklist : Body;
                if (!String.IsNullOrWhiteSpace(other)) Markdown = String.IsNullOrWhiteSpace(Markdown) ? other : Markdown + "\n\n" + other;
            }
            Markdown = Markdown.Replace("\r\n", "\n").Replace('\r', '\n');
            Mode = "markdown";
            if (Tasks.Count == 0) Tasks.Add(new TaskItem());
        }
    }

    [DataContract]
    public sealed partial class NoteStore
    {
        public const int CurrentVersion = 16;
        [DataMember(EmitDefaultValue = false)] internal ArchiveLink Archive;
        [DataMember(EmitDefaultValue = false)] public string LastNoteId;
        [DataMember] public int Version = CurrentVersion;
        [DataMember] public string DefaultTheme = "slate";
        [DataMember] public string DefaultFont = "Microsoft YaHei UI";
        [DataMember] public double DefaultFontSize = 14;
        [DataMember] public bool DefaultBold;
        [DataMember] public bool Welcomed;
        [DataMember(EmitDefaultValue = false)] public bool TaskGuideDismissed;
        [DataMember] public bool TrayOnly;
        [DataMember(EmitDefaultValue = false)] public bool ManualRecognitionOnly;
        [DataMember] public List<Note> Notes = new List<Note>();
        [DataMember] public List<PlannerTask> PlannerTasks = new List<PlannerTask>();
        [DataMember] public List<Project> Projects = new List<Project>();
        static bool OriginalStyle(string theme, string font, double size, bool bold)
        {
            return theme == "cream" && font == "Microsoft YaHei UI" && size == 16 && !bold;
        }
        public void Normalize()
        {
            if (Notes == null) Notes = new List<Note>();
            Notes = Notes.Where(n => n != null).ToList();
            if (PlannerTasks == null) PlannerTasks = new List<PlannerTask>();
            PlannerTasks = PlannerTasks.Where(t => t != null).ToList();
            HashSet<string> taskIds = new HashSet<string>();
            foreach (PlannerTask task in PlannerTasks) { task.Normalize(); if (!taskIds.Add(task.Id)) { task.Id = Guid.NewGuid().ToString("N"); taskIds.Add(task.Id); } }
            HashSet<string> identifiers = new HashSet<string>();
            foreach (Note note in Notes)
            {
                if (Version < 6 && OriginalStyle(note.Theme, note.Font, note.FontSize, note.Bold))
                { note.Theme = "slate"; note.FontSize = 14; }
                note.Normalize();
                if (!identifiers.Add(note.Id)) { note.Id = Guid.NewGuid().ToString("N"); identifiers.Add(note.Id); }
            }
            BindNoteContents();
            Project.NormalizeStore(this);
            if (Version < 6 && OriginalStyle(DefaultTheme, DefaultFont, DefaultFontSize, DefaultBold))
            { DefaultTheme = "slate"; DefaultFontSize = 14; }
            if (String.IsNullOrWhiteSpace(DefaultTheme)) DefaultTheme = "slate";
            if (String.IsNullOrWhiteSpace(DefaultFont)) DefaultFont = "Microsoft YaHei UI";
            if (Double.IsNaN(DefaultFontSize) || Double.IsInfinity(DefaultFontSize) || DefaultFontSize <= 0) DefaultFontSize = 14;
            DefaultFontSize = Math.Max(12, Math.Min(30, DefaultFontSize));
        }
    }

    public sealed class Persistence
    {
        readonly string directory;
        public string FilePath { get { return Path.Combine(directory, "notes.json"); } }
        public string BackupPath { get { return Path.Combine(directory, "notes.previous.json"); } }
        public bool Recovered;
        public Persistence(string directory) { this.directory = Path.GetFullPath(directory); }
        static NoteStore Read(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            {
                NoteStore store = (NoteStore)new DataContractJsonSerializer(typeof(NoteStore)).ReadObject(stream);
                if (store == null) throw new SerializationException("便签数据为空。");
                if (store.Version > NoteStore.CurrentVersion) throw new UnsupportedDataVersionException();
                // An incomplete but parseable document must never replace a
                // valid backup on the next autosave. Empty arrays are valid.
                if (store.Notes == null || (store.Version >= 3 && store.PlannerTasks == null) ||
                    (store.Version >= 6 && store.Projects == null))
                    throw new SerializationException("便签文件缺少必要的数据。");
                store.Normalize(); return store;
            }
        }
        public NoteStore Load()
        {
            Directory.CreateDirectory(directory);
            Recovered = false;
            if (!File.Exists(FilePath))
            {
                // Starting an empty library would rotate the sole surviving
                // snapshot out of existence on the second automatic save.
                if (!File.Exists(BackupPath)) return new NoteStore();
                NoteStore previous;
                try
                {
                    previous = Read(BackupPath);
                    File.Copy(BackupPath, FilePath, false);
                }
                catch (UnsupportedDataVersionException) { throw; }
                catch (Exception error)
                {
                    throw new IOException("找不到便签主文件，自动备份也无法恢复。已保留备份，请先检查 Data 文件夹。", error);
                }
                Recovered = true;
                return FinishMigration(previous);
            }
            NoteStore loaded;
            try { loaded = Read(FilePath); }
            catch (UnsupportedDataVersionException) { throw; }
            catch (Exception primary)
            {
                if (!File.Exists(BackupPath)) throw new IOException("便签数据暂时无法读取。原文件已保留，请先备份 Data 文件夹。", primary);
                try
                {
                    NoteStore backup = Read(BackupPath);
                    File.Copy(FilePath, Path.Combine(directory, "notes.unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture) + ".json"), false);
                    File.Copy(BackupPath, FilePath, true);
                    Recovered = true; loaded = backup;
                }
                catch (Exception recovery) { throw new IOException("便签数据及备份暂时无法读取。所有原文件已保留。", recovery); }
            }
            // Snapshot failures are write errors. Never replace a readable file with an older backup.
            return FinishMigration(loaded);
        }
        NoteStore FinishMigration(NoteStore store)
        {
            if (store.Version < 2)
            {
                string original = Path.Combine(directory, "notes.before-markdown.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 2;
            }
            if (store.Version < 3)
            {
                string original = Path.Combine(directory, "notes.before-planner.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 3;
            }
            if (store.Version < 4)
            {
                string original = Path.Combine(directory, "notes.before-inline-flow.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 4;
            }
            if (store.Version < 5)
            {
                string original = Path.Combine(directory, "notes.before-rich-text.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 5;
            }
            if (store.Version < 6)
            {
                string original = Path.Combine(directory, "notes.before-projects.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 6;
            }
            if (store.Version < 7)
            {
                string original = Path.Combine(directory, "notes.before-recognition.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 7;
            }
            if (store.Version < 8)
            {
                string original = Path.Combine(directory, "notes.before-frame.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                // v7 measured the shadow gutter as part of each window.
                foreach (Note note in store.Notes.Where(n => String.IsNullOrEmpty(n.JournalDate)))
                {
                    note.Left += 13; note.Top += 13;
                    note.Width = Math.Max(370, note.Width) - 26;
                    note.Height = Math.Max(410, note.Height) - 26;
                }
                store.Version = 8;
            }
            if (store.Version < 9)
            {
                string original = Path.Combine(directory, "notes.before-stages.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 9;
            }
            if (store.Version < 10)
            {
                string original = Path.Combine(directory, "notes.before-independent-notes.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 10;
            }
            if (store.Version < 11)
            {
                string original = Path.Combine(directory, "notes.before-archives.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                store.Version = 11;
            }
            if (store.Version < 12)
            {
                string original = Path.Combine(directory, "notes.before-tags.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
                foreach (var task in store.PlannerTasks) MemoTag.Upgrade(task);
                store.Version = 12;
            }
            if (store.Version < 13)
            {
                // Version 12 silently discarded unknown repeat rules on reload.
                string original = Path.Combine(directory, "notes.before-recurrence.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
            }
            else if (store.Version == 13)
            {
                string original = Path.Combine(directory, "notes.before-custom-repeat.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
            }
            else if (store.Version == 14)
            {
                string original = Path.Combine(directory, "notes.before-completion-repeat.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
            }
            else if (store.Version == 15)
            {
                string original = Path.Combine(directory, "notes.before-actual-day.json");
                if (!File.Exists(original)) File.Copy(FilePath, original, false);
            }
            store.Version = NoteStore.CurrentVersion;
            return store;
        }
        public void Save(NoteStore store)
        {
            foreach (var note in store.Notes ?? new List<Note>())
                if (note != null && note.Drafts != null)
                    foreach (var draft in note.Drafts) if (draft != null) draft.Track();
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, "notes.writing.json");
            using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(NoteStore)).WriteObject(stream, store);
                stream.Flush(true);
            }
            if (!File.Exists(FilePath)) { File.Move(temporary, FilePath); return; }
            // A short-lived reader can block replacement. Keep both files intact
            // and retry only when Windows left both names in place.
            for (int attempt = 0; ; attempt++)
            {
                try { File.Replace(temporary, FilePath, BackupPath, true); return; }
                catch (IOException error)
                {
                    int code = error.HResult & 0xffff;
                    if (attempt >= 4 || (code != 32 && code != 33 && code != 1175) ||
                        !File.Exists(temporary) || !File.Exists(FilePath)) throw;
                    System.Threading.Thread.Sleep(20 << attempt);
                }
            }
        }
    }
}
