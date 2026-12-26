using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace LightNote
{
    internal sealed class ArchiveWindow : SoftWindow
    {
        const string Filter = "牛马备忘录存档 (*.niuma)|*.niuma";
        readonly NoteStore store;
        readonly Persistence storage;
        readonly TextBlock status;
        bool actionInProgress;
        internal void DismissIfIdle()
        {
            // A save picker or confirmation belongs to this window and gets the first Escape.
            if (!actionInProgress && IsVisible) Close();
        }
        internal ArchiveExchange Exchange;
        internal string Message;
        internal ArchiveWindow(NoteStore store, Persistence storage)
        {
            this.store = store; this.storage = storage;
            Title = "牛马备忘录 · 存档与同步";
            Width = Math.Min(426, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;
            MaxHeight = SystemParameters.WorkArea.Height;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            PanelTheme.Surface(Shell);
            var items = new StackPanel();
            Shell.Child = items;
            items.Children.Add(MakeHeader("存档与同步", Close));
            var content = new StackPanel { Margin = new Thickness(16, 0, 16, 12) };
            items.Children.Add(content);
            var link = store.Archive;
            if (link == null)
            {
                Heading(content, "随身存档");
                content.Children.Add(Lines("在这台电脑上创建存档，在另一台电脑上选择同一份文件。换电脑前后各同步一次。"));
            }
            else
            {
                Heading(content, Path.GetFileName(link.Path) + (link.Encrypted ? "   ·   已加密" : ""));
                var path = Lines(link.Path);
                path.TextWrapping = TextWrapping.NoWrap; path.TextTrimming = TextTrimming.CharacterEllipsis;
                path.ToolTip = link.Path; content.Children.Add(path);
                content.Children.Add(Lines(ArchiveExchange.Status(store)));
            }
            var row = Actions(content);
            if (link != null) Add(row, "立即同步", "合并本机与随身存档的修改，写回同一个文件", () => Read(false, true), true);
            if (link == null) Add(row, "创建存档", "将当前内容保存为可双向同步的随身存档", () => Create(false), true);
            Add(row, "选择存档", "首次接入或 U 盘盘符变化时，选择已有的 .niuma 文件", () => Read(false, false), false);
            if (link != null) Add(row, "另建存档", "新建并改用另一份存档，原文件保留", () => Create(false), false);

            content.Children.Add(new Border { Height = 1, Background = Ui.Brush(PanelTheme.Line), Margin = new Thickness(0, 14, 0, 11) });
            Heading(content, "备份与恢复");
            content.Children.Add(Lines("本机与存档各留 12 份自动备份。恢复只影响本机。"));
            var backups = Actions(content);
            Add(backups, "导出备份", "保存独立副本，不改变当前同步设置", () => Create(true), false);
            Add(backups, "恢复备份", "从自动备份或指定文件恢复，不会改写随身存档", () => Read(true, false), false);
            status = Lines("同步所有便签、任务、草稿和回收站。密钥及窗口设置留在本机。");
            status.Margin = new Thickness(0, 11, 0, 0); content.Children.Add(status);
            Loaded += delegate { row.Children[0].Focus(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; DismissIfIdle(); } };
        }
        static TextBlock Lines(string text)
        {
            var label = Ui.Text(text, 12, PanelTheme.Muted);
            label.TextWrapping = TextWrapping.Wrap; label.LineHeight = 18;
            label.Margin = new Thickness(0, 3, 0, 0); return label;
        }
        static void Heading(Panel content, string text)
        {
            var heading = Ui.Text(text, 13, PanelTheme.Ink);
            heading.FontWeight = FontWeights.SemiBold;
            heading.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.ToolTip = text;
            content.Children.Add(heading);
        }
        static Panel Actions(Panel content)
        {
            var row = new WrapPanel { Margin = new Thickness(-4, 5, 0, 0) };
            content.Children.Add(row); return row;
        }
        void Add(Panel row, string label, string hint, Action run, bool primary)
        {
            var button = Ui.Button(label, label, delegate {
                if (actionInProgress) return;
                actionInProgress = true;
                try { run(); }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    status.Foreground = Ui.Brush("#AD412E");
                    status.Text = ex.Message;
                }
                finally { actionInProgress = false; Mouse.OverrideCursor = null; }
            });
            PanelTheme.Compact(button);
            button.MinHeight = 30;
            button.ToolTip = hint;
            button.Margin = new Thickness(4, 3, 2, 0);
            button.Background = Ui.Brush(primary ? PanelTheme.Accent : PanelTheme.Tint);
            button.Foreground = Ui.Brush(primary ? PanelTheme.Paper : PanelTheme.Ink);
            row.Children.Add(button);
        }
        void Create(bool backup)
        {
            var save = new SaveFileDialog {
                Title = backup ? "导出独立备份" : "创建随身存档",
                FileName = backup ? "牛马备忘录-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") : "工作",
                Filter = Filter, DefaultExt = ".niuma", AddExtension = true, OverwritePrompt = false
            };
            if (save.ShowDialog(this) != true) { Focus(); return; }
            if (File.Exists(save.FileName)) throw new IOException("已有同名文件。请换个名称，或选择已有存档进行同步。");
            string password = ArchivePrompts.Password(this, true, Path.GetFileName(save.FileName));
            if (password == null) return;
            Mouse.OverrideCursor = Cursors.Wait;
            var exchange = new ArchiveExchange(storage, store);
            if (backup)
            {
                exchange.Export(save.FileName, password);
                Message = "已导出独立备份";
            }
            else
            {
                exchange.Create(save.FileName, password);
                Exchange = exchange;
                Message = "已创建随身存档 · 在另一台电脑点「选择存档」";
            }
            Close();
        }
        void Read(bool restore, bool quick)
        {
            var exchange = new ArchiveExchange(storage, store);
            string path;
            if (quick)
            {
                path = store.Archive.Path;
                if (!File.Exists(path)) throw new IOException("未找到随身存档。请接入 U 盘，或点「选择存档」重新定位文件。");
            }
            else
            {
                var open = new OpenFileDialog {
                    Title = restore ? "恢复本机内容" : "选择随身存档", Filter = Filter,
                    Multiselect = false, CheckFileExists = true, DefaultExt = ".niuma"
                };
                if (restore && Directory.Exists(exchange.BackupFolder)) open.InitialDirectory = exchange.BackupFolder;
                if (open.ShowDialog(this) != true) { Focus(); return; }
                path = open.FileName;
            }
            byte[] bytes = ArchiveFile.Read(path);
            string password = ArchiveFile.Encrypted(bytes) ? ArchivePrompts.Password(this, false, Path.GetFileName(path)) : "";
            if (password == null) return;
            Mouse.OverrideCursor = Cursors.Wait;
            if (restore)
            {
                exchange.Restore(path, bytes, password, text => {
                    Mouse.OverrideCursor = null;
                    return ArchivePrompts.Confirm(this, "恢复到这份存档？", text, "备份并恢复");
                });
                Message = "已恢复 · 原内容已备份";
            }
            else
            {
                exchange.Sync(path, bytes, password, (subject, field, local, incoming) => {
                    Mouse.OverrideCursor = null;
                    return ArchivePrompts.Choose(this, subject, field, local, incoming);
                }, text => {
                    Mouse.OverrideCursor = null;
                    return ArchivePrompts.Confirm(this, "合并这份随身存档？", text, "合并并使用");
                }, quick);
                Message = exchange.Sent == 0 && exchange.Received == 0 ? "本机和随身存档一致" :
                    "同步完成 · 本机更新 " + exchange.Received + " 项，存档更新 " + exchange.Sent + " 项";
                int added = exchange.Result.DesktopNotes.Count(n => n.Hidden && !store.DesktopNotes.Any(old => old.Id == n.Id));
                if (added > 0) Message = "同步完成 · " + added + " 张新便签可在「便签列表」查看";
            }
            Exchange = exchange;
            Close();
        }
    }

    public sealed partial class Controller
    {
        bool archiveOpen;
        internal bool ArchiveOpen { get { return archiveOpen; } }
        internal bool ReloadingArchive { get; private set; }

        internal void ShowArchives()
        {
            if (archiveOpen || Exiting || persistence == null) return;
            if (windows.Values.Any(w => !w.CheckPlanBeforeExit())) return;
            var host = PrimaryWindow();
            if (windows.Values.Any(w => w.HasOpenEditor))
            {
                host.Notice("请先完成或关闭便签中打开的编辑窗口"); return;
            }
            CommitEdits();
            if (analyzing.Count != 0) { host.Notice("有任务正在识别，完成后再同步"); return; }
            if (!Flush()) return;
            archiveOpen = true;
            try
            {
                var dialog = new ArchiveWindow(Store, persistence) { Owner = host };
                dialog.ShowDialog();
                if (dialog.Exchange != null) ApplyArchive(dialog.Exchange);
                if (dialog.Message != null) PrimaryWindow().Notice(dialog.Message);
            }
            finally { archiveOpen = false; }
        }

        internal void ApplyArchive(ArchiveExchange exchange)
        {
            var next = exchange.Result;
            if (!exchange.Reload) { Store.Archive = next.Archive; return; }
            // Drop references to old tasks and pending undo steps before recreating open views.
            ReloadingArchive = true;
            try
            {
                StopRecognition();
                foreach (var window in windows.Values.ToList()) window.Close();
                windows.Clear(); recent = null; hiddenTogether.Clear(); Tasks.ResetHistory();
                Store.Notes = next.Notes; Store.PlannerTasks = next.PlannerTasks; Store.Projects = next.Projects;
                Store.LastNoteId = next.LastNoteId; Store.TaskGuideDismissed = next.TaskGuideDismissed;
                Store.Archive = next.Archive;
                dirty = false; SaveFailed = false;
                if (manager != null) manager.Refresh();
            }
            finally { ReloadingArchive = false; }
            foreach (var note in Store.DesktopNotes.Where(n => !n.Hidden).OrderBy(n => n.Id == Store.LastNoteId).ToArray())
                GetWindow(note).Show();
        }
    }

    public sealed partial class NoteWindow
    {
        internal bool HasOpenEditor { get { return overlay.Visibility == Visibility.Visible && openCommands == null; } }
    }
}
