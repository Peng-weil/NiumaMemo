using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LightNote
{
    // Drafts live on the note. Switching views or refreshing the task board never commits them.
    public sealed partial class TaskComposer : Grid
    {
        sealed class DraftRow
        {
            public TaskDraft Draft;
            public TextBox Input;
            public TextBlock Hint;
            public Button Date, Repeat, Add, Remove, ProjectButton;
            public Border Plate;
            public Grid Suggestion;
            public Button ProposedDate, Dismiss, Analyze;
            public Border Milestone;
            public TaskInsight Model, Preview;
            public DateTime ReferenceDay;
            public RecognitionRequest Pending;
        }

        readonly Controller controller;
        readonly NoteWindow owner;
        readonly List<DraftRow> rows = new List<DraftRow>();
        readonly StackPanel drafts = new StackPanel();
        readonly Button saveAll, collapse;
        readonly StackPanel actions;
        readonly ScrollViewer scroll;
        bool examplesAvailable;
        internal bool CanFillExample
        {
            get { return rows.Count == 1 && owner.Note.Drafts.Count == 1 &&
                rows[0].Input.Text.Length == 0 && IsEmpty(rows[0].Draft); }
        }
        internal void FillExample(string text)
        {
            if (!CanFillExample) return;
            // Follow the same preview and undo path as typing. Only Enter or + submits.
            var input = rows[0].Input;
            input.Focus();
            input.SelectedText = text;
            // Keep the date phrase when the user types their own task over the example.
            var preview = rows[0].Preview;
            string title = preview == null ? text : preview.Title;
            if (!String.IsNullOrEmpty(title) && text.EndsWith(title, StringComparison.Ordinal))
                input.Select(text.Length - title.Length, title.Length);
            else input.SelectAll();
        }
        public TaskComposer(Controller controller, NoteWindow owner)
        {
            this.controller = controller; this.owner = owner;
            Margin = new Thickness(11, 2, 11, 3);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            scroll = new ScrollViewer { Content = drafts, MaxHeight = 116, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Children.Add(scroll);
            actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            collapse = Ui.Button("收起空行", "保留输入和日期，移除空白行", TrimEmpty);
            collapse.ToolTip = "仅收起未设日期、项目或重复的空行 · Esc";
            var instruction = Ui.Text("回车换行", 11, "#667287");
            instruction.Margin = new Thickness(0, 0, 12, 0); actions.Children.Add(instruction);
            saveAll = Ui.Button("全部添加", "添加全部草稿任务", CommitAll);
            saveAll.ToolTip = "添加所有非空任务 · Ctrl+Enter";
            foreach (Button b in new[] { collapse, saveAll })
            {
                b.FontSize = 12; b.MinHeight = 24; b.Padding = new Thickness(8, 1, 8, 1);
                actions.Children.Add(b);
            }
            Grid.SetRow(actions, 1); Children.Add(actions);
            IsVisibleChanged += delegate { if (!IsVisible) CancelAll(); };
            Rebuild();
        }

        void Rebuild()
        {
            var analyzed = rows.Where(r => r.Model != null && r.ReferenceDay == ReferenceDay &&
                r.Input.Text == r.Draft.Text).ToDictionary(r => r.Draft, r => r.Model);
            CancelAll(); drafts.Children.Clear(); rows.Clear();
            if (owner.Note.Drafts.Count == 0) owner.Note.Drafts.Add(new TaskDraft());
            foreach (TaskDraft draft in owner.Note.Drafts)
            {
                AddField(draft);
                TaskInsight kept;
                if (analyzed.TryGetValue(draft, out kept))
                {
                    rows.Last().Model = kept; rows.Last().ReferenceDay = ReferenceDay;
                }
            }
            owner.DraftCountChanged();
            actions.Visibility = rows.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            ApplyAppearance();
        }

        void AddField(TaskDraft draft)
        {
            DraftRow row = new DraftRow { Draft = draft };
            int index = rows.Count + 1;
            Grid grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 5; ++i) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid field = new Grid { Margin = new Thickness(2, 0, 2, 0) };
            row.Input = Ui.Input("新增任务 " + index, draft.Text, 14, "#344735");
            row.Input.VerticalContentAlignment = VerticalAlignment.Center;
            field.Children.Add(row.Input);
            row.Hint = Ui.Text(owner.Note.Drafts.Count == 1 ? "写下任务，回车添加" : "任务 " + index, 13, "#737D73");
            row.Hint.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Hint.IsHitTestVisible = false; field.Children.Add(row.Hint);
            row.Input.TextChanged += delegate
            {
                bool wasEmpty = String.IsNullOrWhiteSpace(draft.Text);
                draft.Text = row.Input.Text;
                Cancel(row); row.Model = null;
                draft.SkipRecognition = draft.PreviewAttempted = false;
                if (String.IsNullOrWhiteSpace(draft.Text)) draft.NoAutoDate = false;
                if (!draft.ProjectChosen && wasEmpty != String.IsNullOrWhiteSpace(draft.Text))
                {
                    draft.ProjectId = wasEmpty ? Project.DefaultId(owner.Note.ProjectFilter) : null;
                    ShowProject(row);
                }
                RefreshInsight(row); UpdateRow(row); controller.Changed();
            };
            row.Input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    if (rows.Count == 1) Commit(row);
                    else if (rows.IndexOf(row) < rows.Count - 1) FocusRow(rows.IndexOf(row) + 1);
                    else if (!String.IsNullOrWhiteSpace(row.Input.Text)) ExpandBatch();
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Shift) { ExpandBatch(); e.Handled = true; }
                else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { CommitAll(); e.Handled = true; }
                else if (e.Key == Key.Escape && rows.Count > 1) { TrimEmpty(); e.Handled = true; }
            };
            DataObject.AddPastingHandler(row.Input, delegate(object sender, DataObjectPastingEventArgs e)
            {
                if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText)) return;
                string paste = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if (String.IsNullOrEmpty(paste)) return;
                string[] lines = SplitLines(paste);
                if (lines.Length == 0) return;
                if (lines.Length == 1 && paste.IndexOfAny(new[] { '\r', '\n' }) < 0) return;
                e.CancelCommand();
                int at = rows.IndexOf(row);
                // Count only reusable slots before changing the input or its selection.
                int spare = 0;
                while (spare < lines.Length - 1 && at + 1 + spare < owner.Note.Drafts.Count &&
                    IsEmpty(owner.Note.Drafts[at + 1 + spare])) ++spare;
                if (lines.Length > 100 || rows.Count + lines.Length - 1 - spare > 100) { owner.Notice("一次最多粘贴 100 条任务"); return; }
                row.Input.SelectedText = lines[0];
                if (lines.Length > 1)
                {
                    owner.Note.Drafts.RemoveRange(at + 1, spare);
                    owner.Note.Drafts.InsertRange(at + 1, lines.Skip(1).Select(text => new TaskDraft { Text = text, ProjectId = draft.ProjectId, ProjectChosen = draft.ProjectChosen }));
                    Rebuild(); controller.Changed(); FocusRow(at + lines.Length - 1);
                }
            });
            grid.Children.Add(field);
            row.ProjectButton = Ui.Button("", "设置项目 " + index, delegate
            {
                owner.PickProject(EffectiveProject(draft), false, delegate(string id)
                {
                    draft.ProjectId = id;
                    draft.ProjectChosen = true;
                    ShowProject(row); UpdateRow(row); controller.Changed();
                }, row.Input);
            });
            row.Date = Ui.Button("", "设置截止日期 " + index, delegate { ChooseDate(row); });
            row.Repeat = Ui.Button("", "设置重复 " + index, delegate
            {
                owner.PickRepeat(draft.Repeat, draft.DueOn != null, delegate(string rule)
                {
                    Cancel(row); row.Model = null;
                    draft.Repeat = rule;
                    if (rule != null) draft.DueOn = null;
                    ApplyAppearance(); controller.Changed();
                }, row.Input);
            });
            foreach (Button b in new[] { row.ProjectButton, row.Date, row.Repeat })
            {
                b.FontSize = 11.5; b.MinHeight = 24; b.Padding = new Thickness(4, 1, 4, 1); b.VerticalAlignment = VerticalAlignment.Center;
            }
            Grid.SetColumn(row.ProjectButton, 1); grid.Children.Add(row.ProjectButton);
            Grid.SetColumn(row.Date, 2); grid.Children.Add(row.Date);
            Grid.SetColumn(row.Repeat, 3); grid.Children.Add(row.Repeat);
            row.Add = Ui.IconButton("plus", "添加任务 " + index, "#FFFFFF", delegate { Commit(row); });
            row.Add.Margin = new Thickness(3, 0, 0, 0);
            row.Add.Width = row.Add.MinHeight = row.Add.Height = 24; row.Add.Padding = new Thickness(3);
            row.Add.ToolTip = owner.Note.Drafts.Count > 1 ? "只添加这一条" : "添加任务 · Enter";
            Grid.SetColumn(row.Add, 5); grid.Children.Add(row.Add);
            // Share the final slot. A separate button prevents a late click on
            // a disabled plus from discarding a newly entered task.
            row.Remove = Ui.IconButton("close", "移除空行 " + index, "#667287", delegate { RemoveBlank(row); });
            row.Remove.Margin = row.Add.Margin; row.Remove.Padding = row.Add.Padding;
            row.Remove.Width = row.Remove.Height = row.Remove.MinHeight = 24;
            Grid.SetColumn(row.Remove, 5); grid.Children.Add(row.Remove);
            StackPanel rowContent = new StackPanel();
            rowContent.Children.Add(grid); rowContent.Children.Add(CreateSuggestion(row, index));
            Grid.SetColumn(row.Analyze, 4); grid.Children.Add(row.Analyze);
            row.Plate = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 4, 4), MinHeight = 34, Margin = new Thickness(0, 0, 0, 3), Child = rowContent };
            row.Plate.IsKeyboardFocusWithinChanged += delegate { UpdateRow(row); };
            drafts.Children.Add(row.Plate); rows.Add(row);
        }

        internal static string[] SplitLines(string paste)
        { return paste.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).Where(line => line.Length > 0).ToArray(); }

        string EffectiveProject(TaskDraft draft)
        {
            return draft.ProjectChosen || draft.ProjectId != null || !String.IsNullOrWhiteSpace(draft.Text)
                ? draft.ProjectId : Project.DefaultId(owner.Note.ProjectFilter);
        }
        void ShowProject(DraftRow row)
        {
            var p = Palette.Get(owner.Note.Theme);
            var project = Project.Find(controller.Store, EffectiveProject(row.Draft));
            string name = project == null ? "未分类" : project.Name;
            row.ProjectButton.Content = Ui.ProjectLabel(project, p, 63, row.Draft.ProjectChosen || (owner.Note.ProjectFilter != null && project == null) ? "未分类" : "项目 ▾", false);
            row.ProjectButton.ToolTip = controller.Store.Projects.Count == 0 ?
                "新建项目 · Ctrl+P 管理项目" : "更改本条任务的项目 · 当前" + name;
        }
        public void UpdateProjects()
        {
            foreach (var row in rows) ShowProject(row);
        }
        void UpdateRow(DraftRow row)
        {
            Palette p = Palette.Get(owner.Note.Theme);
            row.Hint.Visibility = row.Draft.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            row.Add.IsEnabled = !String.IsNullOrWhiteSpace(row.Draft.Text);
            bool removable = owner.Note.Drafts.Count > 1 && !row.Add.IsEnabled;
            row.Add.Visibility = removable ? Visibility.Collapsed : Visibility.Visible;
            row.Remove.Visibility = removable ? Visibility.Visible : Visibility.Collapsed;
            row.Remove.ToolTip = IsEmpty(row.Draft) ? "移除此空行" : "移除此空行及本行设置";
            row.Plate.BorderBrush = Ui.Brush(row.Plate.IsKeyboardFocusWithin ? (p.Key == "slate" ? "#80807E" : p.Accent) : (p.Key == "slate" ? "#D5D5D1" : p.Line));
            collapse.Visibility = owner.Note.Drafts.Any(IsEmpty) ? Visibility.Visible : Visibility.Collapsed;
            int count = owner.Note.Drafts.Count(d => !String.IsNullOrWhiteSpace(d.Text));
            saveAll.IsEnabled = count > 0;
            saveAll.Content = count == 0 ? "全部添加" : "添加 " + count + " 条";
            if (examplesAvailable != CanFillExample)
            {
                examplesAvailable = CanFillExample;
                owner.RefreshTaskGuide();
            }
        }
        public void ApplyAppearance()
        {
            Palette p = Palette.Get(owner.Note.Theme);
            ((TextBlock)actions.Children[0]).Foreground = Ui.Brush(p.Muted);
            saveAll.Foreground = Ui.Brush(p.Paper); saveAll.Background = Ui.Brush(p.Accent); collapse.Foreground = Ui.Brush(p.Muted);
            foreach (DraftRow row in rows)
            {
                ShowProject(row);
                row.Plate.Background = Ui.Brush(p.Key == "dark" ? "#272729" : "#FFFFFF");
                row.Input.Foreground = Ui.Brush(p.Ink); row.Input.FontFamily = new FontFamily(owner.Note.Font + ", Microsoft YaHei UI");
                row.Input.FontSize = Math.Max(13, Math.Min(18, owner.Note.FontSize - 1));
                row.Hint.Foreground = Ui.Brush(p.Muted);
                row.Date.Foreground = row.Repeat.Foreground = Ui.Brush(p.Muted);
                row.Add.Background = Ui.Brush(p.Accent); row.Add.Content = Ui.Icon("plus", p.Paper);
                row.Remove.Content = Ui.Glyph("close", p.Muted, 15);
                DateTime date; bool hasDate = Planner.TryDate(row.Draft.DueOn, owner.SelectedDay, out date);
                row.Date.Content = hasDate ? (object)WorkDates.Caption(date, owner.SelectedDay) : Ui.Glyph("calendar", p.Muted, 15);
                row.Date.ToolTip = hasDate ? "截止 " + Planner.DateKey(date) : "设置截止日期";
                row.Repeat.Content = row.Draft.Repeat == null ? (object)Ui.Glyph("repeat", p.Muted, 15) : WorkDates.RuleLabel(row.Draft.Repeat);
                row.Repeat.ToolTip = row.Draft.Repeat == null ? "按天或工作日重复" : "修改重复方式";
                row.Repeat.Visibility = hasDate ? Visibility.Collapsed : Visibility.Visible;
                row.Date.Visibility = row.Draft.Repeat == null ? Visibility.Visible : Visibility.Collapsed;
                RefreshInsight(row); UpdateRow(row);
            }
        }

        public void FocusFirst() { FocusRow(0); }
        internal void FocusRow(int index)
        {
            if (index < 0 || index >= rows.Count) return;
            TextBox input = rows[index].Input;
            input.Focus(); input.CaretIndex = input.Text.Length; input.BringIntoView();
        }
        public void ExpandBatch()
        {
            if (owner.Note.Drafts.Count >= 100) { owner.Notice("最多可以同时录入 100 条"); return; }
            int first = rows.Count == 1 && String.IsNullOrWhiteSpace(rows[0].Draft.Text) ? 0 : rows.Count;
            owner.Note.Drafts.Add(new TaskDraft());
            Rebuild(); controller.Changed(); FocusRow(first);
        }
        internal bool FromSelection(string selection)
        {
            if (!PrependDrafts(owner.Note.Drafts, selection, Project.DefaultId(owner.Note.ProjectFilter))) return false;
            Rebuild(); controller.Changed(); return true;
        }

        internal static bool PrependDrafts(List<TaskDraft> drafts, string selection, string projectId = null)
        {
            string[] lines = SplitLines(selection);
            if (lines.Length == 0 || lines.Length + drafts.Count(d => !IsEmpty(d)) > 100) return false;
            drafts.RemoveAll(IsEmpty);
            drafts.InsertRange(0, lines.Select(text => new TaskDraft { Text = text, ProjectId = projectId }));
            return true;
        }
        static bool IsEmpty(TaskDraft draft)
        {
            // Explicitly choosing "未分类" is a meaningful override of the current project.
            return String.IsNullOrWhiteSpace(draft.Text) && draft.DueOn == null && draft.Repeat == null &&
                draft.ProjectId == null && !draft.ProjectChosen;
        }
        void RemoveBlank(DraftRow row)
        {
            int index = rows.IndexOf(row);
            if (index < 0 || rows.Count <= 1 || !String.IsNullOrWhiteSpace(row.Input.Text) ||
                !String.IsNullOrWhiteSpace(row.Draft.Text) || !owner.Note.Drafts.Remove(row.Draft)) return;
            // Keep unrelated controls alive, including their undo history and any AI request.
            Cancel(row);
            drafts.Children.Remove(row.Plate);
            rows.RemoveAt(index);
            for (int i = 0; i < rows.Count; i++)
            {
                DraftRow item = rows[i];
                int n = i + 1;
                item.Hint.Text = rows.Count == 1 ? "写下任务，回车添加" : "任务 " + n;
                item.Add.ToolTip = rows.Count == 1 ? "添加任务 · Enter" : "只添加这一条";
                AutomationProperties.SetName(item.Input, "新增任务 " + n);
                AutomationProperties.SetName(item.ProjectButton, "设置项目 " + n);
                AutomationProperties.SetName(item.Date, "设置截止日期 " + n);
                AutomationProperties.SetName(item.Repeat, "设置重复 " + n);
                AutomationProperties.SetName(item.Add, "添加任务 " + n);
                AutomationProperties.SetName(item.Remove, "移除空行 " + n);
                AutomationProperties.SetName(item.ProposedDate, "调整识别日期 " + n);
                AutomationProperties.SetName(item.Analyze, "AI 识别 " + n);
                AutomationProperties.SetName(item.Dismiss, "保留原文 " + n);
                UpdateRow(item);
            }
            actions.Visibility = rows.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            owner.DraftCountChanged(); controller.Changed();
            FocusRow(Math.Min(index, rows.Count - 1));
        }
        void TrimEmpty()
        {
            if (owner.Note.Drafts.RemoveAll(IsEmpty) == 0) return;
            Rebuild(); controller.Changed(); FocusFirst();
        }
        void Commit(DraftRow row)
        {
            if (String.IsNullOrWhiteSpace(row.Draft.Text)) { row.Input.Focus(); return; }
            Submit(new[] { row }, false);
        }
        void CommitAll()
        {
            var selected = rows.Where(r => !String.IsNullOrWhiteSpace(r.Draft.Text)).ToList();
            if (selected.Count == 0) { FocusFirst(); return; }
            Submit(selected, true);
        }

        SubmittedTask Snapshot(DraftRow row, DateTime reference)
        {
            // Never retain an input control or the mutable draft used for the next task.
            var d = row.Draft;
            var input = new TaskDraft { Text = d.Text, DueOn = d.DueOn, NoAutoDate = d.NoAutoDate,
                SkipRecognition = d.SkipRecognition, ProjectId = d.ProjectId, ProjectChosen = d.ProjectChosen, Repeat = d.Repeat };
            bool sameDay = row.ReferenceDay == reference;
            var preview = sameDay ? row.Model : null;
            return new SubmittedTask {
                Source = input, ReferenceDay = reference, Request = sameDay ? row.Pending : null,
                Prepared = TaskRecognition.Prepare(input, reference, preview),
                Automatic = preview == null && !d.PreviewAttempted && !input.SkipRecognition &&
                    input.Repeat == null && input.Text.Length <= 3000
            };
        }

        void Submit(IList<DraftRow> selected, bool all)
        {
            var reference = ReferenceDay;
            bool firstTask = owner.FirstTask;
            var inputs = selected.Select(row => Snapshot(row, reference)).ToList();
            var added = controller.Tasks.Add(inputs.Select(i => i.Prepared), owner.SelectedDay, owner.Note.Id);
            for (int i = 0; i < selected.Count; i++)
            {
                if (inputs[i].Request == null) continue;
                inputs[i].Request.Transferred = true;
                selected[i].Pending = null;
            }
            if (!all && rows.Count == 1)
            {
                DraftRow row = selected[0];
                Cancel(row); row.Model = null;
                row.Draft.DueOn = null; row.Draft.Repeat = null;
                row.Draft.NoAutoDate = row.Draft.SkipRecognition = row.Draft.PreviewAttempted = false;
                row.Draft.ProjectId = null; row.Draft.ProjectChosen = false;
                row.Input.Clear(); row.Input.IsUndoEnabled = false; row.Input.IsUndoEnabled = true;
                ApplyAppearance(); controller.Changed(); row.Input.Focus();
            }
            else
            {
                int index = all ? 0 : rows.IndexOf(selected[0]);
                if (all) owner.Note.Drafts.RemoveAll(d => !String.IsNullOrWhiteSpace(d.Text) || IsEmpty(d));
                else owner.Note.Drafts.RemoveAt(index);
                Rebuild(); controller.Changed(); FocusRow(Math.Min(index, rows.Count - 1));
            }
            controller.AfterSubmission(added, inputs);
            owner.AfterAdd(added, firstTask);
        }
    }
}
