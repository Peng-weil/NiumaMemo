using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    // Edits a detached copy. No task is changed until all stages have passed validation.
    internal sealed class PlanEditor : Grid
    {
        sealed class Entry
        {
            public PlanStage Stage;
            public Grid Row;
            public TextBox Text;
            public TextBlock Number;
            public Button Date, Remove;
            public DateTime? Due, Suggested;
            public string SuggestedTitle, SuggestedLabel, Label;
            public readonly Border Badge = new Border { Margin = new Thickness(4, 0, 0, 0) };
            public DateTime? EffectiveDate { get { return Suggested ?? Due; } }
            public string EffectiveLabel { get { return Suggested.HasValue ? SuggestedLabel : Label; } }
            public bool Manual;
        }

        readonly NoteWindow owner;
        readonly Controller controller;
        readonly Palette p;
        readonly DateTime reference;
        readonly Action close;
        readonly Action<string, DateTime, string, List<PlanStage>> commit;
        readonly Entry main;
        readonly TaskCaption caption;
        readonly TextBox description;
        readonly List<Entry> entries = new List<Entry>();
        readonly StackPanel lines = new StackPanel();
        readonly Grid actions, discard;
        readonly Button project;
        readonly TextBlock error, conflictText;
        readonly Grid conflict;
        readonly Button extend;
        string WarningColor { get { return p.Key == "dark" ? "#FFAC94" : "#AE3D27"; } }
        internal string CalendarLabel { get { return main.Label; } }
        string projectId;
        Project proposal;
        internal Project PendingProject { get { return proposal != null && proposal.Id == projectId ? proposal : null; } }
        internal List<MemoTag> EditedTags { get; private set; }
        bool projectRemoved;
        bool changed, loading = true;
        internal bool HasChanges { get { return changed; } }
        internal string SourceTitle { get; private set; }

        internal PlanEditor(NoteWindow owner, Controller controller, Palette p, DateTime reference, string title,
            DateTime? due, string projectId, List<PlanStage> stages, string calendarLabel, Action close,
            Action<string, DateTime, string, List<PlanStage>> commit, List<PlanStage> suggestions = null,
            Project pendingProject = null, bool existingTask = false, List<MemoTag> initialTags = null)
        {
            this.owner = owner; this.controller = controller; this.p = p; this.reference = reference;
            this.close = close; this.commit = commit; this.projectId = projectId;
            proposal = pendingProject;
            bool compact = owner.Height < 350;
            Margin = compact ? new Thickness(11, 6, 11, 6) : new Thickness(13, 9, 13, 12);
            MaxHeight = 474;
            foreach (var n in compact ? new[] { 29, 38, 22, -1, 0, 34 } : new[] { 31, 42, 25, -1, 0, 39 })
                RowDefinitions.Add(new RowDefinition { Height = n < 0 ? new GridLength(1, GridUnitType.Star) : n == 0 ? GridLength.Auto : new GridLength(n) });

            var head = Columns(0, -1, 27);
            bool splitting = existingTask && (stages == null || stages.Count == 0);
            var heading = Ui.Text(splitting ? "拆分任务" : existingTask ? "编辑分阶段任务" : "分阶段任务", 14.5, p.Ink);
            heading.FontWeight = FontWeights.SemiBold;
            Put(head, heading, 0);
            project = Small("", "计划所属项目", PickProject);
            project.Margin = new Thickness(3, 0, 6, 0);
            Put(head, project, 1); RefreshProject();
            Put(head, Ui.IconButton("close", "关闭分阶段任务", p.Muted, close), 2);
            Place(head, 0);
            // Keep notes out of the date parser, including while splitting an
            // existing task that mentions dates in its supporting paragraph.
            if (existingTask) caption = TaskCaption.Read(title);
            main = MakeEntry(null, caption == null ? title : caption.Title, due);
            main.Label = calendarLabel; ShowDate(main);
            var taskFields = new StackPanel();
            taskFields.Children.Add(main.Row);
            RowDefinitions[1].Height = GridLength.Auto;
            Place(taskFields, 1);

            var label = Columns(0, 79, 24);
            var stageLabel = new StackPanel { Orientation = Orientation.Horizontal };
            stageLabel.Children.Add(Ui.Text("执行阶段", 11.5, p.Muted));
            if (existingTask) stageLabel.Children.Add(TagButton(initialTags ?? new List<MemoTag>()));
            description = Ui.Input("总任务说明", caption == null ? "" : caption.Detail, 12, p.Ink);
            description.FontFamily = main.Text.FontFamily;
            description.TextWrapping = TextWrapping.Wrap;
            description.MaxLines = compact ? 1 : 2;
            description.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            description.Padding = new Thickness(6, 2, 6, 2);
            description.ToolTip = "任务说明 · 不参与日期识别";
            description.TextChanged += delegate { Change(); };
            var notes = new Border { Child = description, BorderThickness = new Thickness(1),
                BorderBrush = Ui.Brush(p.Line), CornerRadius = new CornerRadius(4),
                Visibility = description.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible };
            taskFields.Children.Add(notes);
            var showNotes = Small("＋ 说明", "添加总任务说明", delegate { notes.Visibility = Visibility.Visible; description.Focus(); });
            showNotes.Click += delegate { showNotes.Visibility = Visibility.Collapsed; };
            showNotes.Visibility = notes.Visibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
            showNotes.MinHeight = 20; showNotes.FontSize = 11;
            showNotes.Padding = new Thickness(3, 0, 3, 0);
            stageLabel.Children.Add(showNotes);
            Put(label, stageLabel, 0);
            var dateLabel = Ui.Text("截止日期", 11.5, p.Muted);
            dateLabel.HorizontalAlignment = HorizontalAlignment.Center;
            Put(label, dateLabel, 1);
            Place(label, 2);
            var scroll = new ScrollViewer { Content = lines, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Place(scroll, 3);
            if (stages != null) foreach (var s in stages) Append(s.Copy());
            else if (suggestions != null) foreach (var s in suggestions) Append(s.Copy());
            if (entries.Count == 0) { Append(new PlanStage()); Append(new PlanStage()); }
            Renumber();

            error = Ui.Text("", 12, p.Key == "dark" ? "#FFAC94" : "#B14431");
            error.TextWrapping = TextWrapping.Wrap;
            error.Margin = new Thickness(0, 4, 0, 2); error.Visibility = Visibility.Collapsed;
            AutomationProperties.SetAutomationId(error, "PlanError");
            Place(error, 4);
            conflict = Columns(0, -1);
            conflict.Margin = new Thickness(0, 3, 0, 0);
            conflict.Visibility = Visibility.Collapsed;
            conflictText = Ui.Text("", 11.5, WarningColor);
            conflictText.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(conflictText, "PlanConflict");
            Put(conflict, conflictText, 0);
            extend = Small("", "延后总截止日", ExtendDeadline);
            extend.Margin = new Thickness(5, 0, 0, 0); extend.FontSize = 11.5;
            extend.Background = Ui.Brush(p.Line); extend.Foreground = Ui.Brush(p.Ink);
            Put(conflict, extend, 1);
            Place(conflict, 4);
            actions = Columns(0, -1, -1);
            var add = Small("＋ 添加阶段", "添加阶段", delegate { AddAndFocus(entries.Count); });
            add.ToolTip = "增加一个阶段 · 回车换行，也可直接粘贴多行";
            add.HorizontalAlignment = HorizontalAlignment.Left;
            Put(actions, add, 0);
            Put(actions, Small("取消", "取消编辑计划", close), 1);
            var submit = Primary(splitting ? "保存阶段" : existingTask ? "更新任务" : "创建任务", "保存分阶段任务", Submit);
            submit.ToolTip = "保存总任务和全部阶段 · Ctrl+Enter";
            Put(actions, submit, 2); Place(actions, 5);
            discard = Columns(0, -1, -1);
            Put(discard, Ui.Text("放弃更改？", 12, p.Ink), 0);
            Put(discard, Small("放弃", "放弃计划更改", delegate { changed = false; close(); }), 1);
            Put(discard, Primary("继续编辑", "继续编辑计划", Resume), 2);
            discard.Visibility = Visibility.Collapsed; Place(discard, 5);
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
                { e.Handled = true; if (!e.IsRepeat) Submit(); }
            };
            loading = false;
        }

        static Grid Columns(params int[] widths)
        {
            var row = new Grid();
            foreach (int w in widths) row.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? GridLength.Auto :
                w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            return row;
        }
        static void Put(Grid grid, FrameworkElement element, int column)
        { SetColumn(element, column); grid.Children.Add(element); }
        void Place(FrameworkElement element, int row)
        { SetRow(element, row); Children.Add(element); }
        Button Small(string text, string name, Action click)
        {
            Button b = Ui.Button(text, name, click);
            b.FontSize = 12; b.Foreground = Ui.Brush(p.Muted);
            b.Padding = new Thickness(6, 2, 6, 2); b.MinHeight = 26;
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }
        Button Primary(string text, string name, Action click)
        {
            Button b = Small(text, name, click);
            b.Margin = new Thickness(6, 0, 0, 0); b.Padding = new Thickness(12, 4, 12, 4);
            b.Background = Ui.Brush(p.Accent); b.Foreground = Ui.Brush(p.Paper);
            b.MinHeight = 28; return b;
        }
        Button TagButton(List<MemoTag> initial)
        {
            Button button = null;
            button = Small("标签", "分阶段任务标签", delegate
            {
                var due = main.EffectiveDate;
                var current = MemoTag.ForDate(EditedTags ?? initial, due.HasValue ? Planner.DateKey(due.Value) : null);
                owner.ShowTags(current, button, delegate(List<MemoTag> values)
                {
                    var edited = MemoTag.Edited(current, values);
                    if (MemoTag.Same(current, edited)) return;
                    EditedTags = edited;
                    Change();
                });
            });
            button.MinHeight = 20;
            button.Padding = new Thickness(5, 0, 5, 0);
            button.Margin = new Thickness(8, 0, 0, 0);
            button.Background = Ui.Brush(p.Line);
            button.ToolTip = "编辑总任务的标签";
            return button;
        }
        internal Project StageProject(string name, int color)
        {
            proposal = InputWorkflow.NewProject(controller.Store, new TaskDraft(), name);
            proposal.Color = color;
            return proposal;
        }
        void PickProject()
        {
            var offered = proposal;
            owner.PickProject(projectId, false, delegate(string id)
            {
                // The picker may still hold a temporary ID that was resolved
                // while it was open in another window.
                if (offered != null && offered.Id == id && proposal == null)
                {
                    var match = InputWorkflow.FindProject(controller.Store, offered.Name, true);
                    if (match == null) { Error("项目已变化，请重新选择。"); return; }
                    id = match.Id;
                }
                if (id != projectId) { projectId = id; Change(); }
                projectRemoved = false;
                RefreshProject();
            }, project, offered);
        }
        internal void RefreshProject()
        {
            // Reuse a matching project created in another window while editing.
            // Once bound to a real project, follow its ID through later renames.
            if (proposal != null)
            {
                var match = InputWorkflow.FindProject(controller.Store, proposal.Name, true);
                if (match != null)
                {
                    if (projectId == proposal.Id) projectId = match.Id;
                    proposal = null;
                }
            }
            Project current = PendingProject ?? Project.Find(controller.Store, projectId);
            if (current == null && projectId != null)
            {
                projectId = null;
                projectRemoved = true;
            }
            var label = (StackPanel)Ui.ProjectLabel(current, p, 82, "未分类", false);
            if (PendingProject != null) label.Children.Insert(0, Ui.Text("新建 ", 11, p.Muted));
            label.Children.Add(Ui.Glyph("down", p.Muted, 13));
            project.Content = label;
            project.ToolTip = PendingProject != null ? "保存计划时新建「" + current.Name + "」，点击可改选项目" :
                projectRemoved ? "原项目已移除，可重新选择或保存为未分类" :
                current == null ? "选择所属项目" : "所属项目 · " + current.Name;
        }

        Entry MakeEntry(PlanStage stage, string value, DateTime? due)
        {
            bool root = stage == null;
            var e = new Entry { Stage = stage, Due = due, Label = root ? null : stage.DateLabel, Row = root ? Columns(0, -1) : Columns(24, 0, 79, 24) };
            e.Row.Height = root ? 37 : owner.Height < 350 ? 33 : 36;
            var field = new Grid { Margin = new Thickness(1, 0, 1, 0) };
            var text = Ui.Input(root ? "总任务" : "阶段名称", value ?? "", root ? 13.5 : 13, p.Ink);
            text.FontFamily = Ui.TaskFont(owner.Note);
            if (root && owner.Note.Bold) text.FontWeight = FontWeights.Bold;
            e.Text = text; text.VerticalContentAlignment = VerticalAlignment.Center;
            if (stage != null && stage.Done) text.Foreground = Ui.Brush(p.Muted);
            var hint = Ui.Text(root ? "总任务，可带截止日期" : entries.Count == 0 ? "如 这周日完成构思" : "阶段名称", 12.5, p.Muted);
            string help = root ? "可连同日期输入，或将总任务和各阶段分行粘贴" : "可直接输入日期 · Enter 下一行 · Shift+Enter 在下方插入";
            AutomationProperties.SetHelpText(text, help);
            ToolTipService.SetPlacement(text, System.Windows.Controls.Primitives.PlacementMode.Top);
            Action updateHelp = delegate { text.ToolTip = text.Text.Length == 0 && !text.IsKeyboardFocusWithin ? help : null; };
            updateHelp();
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            hint.IsHitTestVisible = false;
            hint.Visibility = text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            field.Children.Add(text); field.Children.Add(hint);
            var input = new DockPanel(); DockPanel.SetDock(e.Badge, Dock.Right);
            input.Children.Add(e.Badge); input.Children.Add(field);
            var plate = new Border { BorderBrush = Ui.Brush(p.Line), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Child = input, Padding = new Thickness(6, 0, 6, 0),
                Background = Ui.Brush(p.Key == "dark" ? "#272729" : "#FFFFFF"), Margin = new Thickness(0, 2, 2, 2) };
            Put(e.Row, plate, root ? 0 : 1);
            e.Date = Small("", root ? "总截止日" : "阶段截止日", delegate { Pick(e); });
            e.Date.Padding = new Thickness(4, 1, 4, 1); e.Date.MinHeight = 28;
            if (root) e.Date.Margin = new Thickness(3, 0, 0, 0);
            Put(e.Row, e.Date, root ? 1 : 2);
            if (!root)
            {
                e.Number = Ui.Text("", 11.5, p.Muted); e.Number.FontFamily = Ui.Figures;
                Put(e.Row, e.Number, 0);
                e.Remove = Ui.IconButton("close", "移除阶段", p.Muted, delegate { Remove(e); });
                e.Remove.Width = 23; e.Remove.Padding = new Thickness(3); Put(e.Row, e.Remove, 3);
            }
            text.TextChanged += delegate
            {
                hint.Visibility = text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                updateHelp(); Change(); Suggest(e); UpdateConflict();
            };
            text.GotKeyboardFocus += delegate { updateHelp(); plate.BorderBrush = Ui.Brush(p.Muted); };
            text.LostKeyboardFocus += delegate { updateHelp(); plate.BorderBrush = Ui.Brush(p.Line); AcceptDate(e); };
            text.PreviewKeyDown += delegate(object sender, KeyEventArgs key)
            {
                if (key.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    key.Handled = true;
                    if (!key.IsRepeat) { AcceptDate(e); AddAndFocus(root ? 0 : entries.IndexOf(e) + 1); }
                    return;
                }
                if (key.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
                key.Handled = true; if (key.IsRepeat) return;
                AcceptDate(e);
                int next = root ? 0 : entries.IndexOf(e) + 1;
                if (next < entries.Count) FocusEntry(entries[next]);
                else if (text.Text.Trim().Length != 0) AddAndFocus(next);
                else Submit();
            };
            DataObject.AddPastingHandler(text, delegate(object s, DataObjectPastingEventArgs paste)
            {
                if (!paste.DataObject.GetDataPresent(DataFormats.UnicodeText)) return;
                string[] values = TaskComposer.SplitLines(paste.DataObject.GetData(DataFormats.UnicodeText) as string ?? "");
                if (values.Length < 2) return;
                paste.CancelCommand();
                if (entries.Count + values.Length > 101) { Error("一次最多录入 100 个阶段。"); return; }
                text.SelectedText = values[0]; AcceptDate(e);
                int insert = root ? 0 : entries.IndexOf(e) + 1;
                foreach (var item in values.Skip(1))
                {
                    if (insert == entries.Count || !Empty(entries[insert])) Append(new PlanStage(), insert);
                    var row = entries[insert++]; row.Text.Text = item; AcceptDate(row);
                }
                Renumber(); FocusEntry(entries[insert - 1]);
            });
            ShowDate(e);
            return e;
        }

        void Append(PlanStage stage, int index = -1)
        {
            if (index < 0) index = entries.Count;
            var row = MakeEntry(stage, stage.Text, stage.DueDate);
            entries.Insert(index, row); lines.Children.Insert(index, row.Row);
        }
        void Renumber()
        {
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                string n = (i + 1).ToString();
                e.Number.Text = e.Stage.Done ? "✓" : (i + 1).ToString("00");
                e.Number.ToolTip = e.Stage.Done ? "完成于 " + e.Stage.CompletedOn : "第 " + n + " 阶段";
                e.Remove.Visibility = entries.Count > 1 ? Visibility.Visible : Visibility.Hidden;
                string name = "移除阶段 " + n;
                AutomationProperties.SetName(e.Remove, name); e.Remove.ToolTip = name;
                AutomationProperties.SetName(e.Date, "阶段截止日 " + n);
                AutomationProperties.SetName(e.Text, "阶段名称 " + n);
            }
            UpdateConflict();
        }
        static bool Empty(Entry e)
        { return String.IsNullOrWhiteSpace(e.Text.Text) && !e.Due.HasValue && !e.Stage.Done; }
        void AddAndFocus(int index)
        {
            if (entries.Count >= 100) { Error("一个任务最多录入 100 个阶段。"); return; }
            Append(new PlanStage(), index); Renumber(); FocusEntry(entries[index]);
        }
        void Remove(Entry e)
        {
            if (entries.Count < 2) return;
            if (e.Stage.Done && !Object.ReferenceEquals(error.Tag, e))
            { Error("该阶段已有完成记录，再点一次移除。"); error.Tag = e; return; }
            if (!Empty(e)) Change();
            int i = entries.IndexOf(e);
            entries.Remove(e); lines.Children.Remove(e.Row); Renumber();
            FocusEntry(entries[Math.Min(i, entries.Count - 1)]);
        }
        void FocusEntry(Entry e)
        {
            e.Text.Focus(); e.Text.CaretIndex = e.Text.Text.Length;
            e.Row.BringIntoView();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { if (e.Text.IsKeyboardFocused) e.Row.BringIntoView(); }));
        }
        internal void Start(string stageId, bool focusDetail = false)
        {
            // Older forms kept date phrases in the name even after the calendar
            // was set. Only move a phrase out if it matches the saved date exactly.
            loading = true;
            try
            {
                foreach (var e in new[] { main }.Concat(entries))
                {
                    if (String.IsNullOrWhiteSpace(e.Text.Text)) continue;
                    Suggest(e);
                    if (!e.Due.HasValue || e.Suggested == e.Due) AcceptDate(e);
                    else { e.Suggested = null; e.SuggestedTitle = null; ShowDate(e); }
                }
            }
            finally { loading = false; }
            UpdateConflict();
            var row = entries.FirstOrDefault(e => e.Stage.Id == stageId);
            if (row != null) { Pick(row); return; }
            if (focusDetail && description.Text.Length > 0)
            {
                description.Focus(); description.CaretIndex = description.Text.Length; return;
            }
            var first = String.IsNullOrWhiteSpace(main.Text.Text) ? main : entries.FirstOrDefault(e => !e.Stage.Done) ?? main;
            FocusEntry(first);
        }
        void Suggest(Entry e)
        {
            string title, label; DateTime date;
            e.Suggested = null; e.SuggestedTitle = e.SuggestedLabel = null;
            if (PlanDates.TryExtract(e.Text.Text, reference, out title, out date, out label) && (!e.Manual || date == e.Due))
            { e.Suggested = date; e.SuggestedTitle = title; e.SuggestedLabel = label; }
            ShowDate(e);
        }
        void AcceptDate(Entry e)
        {
            if (!e.Suggested.HasValue) return;
            if (e == main) SourceTitle = e.Text.Text.Trim();
            else e.Stage.OriginalText = e.Text.Text.Trim();
            e.Due = e.Suggested; e.Label = e.SuggestedLabel;
            string title = e.SuggestedTitle;
            e.Suggested = null; e.SuggestedTitle = null;
            e.Text.Text = title;
            ShowDate(e); UpdateConflict();
        }
        void ShowDate(Entry e)
        {
            var date = e.EffectiveDate;
            Ui.Milestone(e.Badge, e.EffectiveLabel, p);
            if (e.EffectiveLabel != null)
            {
                string raw = e.Suggested.HasValue ? e.Text.Text : e.Stage == null ? SourceTitle : e.Stage.OriginalText;
                if (!String.IsNullOrEmpty(raw)) e.Badge.ToolTip = "原文  " + raw;
            }
            bool root = e.Stage == null;
            string value = date.HasValue ? Planner.FormatDate(date.Value, date.Value.Year == reference.Year ? "M.d" : "yyyy.M.d") : "";
            e.Date.Content = root ? (date.HasValue ? "总截止 " + value : "总截止日") :
                date.HasValue ? value : "选日期";
            e.Date.Foreground = Ui.Brush(date.HasValue ? p.Ink : p.Muted);
            e.Date.Background = root ? Ui.Brush(p.Line) : Brushes.Transparent;
            e.Date.ToolTip = date.HasValue ? date.Value.ToString("yyyy.M.d dddd", System.Globalization.CultureInfo.GetCultureInfo("zh-CN")) +
                " · 修改日期" : "点选日期，也可在名称里写“下周日之前”";
        }
        void Pick(Entry e)
        {
            AcceptDate(e);
            var initial = e.Due ?? reference;
            if (e.Stage != null && !e.Due.HasValue)
            {
                var before = entries.TakeWhile(x => x != e).LastOrDefault(a => a.Due.HasValue);
                if (before != null && before.Due.Value > initial) initial = before.Due.Value;
            }
            owner.PickDate(initial, true, e.Stage == null ? "总截止日" : "第 " + (entries.IndexOf(e) + 1) + " 阶段截止日",
                delegate(DateTime? date)
                {
                    if (date != e.Due) { Change(); e.Label = null; }
                    e.Manual = date.HasValue;
                    e.Due = date; ShowDate(e); UpdateConflict(); FocusEntry(e);
                }, e.Date, e.Due.HasValue);
        }

        // Use the values the user sees, including the suggestion in the active
        // row. Neither a conflict nor its resolution commits the form.
        void UpdateConflict()
        {
            if (loading || main == null || conflict == null) return;
            DateTime? limit = main.EffectiveDate;
            Entry last = null;
            foreach (var row in entries)
            {
                DateTime? due = row.EffectiveDate;
                bool late = limit.HasValue && due.HasValue && due.Value > limit.Value;
                row.Date.Foreground = Ui.Brush(late ? WarningColor : due.HasValue ? p.Ink : p.Muted);
                row.Date.Background = late ? Ui.Brush(p.Key == "dark" ? "#482F28" : "#FFF0EA") : Brushes.Transparent;
                if (late && (last == null || due > last.EffectiveDate)) last = row;
            }
            bool show = last != null && error.Visibility != Visibility.Visible && discard.Visibility != Visibility.Visible;
            bool opening = show && conflict.Visibility != Visibility.Visible;
            conflict.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            if (opening && last.Text.IsKeyboardFocused)
            {
                var active = last;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    if (active.Text.IsKeyboardFocused && conflict.IsVisible) active.Row.BringIntoView();
                }));
            }
            var latest = last.EffectiveDate.Value;
            var total = limit.Value;
            string format = latest.Year == total.Year ? "M.d" : "yyyy.M.d";
            var dateText = Planner.FormatDate(latest, format);
            conflictText.Text = "第 " + (entries.IndexOf(last) + 1) + " 阶段 " + dateText + " 晚于总截止 " + Planner.FormatDate(total, format);
            extend.Content = "总截止延至 " + dateText;
            extend.ToolTip = "将总截止日延至 " + Planner.FormatDate(latest, "yyyy.M.d") + "，也可以直接修改阶段日期";
        }

        void ExtendDeadline()
        {
            var latest = entries.Select(e => e.EffectiveDate).Max();
            if (!latest.HasValue || !main.EffectiveDate.HasValue || latest <= main.EffectiveDate) return;
            AcceptDate(main);
            main.Due = latest; main.Manual = true; main.Label = null;
            Change(); ShowDate(main); UpdateConflict();
        }

        void Change()
        {
            if (loading) return;
            changed = true; Resume();
        }
        void Error(string message)
        {
            conflict.Visibility = Visibility.Collapsed;
            error.Text = message; error.Tag = null; error.Visibility = Visibility.Visible;
        }
        void Resume()
        {
            if (error == null) return;
            error.Tag = null; error.Visibility = discard.Visibility = Visibility.Collapsed;
            actions.Visibility = Visibility.Visible; UpdateConflict();
        }
        internal void WarnDiscard()
        {
            actions.Visibility = conflict.Visibility = Visibility.Collapsed; discard.Visibility = Visibility.Visible;
        }
        internal bool ConfirmDiscard()
        {
            if (!changed) return false;
            if (discard.Visibility == Visibility.Visible) { Resume(); return true; }
            WarnDiscard(); return true;
        }
        void Submit()
        {
            Resume();
            RefreshProject();
            AcceptDate(main);
            if (String.IsNullOrWhiteSpace(main.Text.Text)) { Error("请填写总任务名称。"); FocusEntry(main); return; }
            if (!main.Due.HasValue) { Error("请选择总截止日。"); main.Date.Focus(); return; }
            var result = new List<PlanStage>();
            foreach (Entry e in entries)
            {
                AcceptDate(e);
                if (Empty(e) && String.IsNullOrWhiteSpace(e.Stage.Text)) continue;
                PlanStage stage = e.Stage.Copy(); stage.Text = e.Text.Text.Trim(); stage.DateLabel = e.Label;
                stage.DueOn = e.Due.HasValue ? Planner.DateKey(e.Due.Value) : null;
                if (stage.Text.Length == 0 || !stage.DueDate.HasValue || stage.DueDate.Value > main.Due.Value ||
                    (result.Count > 0 && stage.DueDate.Value < result.Last().DueDate.Value))
                {
                    if (stage.Text.Length > 0 && stage.DueDate > main.Due)
                    { UpdateConflict(); FocusEntry(e); return; }
                    string why = stage.Text.Length == 0 ? "缺少名称" : !stage.DueDate.HasValue ? "缺少截止日" : "早于上一阶段";
                    Error("第 " + (entries.IndexOf(e) + 1) + " 阶段" + why + "。");
                    FocusEntry(e); return;
                }
                result.Add(stage);
            }
            if (result.Count == 0) { Error("请至少添加一个阶段。"); FocusEntry(entries[0]); return; }
            string title = main.Text.Text.Trim();
            if (caption != null) title = caption.Compose(title, description.Text);
            else if (!String.IsNullOrWhiteSpace(description.Text)) title += "\n" + description.Text.Trim();
            try { commit(title, main.Due.Value, projectId, result); }
            catch (ArgumentException ex) { Error(ex.Message); }
        }
    }
}
