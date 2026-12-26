using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace LightNote
{
    public sealed partial class NoteWindow : SoftWindow
    {
        readonly Controller controller;
        public readonly Note Note;
        public QuickNoteEditor Editor { get; private set; }
        public DateTime SelectedDay { get { return selectedDay; } }
        Palette palette;
        TaskComposer composer;
        PlannerBoard board;
        Button more, minimize;
        Border appMark, headerSplit, resizeMark, savedMark;
        readonly Dictionary<string, Border> indicators = new Dictionary<string, Border>();
        TextBlock title, saveText, toastText;
        Button pin, dateButton, todayButton, undoButton, quickAction;
        readonly Dictionary<string, Button> tabs = new Dictionary<string, Button>();
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        Border writing, toast, divider, footer;
        Grid overlay;
        Note editingNote;
        AppearanceWindow appearance;
        IInputElement returnFocus;
        DateTime selectedDay;
        bool followToday, positioned, loadingEditor;
        readonly DoubleTabGesture doubleTab = new DoubleTabGesture();

        public NoteWindow(Controller controller, Note note) : base(true)
        {
            this.controller = controller; Note = note; note.Normalize();
            DateTime date; selectedDay = Planner.TryDate(note.JournalDate, DateTime.Today, out date) ? date : DateTime.Today; followToday = String.IsNullOrEmpty(note.JournalDate);
            MinWidth = Note.MinNoteWidth; MinHeight = Note.MinNoteHeight; MaxWidth = MaxHeight = Note.MaxNoteSize;
            Width = note.Width; Height = note.Height;
            Title = "牛马备忘录 · " + note.DisplayTitle; ShowInTaskbar = !controller.Store.TrayOnly;
            Rect area = SystemParameters.WorkArea; double vl = SystemParameters.VirtualScreenLeft, vr = vl + SystemParameters.VirtualScreenWidth, vt = SystemParameters.VirtualScreenTop, vb = vt + SystemParameters.VirtualScreenHeight;
            Left = note.Left < vr - 80 && note.Left + note.Width > vl + 80 ? note.Left : area.Left + 100;
            Top = note.Top >= vt && note.Top < vb - 80 ? note.Top : area.Top + 70;
            Build(); AttachFrame(); Render();
            Deactivated += delegate { if (openCommands != null) CloseOverlay(false); };
            Loaded += delegate { KeepReachable(); positioned = true; SaveGeometry(); if (overlay.Visibility != Visibility.Visible) FocusView(); };
            LocationChanged += delegate { if (positioned) SaveGeometry(); };
            SizeChanged += delegate { if (positioned) SaveGeometry(); };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            { if (!controller.Exiting && !controller.ReloadingArchive) { e.Cancel = true; controller.HideNote(Note); } };
            IsVisibleChanged += delegate
            {
                if (IsVisible && positioned) { KeepReachable(); SaveGeometry(); }
                if (!IsVisible) { board.CommitEditing(); if (planEditor == null) CloseOverlay(false); if (appearance != null) appearance.Close(); }
            };
            PreviewKeyDown += OnKey;
            if (Note.View == "note") ShowNotes();
            else SelectView("tasks");
        }

        static Grid TwoColumns()
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return grid;
        }
        void Place(FrameworkElement child, int index)
        { Grid.SetRow(child, index); Layout.Children.Add(child); }

        void Build()
        {
            foreach (int height in new[] { 37, -1, 0, -1, 30 })
                Layout.RowDefinitions.Add(new RowDefinition { Height = height < 0 ? GridLength.Auto : height == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(height) });
            Grid header = new Grid { Background = Brushes.Transparent };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 3, 0, 0) };
            header.Children.Add(strip);
            appMark = new Border { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 1), Background = Brushes.Transparent };
            appMark.Width = appMark.Height = 26;
            strip.Children.Add(appMark);
            foreach (string mode in new[] { "tasks", "note" })
            {
                string name = mode == "tasks" ? "任务" : "笔记";
                Button tab = Ui.Button(name, name, delegate
                {
                    if (mode == "tasks") FocusComposer();
                    else ShowNotes();
                });
                tab.Padding = new Thickness(5, 1, 5, 2); tab.FontSize = 13; tab.MinHeight = 24;
                tab.VerticalAlignment = VerticalAlignment.Center;
                var cell = new Grid { Margin = new Thickness(0, 0, 2, 0) };
                var indicator = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(1), IsHitTestVisible = false };
                tabs[mode] = tab; indicators[mode] = indicator;
                cell.Children.Add(tab); cell.Children.Add(indicator); strip.Children.Add(cell);
            }
            var drag = new Grid { Margin = new Thickness(1, 3, 1, 0), Background = Brushes.Transparent, ToolTip = "拖动便签" };
            Grid.SetColumn(drag, 1); header.Children.Add(drag);
            title = Ui.Text(Note.DisplayTitle, 11.5, "#686967");
            title.TextTrimming = TextTrimming.CharacterEllipsis; title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(5, 0, 5, 0); title.IsHitTestVisible = false; drag.Children.Add(title);
            drag.SizeChanged += delegate { UpdateCaption(drag.ActualWidth); };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 7, 0) };
            todayButton = Ui.Button("今天", "回到今天", delegate { if (OpenArchive != null) ShowNotes(); else ShowTasks(DateTime.Today); });
            todayButton.MinHeight = 22; todayButton.FontSize = 11.5; todayButton.Padding = new Thickness(3, 1, 3, 1);
            actions.Children.Add(todayButton);
            dateButton = Ui.Button("", "查看日期", BrowseDate);
            dateButton.MinHeight = 24; dateButton.FontSize = 12; dateButton.Padding = new Thickness(3, 2, 3, 2);
            actions.Children.Add(dateButton);
            headerSplit = new Border { Width = 1, Height = 13, Margin = new Thickness(2, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(headerSplit);
            pin = Ui.IconButton("pin", "置顶", "#788B7D", delegate { Note.Pinned = !Note.Pinned; Render(); controller.Changed(); });
            more = Ui.IconButton("more", "便签菜单", "#657189", OpenMenu);
            minimize = Ui.IconButton("hide", "收起便签", "#657189", delegate { controller.HideNote(Note); });
            foreach (var action in new[] { pin, more, minimize })
            {
                action.Width = 24; action.MinHeight = action.Height = 24; action.Padding = new Thickness(3);
                actions.Children.Add(action);
            }
            Grid.SetColumn(actions, 2); header.Children.Add(actions);
            divider = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Margin = new Thickness(9, 0, 9, 0) };
            Grid.SetColumnSpan(divider, 3); header.Children.Insert(0, divider);
            EnableMove(header); Place(header, 0);
            header.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if (e.PreviousSize.Width == 0 || HeaderMode(e.NewSize.Width) != HeaderMode(e.PreviousSize.Width)) UpdateDateLabel();
            };

            projects = new ProjectBar(this, controller.Store);
            composer = new TaskComposer(controller, this);
            var capture = new StackPanel();
            capture.Children.Add(projects); capture.Children.Add(composer); Place(capture, 1);
            board = new PlannerBoard(controller, this); Place(board, 2);
            Editor = new QuickNoteEditor();
            Editor.DraftRequested += delegate(string text)
            {
                if (!composer.FromSelection(text)) { Notice("一次最多保留 100 条草稿"); return; }
                SelectView("tasks"); ShowTasks(DateTime.Today);
            };
            Editor.Edited += delegate
            {
                if (loadingEditor || editingNote == null) return;
                if (editingNote.Trashed) return;
                if (editingNote.NewJournal && editingNote.JournalDate != null && String.IsNullOrWhiteSpace(editingNote.Markdown))
                    controller.Store.Notes.Remove(editingNote);
                else if (!controller.Store.Notes.Contains(editingNote))
                    controller.Store.Notes.Add(editingNote);
                controller.TextChanged(editingNote, this);
            };
            writing = new Border { Margin = new Thickness(11, 3, 11, 2), Child = new AdornerDecorator { Child = Editor } };
            Place(writing, 2);
            BuildFooter();
            overlay = new Grid { Background = Ui.Brush("#20000000"), Visibility = Visibility.Collapsed };
            overlay.SizeChanged += delegate { overlay.Clip = new RectangleGeometry(new Rect(overlay.RenderSize), 9, 9); };
            overlay.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            { if (e.OriginalSource == overlay) { CloseOverlay(true); e.Handled = true; } };
            overlay.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            { if (openCommands != null) { CloseOverlay(true); e.Handled = true; } };
            Grid.SetRowSpan(overlay, 5); Panel.SetZIndex(overlay, 10); Layout.Children.Add(overlay);
        }

        void BuildFooter()
        {
            Grid message = TwoColumns();
            toastText = Ui.Text("", 12, "#718469"); toastText.TextTrimming = TextTrimming.CharacterEllipsis;
            message.Children.Add(toastText);
            undoButton = Ui.Button("撤销", "撤销上次完成或删除", delegate { controller.Tasks.UndoCompletion(Note.Id); });
            undoButton.FontSize = 12; undoButton.MinHeight = 28; undoButton.Padding = new Thickness(7, 2, 0, 2);
            Grid.SetColumn(undoButton, 1); message.Children.Add(undoButton);
            toast = new Border { Margin = new Thickness(16, 2, 16, 3), Padding = new Thickness(10, 3, 10, 3), CornerRadius = new CornerRadius(8), Visibility = Visibility.Collapsed, Child = message };
            Place(toast, 3);
            toastTimer.Tick += delegate { DismissNotice(); };
            Grid bar = TwoColumns(); bar.Margin = new Thickness(0, 1, 0, 2);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            quickAction = Ui.Button("", "分阶段任务", QuickAction);
            quickAction.MinHeight = 24; quickAction.Padding = new Thickness(4, 1, 6, 1);
            tools.Children.Add(quickAction);
            tools.Children.Add(BuildTaskStatus()); bar.Children.Add(tools);
            var status = new StackPanel { Orientation = Orientation.Horizontal };
            saveText = Ui.Text("已保存", 10.5, "#8B9783"); saveText.Margin = new Thickness(0, 0, 8, 0); status.Children.Add(saveText);
            savedMark = new Border { Background = Brushes.Transparent, Padding = new Thickness(4, 3, 6, 3), ToolTip = "已自动保存到本机" };
            System.Windows.Automation.AutomationProperties.SetName(savedMark, "已保存");
            savedMark.ToolTipOpening += delegate { savedMark.ToolTip = ArchiveExchange.Status(controller.Store) + "\n点击打开存档与同步"; };
            savedMark.Cursor = Cursors.Hand;
            savedMark.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; };
            savedMark.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; controller.ShowArchives(); };
            status.Children.Add(savedMark);
            resizeMark = new Border { Width = 14, Height = 16, IsHitTestVisible = false,
                Margin = new Thickness(0, 5, -4, 0), VerticalAlignment = VerticalAlignment.Center };
            status.Children.Add(resizeMark); Grid.SetColumn(status, 1); bar.Children.Add(status);
            footer = new Border { Margin = new Thickness(9, 0, 9, 0), BorderThickness = new Thickness(0, 1, 0, 0), Child = bar };
            footer.Background = Brushes.Transparent;
            EnableMove(footer); Place(footer, 4);
        }
        public void Render()
        {
            palette = Palette.Get(Note.Theme); Shell.Background = Ui.Brush(palette.Paper);
            Shell.BorderBrush = Ui.Brush(palette.Key == "dark" ? "#494949" : "#CACAC7");
            appMark.Child = Brand.Mark(palette.Ink, 26, 8.5);
            title.Foreground = Ui.Brush(palette.Muted); dateButton.Foreground = Ui.Brush(palette.Muted);
            pin.Content = Ui.Glyph("pin", Note.Pinned ? palette.Accent : palette.Muted, 15);
            more.Content = Ui.Glyph("more", palette.Muted, 15);
            minimize.Content = Ui.Glyph("hide", palette.Muted, 15);
            resizeMark.Child = Ui.Glyph("corner", palette.Muted, 13);
            savedMark.Child = Ui.Glyph("check", palette.Key == "dark" ? "#6DDD9E" : "#16834F", 15);
            headerSplit.Background = Ui.Brush(palette.Line);
            UpdateCaption(((Grid)title.Parent).ActualWidth);
            todayButton.Foreground = undoButton.Foreground = Ui.Brush(palette.Accent);
            todayButton.Background = toast.Background = divider.Background = footer.BorderBrush = Ui.Brush(palette.Line);
            toastText.Foreground = Ui.Brush(palette.Ink);
            minimize.ToolTip = "收起这张便签，可从托盘的便签列表恢复";
            tabs["tasks"].ToolTip = "这张便签的任务 · Ctrl+N 快速录入";
            tabs["note"].ToolTip = "这张便签的笔记，切换日期后仍保留";
            UpdateQuickAction();
            Topmost = Note.Pinned; pin.Background = Note.Pinned ? Ui.Brush(palette.Line) : Brushes.Transparent;
            pin.ToolTip = Note.Pinned ? "取消置顶" : "让便签保持在其他窗口上方";
            composer.ApplyAppearance(); Editor.ApplyAppearance(Note);
            StyleTabs(); UpdateDateLabel(); RefreshPlanner(); SetSaveStatus(!controller.Unsaved, controller.SaveFailed);
        }
        void StyleTabs()
        {
            foreach (var tab in tabs)
            {
                bool active = Note.View == tab.Key;
                tab.Value.Foreground = Ui.Brush(active ? palette.Accent : palette.Muted);
                tab.Value.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                indicators[tab.Key].Background = active ? Ui.Brush(palette.Accent) : Brushes.Transparent;
            }
        }
        void OnKey(object sender, KeyEventArgs e)
        {
            if (gesture != FramePart.None) return;
            if (overlay.Visibility == Visibility.Visible)
            {
                var guide = overlay.Children.OfType<FeatureGuide>().FirstOrDefault();
                if (guide != null && guide.HandleKey(e)) { e.Handled = true; return; }
                if (NavigateMenu(e.Key)) { e.Handled = true; return; }
                if (e.Key == Key.Escape)
                {
                    var combo = Keyboard.FocusedElement as ComboBox;
                    if (combo != null && combo.IsDropDownOpen) combo.IsDropDownOpen = false;
                    else CloseOverlay(true);
                    e.Handled = true;
                }
                return;
            }
            if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None && doubleTab.Press(DateTime.UtcNow, e.IsRepeat))
            { QuickAction(); e.Handled = true; return; }
            if (e.Key != Key.Tab) doubleTab.Reset();
            if (e.Key == Key.N && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            { if (!e.IsRepeat) controller.NewNote(); e.Handled = true; return; }
            if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None && OpenArchive == null)
            { if (!e.IsRepeat) Rename(); e.Handled = true; return; }
            if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control) { FocusComposer(); projects.Open(); e.Handled = true; return; }
            if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { FocusComposer(); e.Handled = true; }
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { board.CommitEditing(); controller.Flush(); e.Handled = true; }
            if (e.Key == Key.Escape && Note.View != "tasks") { FocusComposer(); e.Handled = true; }
        }
        void FocusView()
        {
            if (Note.View == "tasks") composer.FocusFirst();
            else Editor.FocusEditor();
        }
        void SelectView(string mode)
        {
            bool change = Note.View != mode;
            Note.View = mode;
            more.ToolTip = "便签菜单 · 便签列表、存档与同步、使用指引";
            board.Visibility = composer.Visibility = mode == "tasks" ? Visibility.Visible : Visibility.Collapsed;
            UpdateProjectStrip();
            projectStatus.Visibility = mode == "tasks" && board.HasTasks ? Visibility.Visible : Visibility.Collapsed;
            writing.Visibility = mode == "tasks" ? Visibility.Collapsed : Visibility.Visible;
            if (mode != "tasks") DismissNotice();
            StyleTabs(); UpdateDateLabel(); UpdateQuickAction();
            if (change) controller.Changed();
            if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { if (!overlay.IsVisible) FocusView(); }));
        }
        public void CommitEditing() { board.CommitEditing(); }
        public void FocusComposer()
        {
            if (!LeavePopup()) return;
            if (Note.View != "tasks") SelectView("tasks");
            else composer.FocusFirst();
        }
        void BrowseDate()
        {
            PickDate(selectedDay, false, "查看日期", delegate(DateTime? value)
            {
                if (!value.HasValue) return;
                if (Note.View == "note") SelectView("tasks");
                ShowTasks(value.Value);
            }, dateButton);
        }
        public void ShowTasks(DateTime day)
        {
            selectedDay = day.Date; followToday = selectedDay == DateTime.Today;
            UpdateDateLabel(); RefreshPlanner(); composer.ApplyAppearance();
        }
        internal void RefreshCaption() { UpdateCaption(((Grid)title.Parent).ActualWidth); }
        void UpdateCaption(double space)
        {
            bool named = (controller.Store.DesktopNotes.Skip(1).Any() ||
                (Note.DisplayTitle != "便签" && Note.DisplayTitle != "任务")) && space >= 36;
            title.Text = Note.DisplayTitle;
            ((Grid)title.Parent).ToolTip = Note.DisplayTitle + " · F2 重命名，拖动顶栏移动";
            title.Visibility = named ? Visibility.Visible : Visibility.Collapsed;
            appMark.ToolTip = "牛马备忘录 · " + Note.DisplayTitle + "\n按住图标或顶栏空白处拖动";
        }
        static int HeaderMode(double width) { return width < 406 ? 0 : width < 490 ? 1 : 2; }

        void UpdateDateLabel()
        {
            bool today = selectedDay == DateTime.Today;
            int level = HeaderMode(Layout.ActualWidth > 0 ? Layout.ActualWidth : Width - 2);
            appMark.Visibility = Visibility.Visible;
            var dateRow = new StackPanel { Orientation = Orientation.Horizontal };
            string pattern = level == 2 ? "yyyy.MM.dd" : selectedDay.Year == DateTime.Today.Year ? "MM.dd" : "yy.MM.dd";
            var digits = Ui.Text(Planner.FormatDate(selectedDay, pattern), 12.5, palette.Muted); digits.FontFamily = Ui.Figures;
            dateRow.Children.Add(digits);
            string weekday = selectedDay.ToString("ddd", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
            if (level > 0) dateRow.Children.Add(Ui.Text(" " + weekday, 11.5, palette.Muted));
            dateRow.Children.Add(Ui.Glyph("down", palette.Muted, 12)); dateButton.Content = dateRow;
            dateButton.ToolTip = Planner.FormatDate(selectedDay, "yyyy.MM.dd") + " " + weekday + " · 查看日期";
            dateButton.Visibility = headerSplit.Visibility = Note.View == "note" ? Visibility.Collapsed : Visibility.Visible;
            bool archived = OpenArchive != null;
            todayButton.Visibility = archived || (!today && Note.View == "tasks") ? Visibility.Visible : Visibility.Collapsed;
            todayButton.Content = archived ? "‹ " + OpenArchive.JournalDate + " 日志" : "今天";
            todayButton.ToolTip = archived ? "返回当前便签的笔记" : "回到今天";
            System.Windows.Automation.AutomationProperties.SetName(todayButton, (string)todayButton.ToolTip);
        }

        int undoRevision;
        public void OnTaskChange()
        {
            RefreshPlanner();
            int revision = controller.Tasks.UndoRevisionFor(Note.Id);
            if (revision != undoRevision)
            {
                undoRevision = revision;
                DismissNotice();
                if (controller.Tasks.CanUndoFor(Note.Id) && Note.View == "tasks") Notice(controller.Tasks.CompletionMessageFor(Note.Id), true);
            }
        }
        public void Notice(string message, bool undo = false)
        {
            toastTimer.Stop(); toastText.Text = message;
            undoButton.Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
            toast.Visibility = Visibility.Visible; toastTimer.Start();
        }
        void DismissNotice() { toastTimer.Stop(); toast.Visibility = Visibility.Collapsed; }
        public void AfterAdd(List<PlannerTask> tasks)
        {
            bool firstTask = showFirstTaskTip;
            showFirstTaskTip = false;
            int notShown = tasks.Count(t => !Planner.IsPending(t, selectedDay));
            int outside = tasks.Count(t => !Project.Matches(Note.ProjectFilter, t.ProjectId));
            var last = tasks.LastOrDefault(t => Planner.IsPending(t, selectedDay) && Project.Matches(Note.ProjectFilter, t.ProjectId));
            if (last != null) board.Reveal(last);
            if (outside > 0)
                Notice(tasks.Count == 1 ? "已添加到「" + ProjectName(tasks[0].ProjectId) + "」" : "已保存，另有 " + outside + " 条在其他分类中");
            else if (notShown > 0) Notice("已保存，周一显示 " + notShown + " 条重复任务");
            else if (firstTask) Notice("点文字编辑，勾右侧方框完成，右键查看更多操作");
        }
        public void DayChanged(DateTime day)
        {
            if (followToday) ShowTasks(day);
            else { followToday = false; UpdateDateLabel(); RefreshPlanner(); }
        }
        internal void OpenListMatch(string query)
        {
            OpenListMatch(NoteLookup.Find(Note, controller.Store.TasksFor(Note.Id), query, DateTime.Today));
        }
        internal void OpenListMatch(NoteLookup match)
        {
            if (match == null) return;
            if (match.InNote) { ShowNotes(); return; }
            if (match.Task == null && match.DraftIndex < 0)
            {
                // Returning to a card must never discard an in-progress plan
                // or switch tabs just because the note also contains text.
                if (OpenArchive != null) ShowNotes();
                else if (overlay.Visibility != Visibility.Visible) FocusView();
                return;
            }
            if (!LeavePopup()) return;
            if (match.Task == null)
            {
                int i = match.DraftIndex;
                SelectView("tasks");
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                    if (Note.View == "tasks" && i < Note.Drafts.Count && overlay.Visibility != Visibility.Visible) composer.FocusRow(i);
                }));
                return;
            }
            var task = match.Task;
            if (task.NoteId != Note.Id || !controller.Store.PlannerTasks.Contains(task)) return;
            board.CommitEditing();
            if (!Project.Matches(Note.ProjectFilter, task.ProjectId)) { Note.ProjectFilter = null; controller.Changed(); }
            DateTime day = DateTime.Today;
            if (task.Done)
            {
                DateTime completed;
                if (Planner.TryDate(task.CompletedOn, day, out completed)) day = completed;
            }
            else
            {
                if (day < task.ScheduleStart) day = task.ScheduleStart;
                if (task.Repeat == "weekdays" && !Planner.DoneOn(task, day))
                {
                    int skip = day.DayOfWeek == DayOfWeek.Saturday ? 2 : day.DayOfWeek == DayOfWeek.Sunday ? 1 : 0;
                    if (day <= DateTime.MaxValue.Date.AddDays(-skip)) day = day.AddDays(skip);
                }
            }
            SelectView("tasks"); ShowTasks(day);
            board.ShowMatch(task, match.StageId);
        }
        public void ShowNotes() { if (LeavePopup()) Write(Note, "note"); }
        internal Note OpenArchive { get { return Note.View == "note" && editingNote != Note ? editingNote : null; } }
        public void ShowJournalFor(Note journal)
        {
            if (LeavePopup()) Write(journal, "note");
        }
        void Write(Note note, string mode)
        {
            if (editingNote != note) LoadEditor(note);
            SelectView(mode);
        }
        void LoadEditor(Note note)
        {
            loadingEditor = true;
            try { editingNote = note; Editor.LoadNote(note); Editor.ApplyAppearance(Note); }
            finally { loadingEditor = false; }
        }
        public void RefreshOpenText(Note note)
        {
            if (editingNote == null || Editor.IsKeyboardFocusWithin) return;
            if (editingNote == note || (note.JournalDate != null && note.JournalDate == editingNote.JournalDate)) LoadEditor(note);
        }
        public void PickDate(DateTime initial, bool canClear, string label, Action<DateTime?> choose, IInputElement focus, bool hasSelection = true)
        { CalendarPanel panel = new CalendarPanel(controller.Store, palette, initial, label, canClear, delegate(DateTime? value) { CloseOverlay(true); choose(value); }, delegate { CloseOverlay(true); }, hasSelection, Note); ShowOverlay(panel, 316, focus); }
        void ShowOverlay(FrameworkElement content, double width, IInputElement focus, TextBox initialField = null)
        {
            if (planEditor != null && overlay.Children.Count == 1 && (content is CalendarPanel || content is ProjectPicker))
            {
                planPlate = overlay.Children[0];
                planReturn = returnFocus;
            }
            openCommands = null;
            overlay.Background = Ui.Brush("#28000000");
            returnFocus = focus ?? Keyboard.FocusedElement; overlay.Children.Clear();
            double h = Layout.ActualHeight > 0 ? Layout.ActualHeight : Height - 2;
            double inset = h < 378 ? 6 : 12;
            double available = h - 2 * inset - 2;
            var calendar = content as CalendarPanel;
            if (calendar != null) calendar.FitInto(available);
            var projectPicker = content as ProjectPicker;
            if (projectPicker != null) projectPicker.FitInto(available);
            if (content is StackPanel && available < 320)
            {
                var compactMenu = (StackPanel)content;
                compactMenu.Margin = new Thickness(8, 6, 8, 6);
                foreach (Button item in compactMenu.Children.OfType<Button>())
                {
                    item.MinHeight = 26; item.Padding = new Thickness(9, 2, 9, 2);
                }
            }
            var viewport = new ScrollViewer { Content = content is PlanEditor ? null : content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            Border plate = new Border { Background = Ui.Brush(palette.Paper), BorderBrush = Ui.Brush(palette.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), MaxWidth = width, Margin = new Thickness(12, inset, 12, inset), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Child = content is PlanEditor ? content : viewport, Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.15 } }; overlay.Children.Add(plate); overlay.Visibility = Visibility.Visible;
            doubleTab.Reset(); KeyboardNavigation.SetTabNavigation(plate, KeyboardNavigationMode.Cycle);
            Panel panel = content as Panel;
            if (initialField != null)
            {
                // A ScrollViewer does not attach its children until layout. Move
                // keyboard focus before another keystroke can reach the composer.
                overlay.UpdateLayout();
                Action focusField = delegate
                {
                    if (!initialField.IsVisible || !IsActive) return;
                    Keyboard.Focus(initialField); initialField.SelectAll();
                };
                focusField();
                if (!initialField.IsKeyboardFocused) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, focusField);
            }
            else if (panel != null && !(content is CalendarPanel) && !(content is ProjectPicker) && !(content is ModelSettings))
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    if (!panel.IsVisible || !IsActive) return;
                    foreach (UIElement child in panel.Children) if (child is TextBox) { child.Focus(); return; }
                    foreach (UIElement child in panel.Children) if (child is Button) { child.Focus(); return; }
                }));
        }
        void CloseOverlay(bool restoreFocus)
        {
            if (overlay == null || KeepPlanOpen(restoreFocus)) return; openCommands = null; overlay.Visibility = Visibility.Collapsed; overlay.Children.Clear();
            if (restoreFocus) { FrameworkElement element = returnFocus as FrameworkElement; if (element != null && element.IsVisible) element.Focus(); else FocusView(); } returnFocus = null;
        }

        public void ChangeRepeat(PlannerTask task, IInputElement back)
        {
            PickRepeat(task.Repeat, task.DueDate.HasValue, delegate(string repeat)
            {
                controller.Tasks.SetRepeat(task, repeat, selectedDay);
                if (!board.Reveal(task) && repeat == "weekdays") Notice("已保存，周一显示");
            }, back);
        }
        StackPanel MenuPanel(string name)
        {
            StackPanel menu = new StackPanel { Margin = new Thickness(10) }; Grid head = new Grid(); head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); TextBlock heading = Ui.Text(name, 13, palette.Ink); heading.TextTrimming = TextTrimming.CharacterEllipsis; heading.Margin = new Thickness(8, 0, 3, 0); heading.FontWeight = FontWeights.SemiBold; head.Children.Add(heading); Button x = Ui.IconButton("close", "关闭菜单", palette.Muted, delegate { CloseOverlay(true); }); Grid.SetColumn(x, 1); head.Children.Add(x); menu.Children.Add(head); return menu;
        }
        void MenuAction(StackPanel menu, string text, string name, Action action)
        { Button item = Ui.Button(text, name, delegate { CloseOverlay(false); action(); }); item.HorizontalContentAlignment = HorizontalAlignment.Left; item.Foreground = Ui.Brush(palette.Ink); item.MinHeight = 30; menu.Children.Add(item); }
        internal void RefreshRecognition() { composer.ResetModel(); }
        internal void ShowRecognitionSettings()
        {
            if (controller.Models == null) return;
            ModelSettings panel = null;
            panel = new ModelSettings(controller.Models, palette, delegate
            {
                bool manual = !panel.Automatic;
                CloseOverlay(true);
                if (controller.Store.ManualRecognitionOnly != manual)
                {
                    controller.Store.ManualRecognitionOnly = manual;
                    controller.Changed(); controller.Flush();
                }
                controller.ModelsChanged();
            }, delegate { CloseOverlay(true); }, !controller.Store.ManualRecognitionOnly);
            ShowOverlay(panel, 310, more);
        }

        internal void Rename()
        {
            if (!LeavePopup()) return;
            var panel = MenuPanel("便签名称");
            TextBox input = Ui.Input("便签名称", Note.Title, 14, palette.Ink);
            input.MaxLength = 80;
            var field = new Border { Margin = new Thickness(6, 8, 6, 5), Padding = new Thickness(8, 5, 8, 5),
                BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(palette.Line),
                CornerRadius = new CornerRadius(5), Child = input };
            input.GotKeyboardFocus += delegate { field.BorderBrush = Ui.Brush(palette.Muted); };
            input.LostKeyboardFocus += delegate { field.BorderBrush = Ui.Brush(palette.Line); };
            panel.Children.Add(field);
            var error = Ui.Text("", 12, palette.Muted); error.Margin = new Thickness(7, 0, 7, 6);
            panel.Children.Add(error);
            Action save = delegate
            {
                string value = input.Text.Trim();
                if (value.Length == 0) { error.Text = "请输入便签名称"; input.Focus(); return; }
                if (controller.Store.DesktopNotes.Any(n => n != Note &&
                    String.Equals(n.Title, value, StringComparison.CurrentCultureIgnoreCase)))
                { error.Text = "已有同名便签，请换个名称"; input.Focus(); return; }
                Note.Title = value; Title = "牛马备忘录 · " + Note.DisplayTitle;
                UpdateCaption(((Grid)title.Parent).ActualWidth);
                controller.Changed(); CloseOverlay(true);
            };
            var confirm = Ui.Button("保存", "保存便签名称", save);
            confirm.Foreground = Ui.Brush(palette.Paper); confirm.Background = Ui.Brush(palette.Accent);
            confirm.HorizontalAlignment = HorizontalAlignment.Right;
            confirm.Margin = new Thickness(6, 0, 6, 1);
            panel.Children.Add(confirm);
            input.PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { save(); e.Handled = true; } };
            ShowOverlay(panel, 270, null, input);
        }
        public void ShowAppearance()
        { if (appearance != null) { appearance.Activate(); return; } appearance = new AppearanceWindow(controller, this) { Owner = this, Topmost = Topmost }; appearance.Closed += delegate { appearance = null; }; appearance.PositionNear(this); appearance.Show(); }
        public void SetSaveStatus(bool saved, bool failed)
        {
            bool ready = saved && !failed;
            savedMark.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
            saveText.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            saveText.Text = failed ? "未保存" : "保存中…";
            saveText.Foreground = Ui.Brush(failed ? (palette.Key == "dark" ? "#FFA399" : "#BA4035") : (palette.Key == "dark" ? "#ABADB2" : "#777B81"));
        }
        internal void DraftCountChanged() { if (quickAction != null) UpdateQuickAction(); }
        public void PreviewThreeTasks() { composer.ExpandBatch(); composer.ExpandBatch(); }
    }
}
