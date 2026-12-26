using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LightNote
{
    static class Program
    {
        static string Arg(string[] args, string name)
        { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        [STAThread]
        public static int Main(string[] args)
        {
            string report = Arg(args, "--self-test");
            string preview = Arg(args, "--render-preview");
            // Diagnostics and sample data must never populate a portable user's Data folder.
            string folder = Arg(args, "--data-dir") ?? (report != null || preview != null
                ? Path.Combine(Path.GetTempPath(), "LightNoteChecks")
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, args.Contains("--demo") ? "DemoData" : "Data"));
            if (report != null) return SelfTests.Run(folder, report);
            try
            {
                Application application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Ui.Initialize(application);
                using (var stream = typeof(Program).Assembly.GetManifestResourceStream("LightNote.ico"))
                {
                    var icons = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    Ui.AppImage = icons.Frames.OrderBy(frame => Math.Abs(frame.PixelWidth - 40)).First();
                    Ui.AppImage.Freeze();
                }
                if (preview != null) { Preview.Render(application, folder, preview, args); return 0; }
                string token;
                using (MD5 md5 = MD5.Create()) token = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToLowerInvariant()))).Replace("-", "");
                bool first;
                using (Mutex mutex = new Mutex(true, "Local\\LightNote-" + token, out first))
                using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\LightNote-show-" + token))
                {
                    if (!first) { show.Set(); return 0; }
                    Persistence persistence = new Persistence(folder);
                    NoteStore store = persistence.Load();
                    if (store.Notes.Count == 0)
                    {
                        if (args.Contains("--demo")) store = Demo.Store();
                        else store.CreateBlank();
                    }
                    Controller controller = new Controller(application, store, persistence, show, true);
                    application.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
                    {
                        e.Handled = true;
                        try { File.AppendAllText(Path.Combine(folder, "error.log"), DateTime.Now.ToString("s") + " " + e.Exception.ToString() + Environment.NewLine); } catch { }
                        MessageBox.Show("遇到一个界面问题，便签内容会继续保留。\n" + e.Exception.Message, "牛马备忘录", MessageBoxButton.OK, MessageBoxImage.Warning);
                    };
                    application.SessionEnding += delegate { controller.CommitEdits(); controller.Flush(); };
                    application.Startup += delegate { controller.Start(); };
                    application.Run();
                    controller.Dispose();
                    mutex.ReleaseMutex();
                }
                return 0;
            }
            catch (Exception error)
            {
                try { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "startup-error.log"), error.ToString()); } catch { }
                if (Arg(args, "--render-preview") != null) return 1;
                MessageBox.Show("牛马备忘录暂时无法打开。\n\n" + error.Message + "\n\n请把程序放在可以写入的普通文件夹中，再试一次。", "牛马备忘录", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }
    }

    public sealed partial class Controller : IDisposable
    {
        public readonly NoteStore Store;
        public readonly Application App;
        public readonly TaskService Tasks;
        internal readonly ModelClient Models;
        internal void ModelsChanged()
        {
            StopRecognition();
            foreach (var window in windows.Values) window.RefreshRecognition();
        }
        readonly Persistence persistence;
        readonly EventWaitHandle showSignal;
        readonly Dictionary<string, NoteWindow> windows = new Dictionary<string, NoteWindow>();
        readonly DispatcherTimer timer;
        Forms.NotifyIcon tray;
        System.Drawing.Icon trayIcon;
        NotesWindow manager;
        DateTime changedAt;
        bool dirty, saveErrorShown;
        public bool Exiting;
        public bool SaveFailed;
        internal bool Unsaved { get { return dirty; } }
        DateTime calendarDay = DateTime.Today;
        internal DateTime Today { get { return calendarDay; } }
        internal void RefreshToday(DateTime today)
        {
            if (calendarDay == today.Date) return;
            calendarDay = today.Date;
            foreach (NoteWindow window in windows.Values) window.DayChanged(calendarDay);
        }
        internal DateTime SchedulingDay(DateTime selected) { return selected.Date < calendarDay ? calendarDay : selected.Date; }
        public Controller(Application app, NoteStore store, Persistence persistence, EventWaitHandle showSignal, bool withTray, DateTime? referenceDay = null)
        {
            if (referenceDay.HasValue) calendarDay = referenceDay.Value.Date;
            App = app; Store = store; this.persistence = persistence; this.showSignal = showSignal;
            if (persistence != null) Models = new ModelClient(Path.GetDirectoryName(persistence.FilePath));
            Tasks = new TaskService(store); Tasks.Changed += delegate { PlannerChanged(); };
            Tasks.Editing += CancelRecognition;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += delegate
            {
                if (archiveOpen) return;
                if (showSignal != null && showSignal.WaitOne(0)) PrimaryWindow();
                if (dirty && (DateTime.UtcNow - changedAt).TotalMilliseconds > 550) Flush();
                RefreshToday(DateTime.Today);
            };
            if (withTray) CreateTray();
        }
        void CreateTray()
        {
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("LightNote.ico"))
            using (var icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize))
                trayIcon = (System.Drawing.Icon)icon.Clone();
            tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "牛马备忘录", Visible = true };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (archiveOpen) return;
                if (e.Button == Forms.MouseButtons.Left) App.Dispatcher.BeginInvoke(new Action(ToggleDesktop));
                if (e.Button == Forms.MouseButtons.Right)
                {
                    var click = Forms.Control.MousePosition;
                    App.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (!archiveOpen && !Exiting) CreateTrayMenu().ShowForTray(click);
                    }));
                }
            };
        }
        public CompactMenu CreateTrayMenu()
        {
            CompactMenu menu = new CompactMenu();
            NoteWindow owner = windows.Values.FirstOrDefault(w => w.IsVisible); if (owner != null) menu.Owner = owner;
            menu.Add("添加任务", "plus", delegate { NoteWindow host = PrimaryWindow(); host.FocusComposer(); host.ShowTasks(DateTime.Today); });
            menu.Add("笔记", "note", delegate { PrimaryWindow().ShowNotes(); }); menu.Add("便签列表", "list", ShowManager);
            menu.Add("存档与同步", "sync", ShowArchives);
            bool visible = windows.Values.Any(w => w.IsVisible);
            bool many = Store.Notes.Count(n => !n.Trashed && String.IsNullOrEmpty(n.JournalDate)) > 1;
            menu.Add(visible ? (many ? "收起全部便签" : "收起便签") : (many ? "显示全部便签" : "显示便签"), visible ? "hide" : "show", ToggleAll); menu.Separator(); menu.Add("退出", "exit", Exit);
            return menu;
        }
        public void Start()
        {
            string last = Store.LastNoteId;
            foreach (Note note in Store.DesktopNotes.Where(n => !n.Hidden).OrderBy(n => n.Id == last).ToList())
            {
                NoteWindow window = GetWindow(note);
                window.Show();
            }
            if (windows.Count == 0) PrimaryWindow();
            if (!persistence.Recovered && windows.Count == 1)
                windows.Values.Single().TryShowFirstGuide();
            Store.Welcomed = true;
            Changed(); Flush(); timer.Start();
            if (persistence.Recovered) MessageBox.Show("已从上一份自动备份恢复便签。原来的文件也已保留在 Data 文件夹中。", "牛马备忘录", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        NoteWindow recent;
        internal NoteWindow GetWindow(Note note)
        {
            NoteWindow window;
            if (!windows.TryGetValue(note.Id, out window))
            {
                window = new NoteWindow(this, note);
                windows.Add(note.Id, window);
                window.Activated += delegate
                {
                    if (note.Trashed || Exiting) return;
                    recent = window;
                    if (Store.LastNoteId != note.Id) { Store.LastNoteId = note.Id; Changed(); }
                };
            }
            return window;
        }
        public void Changed()
        {
            dirty = true; changedAt = DateTime.UtcNow;
            foreach (NoteWindow window in windows.Values) window.SetSaveStatus(false, false);
        }
        public bool Flush()
        {
            if (!dirty) return !SaveFailed;
            try
            {
                persistence.Save(Store); dirty = false; SaveFailed = false; saveErrorShown = false;
                foreach (NoteWindow window in windows.Values) window.SetSaveStatus(true, false);
                if (manager != null && manager.IsVisible) manager.Refresh();
                return true;
            }
            catch (Exception error)
            {
                SaveFailed = true; changedAt = DateTime.UtcNow.AddSeconds(4);
                foreach (NoteWindow window in windows.Values) window.SetSaveStatus(false, true);
                if (!saveErrorShown)
                {
                    saveErrorShown = true;
                    MessageBox.Show("这次还没能保存，内容仍在窗口里。\n请检查所在文件夹是否可以写入，或磁盘是否已满。\n\n" + error.Message, "牛马备忘录 · 保存遇到问题", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return false;
            }
        }
        internal bool IsOpen(Note note)
        {
            NoteWindow window;
            return windows.TryGetValue(note.Id, out window) && window.IsVisible;
        }
        internal bool IsCurrent(Note note) { return recent != null && recent.Note == note && IsOpen(note); }

        public Note NewNote()
        {
            var note = Store.CreateBlank();
            var visible = windows.Values.Where(w => w.IsVisible && !w.Note.Trashed).Select(w => w.Note).ToList();
            Note source = recent != null && visible.Contains(recent.Note) ? recent.Note : visible.LastOrDefault();
            if (source != null)
            {
                note.Width = source.Width; note.Height = source.Height;
                PlaceNewNote(note, source, visible, SystemParameters.WorkArea);
            }
            foreach (var window in windows.Values) window.RefreshCaption();
            ShowNote(note);
            if (manager != null && manager.IsVisible) manager.Refresh();
            return note;
        }
        internal static void PlaceNewNote(Note note, Note source, List<Note> visible, Rect area)
        {
            // Prefer a free space on either side, then cascade the title bars.
            double left = source.Left, top = source.Top;
            if (!area.IntersectsWith(new Rect(left, top, source.Width, source.Height)))
            {
                note.Left = left + 32; note.Top = top + 36;
                return;
            }
            var positions = new List<Point> {
                new Point(left + source.Width + 12, top), new Point(left - note.Width - 12, top),
                new Point(left, top + source.Height + 12), new Point(left, top - note.Height - 12),
                new Point(left + 32, top + 36), new Point(left - 32, top - 36),
                new Point(area.Left + 12, area.Top + 12), new Point(area.Right - note.Width - 12, area.Top + 12)
            };
            var best = positions.Select(p => new Rect(
                Math.Max(area.Left, Math.Min(area.Right - note.Width, p.X)),
                Math.Max(area.Top, Math.Min(area.Bottom - note.Height, p.Y)), note.Width, note.Height))
                .OrderBy(box => visible.Sum(other => {
                    var overlap = Rect.Intersect(box, new Rect(other.Left, other.Top, other.Width, other.Height));
                    if (overlap.IsEmpty) return 0.0;
                    return (overlap.Width * overlap.Height) * (other.Pinned ? 4 : 1);
                })).First();
            note.Left = best.Left; note.Top = best.Top;
        }
        public void ShowNote(Note note)
        {
            if (note.Trashed) return;
            if (!String.IsNullOrEmpty(note.JournalDate)) { NoteWindow host = PrimaryWindow(); host.ShowJournalFor(note); return; }
            hiddenTogether.Clear();
            note.Hidden = false;
            NoteWindow window = GetWindow(note);
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Show(); window.Activate(); Changed();
        }
        public void HideNote(Note note)
        { note.Hidden = true; GetWindow(note).Hide(); Changed(); }
        readonly List<string> hiddenTogether = new List<string>();
        void ToggleDesktop()
        {
            if (windows.Values.Any(w => w.IsVisible)) { HideAll(); return; }
            var group = Store.DesktopNotes.Where(n => hiddenTogether.Contains(n.Id)).OrderBy(n => n.Id == Store.LastNoteId).ToList();
            hiddenTogether.Clear();
            if (group.Count == 0) PrimaryWindow();
            else foreach (Note note in group) ShowNote(note);
        }
        public void ShowAll()
        {
            hiddenTogether.Clear();
            foreach (Note note in Store.DesktopNotes.ToList()) { note.Hidden = false; GetWindow(note).Show(); }
            NoteWindow last = windows.Values.LastOrDefault(w => w.IsVisible); if (last != null) last.Activate();
            if (!windows.Values.Any(w => w.IsVisible)) PrimaryWindow(); Changed();
        }
        public void HideAll()
        {
            hiddenTogether.Clear();
            string last = Store.LastNoteId;
            foreach (NoteWindow window in windows.Values.Where(w => w.IsVisible).ToArray())
            {
                hiddenTogether.Add(window.Note.Id);
                window.Note.Hidden = true; window.Hide();
            }
            Store.LastNoteId = last;
            if (manager != null) manager.Hide(); Changed();
        }
        void ToggleAll() { if (windows.Values.Any(w => w.IsVisible)) HideAll(); else ShowAll(); }
        public void Trash(Note note)
        {
            note.Trashed = true; note.Hidden = true;
            foreach (var task in Store.TasksFor(note.Id)) CancelRecognition(task);
            if (String.IsNullOrEmpty(note.JournalDate)) GetWindow(note).Hide();
            else foreach (NoteWindow window in windows.Values)
                if (window.OpenArchive == note) window.ShowNotes();
            Changed();
            if (manager != null) manager.Refresh();
        }
        public void Restore(Note note)
        { note.Trashed = false; note.Hidden = !String.IsNullOrEmpty(note.JournalDate); ShowNote(note); if (manager != null) manager.Refresh(); }
        public void ShowManager()
        {
            if (manager == null) manager = new NotesWindow(this);
            manager.Topmost = windows.Values.Any(w => w.IsVisible && w.Topmost);
            manager.Refresh(); manager.Show(); manager.Activate(); manager.FocusSearch();
        }
        public void SetDefaults(Note note)
        { Store.DefaultFont = note.Font; Store.DefaultFontSize = note.FontSize; Store.DefaultTheme = note.Theme; Store.DefaultBold = note.Bold; Changed(); }
        public void PlannerChanged()
        {
            // A real task or project edit ends onboarding, including deleting the last item.
            Store.TaskGuideDismissed = true;
            Changed();
            foreach (NoteWindow window in windows.Values) window.OnTaskChange();
        }
        public void TextChanged(Note note, NoteWindow sender)
        { Changed(); foreach (NoteWindow window in windows.Values) if (window != sender) window.RefreshOpenText(note); }
        NoteWindow PrimaryWindow()
        {
            var host = recent != null && recent.IsVisible && !recent.Note.Trashed ? recent :
                windows.Values.FirstOrDefault(w => w.IsVisible && !w.Note.Trashed);
            if (host == null && recent != null && !recent.Note.Trashed) host = recent;
            Note note = host != null ? host.Note :
                Store.DesktopNotes.FirstOrDefault(n => n.Id == Store.LastNoteId) ?? Store.DesktopNotes.FirstOrDefault() ?? Store.CreateBlank();
            ShowNote(note);
            return GetWindow(note);
        }
        public void CommitEdits()
        {
            foreach (var window in windows.Values) window.CommitEditing();
        }
        public void Exit()
        {
            if (windows.Values.Any(w => !w.CheckPlanBeforeExit())) return;
            CommitEdits();
            if (!Flush())
            {
                MessageBox.Show("便签还没有保存成功，请先保留窗口，解决保存问题后再退出。", "牛马备忘录", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Exiting = true; StopRecognition(); if (tray != null) tray.Visible = false; App.Shutdown();
        }
        public void Dispose() { Exiting = true; StopRecognition(); timer.Stop(); if (tray != null) tray.Dispose(); if (trayIcon != null) trayIcon.Dispose(); }
    }

    static class Demo
    {
        public static NoteStore Store()
        {
            Note a = new Note { Title = "工作便签", Markdown = "## 今天\n\n- [x] 整理资料\n- [ ] 回复邮件\n- [ ] 确认会议时间\n\n**备注**\n周五前完成初稿。\n\n文件名：`draft.md`", Left = 180, Top = 100, Width = 440, Height = 555, Theme = "cream" };
            Note b = new Note { Title = "笔记", Markdown = "## 会议记录\n\n- 时间：周三 14:00\n- 地点：线上\n\n### 需要确认\n\n1. 交付范围\n2. 截止日期\n\n> 会后补充讨论结果。", Theme = "sage", Left = 640, Top = 160, Width = 400, Height = 460, Font = "Microsoft YaHei UI", FontSize = 16 };
            a.Normalize(); b.Normalize();
            a.View = "tasks"; DateTime day = DateTime.Today;
            return new NoteStore { Projects = Project.Samples(), Notes = new List<Note> { a, b }, PlannerTasks = new List<PlannerTask> {
                new PlannerTask { NoteId = a.Id, Text = "整理会议记录", CreatedOn = Planner.DateKey(day.AddDays(-1)) },
                new PlannerTask { NoteId = a.Id, Text = "确认下周到访名单", CreatedOn = Planner.DateKey(day) },
                new PlannerTask { NoteId = a.Id, Text = "更新项目进度", Repeat = "daily", CreatedOn = Planner.DateKey(day) },
                new PlannerTask { NoteId = a.Id, Text = "确认合同修改意见", CreatedOn = Planner.DateKey(day.AddDays(-3)), DueOn = Planner.DateKey(day.AddDays(-1)) },
                new PlannerTask { NoteId = a.Id, Text = "提交周报", CreatedOn = Planner.DateKey(day), DueOn = Planner.DateKey(day) },
                new PlannerTask { NoteId = a.Id, Text = "核对实验数据", CreatedOn = Planner.DateKey(day), DueOn = Planner.DateKey(day.AddDays(1)) },
                new PlannerTask { NoteId = a.Id, Text = "完成项目初稿", CreatedOn = Planner.DateKey(day), DueOn = Planner.DateKey(day.AddDays(16)) },
                new PlannerTask { NoteId = a.Id, Text = "发出会议邀请", CreatedOn = Planner.DateKey(day), Done = true, CompletedOn = Planner.DateKey(day) }
            } };
        }
    }

}
