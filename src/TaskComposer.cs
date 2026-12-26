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
            public TextBlock Hint, ActionHint;
            public Button Date, Repeat, Add, Remove, ProjectButton;
            public Border Plate;
            public Grid Suggestion;
            public Button ProposedDate, Dismiss, Analyze, UseWritten;
            public Button TagButton;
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
        PlannerTask lastAdded;
        internal bool BlankInput { get { return rows.Count == 1 && IsEmpty(rows[0].Draft); } }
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
            draft.Track();
            DraftRow row = new DraftRow { Draft = draft };
            int index = rows.Count + 1;
            Grid grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 5; ++i) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid field = new Grid { Margin = new Thickness(2, 0, 2, 0) };
            row.Input = Ui.Input("新增任务 " + index, draft.Text, 14, "#344735");
            row.Input.VerticalContentAlignment = VerticalAlignment.Center;
            field.Children.Add(row.Input);
            row.Hint = Ui.Text(owner.Note.Drafts.Count == 1 ? "写任务或指令，回车确认" : "任务 " + index, 13, "#737D73");
            AutomationProperties.SetHelpText(row.Input, "可以直接写任务，也能输入「新建一个设计项目，明天交初稿」或「把交初稿改到周五」。");
            row.Hint.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Hint.IsHitTestVisible = false; field.Children.Add(row.Hint);
            row.Input.TextChanged += delegate(object sender, TextChangedEventArgs change)
            {
                bool wasEmpty = String.IsNullOrWhiteSpace(draft.Text);
                // Replacing all text (including paste) may never pass through an
                // empty draft. Date suppression and tags belong to the old text.
                if (!wasEmpty && change.Changes.Any(c => c.Offset == 0 && c.RemovedLength == draft.Text.Length))
                {
                    draft.NoAutoDate = false;
                    draft.Tags = null;
                }
                draft.Text = row.Input.Text;
                draft.Track();
                Cancel(row); row.Model = null;
                draft.SkipRecognition = draft.PreviewAttempted = false;
                if (String.IsNullOrWhiteSpace(draft.Text))
                {
                    draft.NoAutoDate = false; draft.Tags = null; draft.OverrideForProject = null;
                    if (!wasEmpty) { draft.ProjectId = null; draft.ProjectChosen = false; }
                }
                else if (draft.OverrideForProject != null)
                {
                    // The typed name can be a short form of the saved project
                    // name. Compare the resolved destination, not just the text.
                    var route = InputWorkflow.Read(draft, controller.Store, null);
                    if (route.RoutesTask ? !route.ProjectOverridden :
                        draft.Text.IndexOf(draft.OverrideForProject, StringComparison.OrdinalIgnoreCase) < 0)
                        draft.OverrideForProject = null;
                }
                if (!draft.ProjectChosen && wasEmpty != String.IsNullOrWhiteSpace(draft.Text))
                {
                    draft.ProjectId = wasEmpty ? Project.DefaultId(owner.Note.ProjectFilter) : null;
                }
                RefreshInsight(row); UpdateRow(row); controller.Changed();
            };
            row.Input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    if (e.IsRepeat) { e.Handled = true; return; }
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
                PickDraftProject(row);
            });
            row.Date = Ui.Button("", "设置截止日期 " + index, delegate { ChooseDate(row); });
            row.Repeat = Ui.Button("", "设置重复 " + index, delegate
            {
                var flow = Workflow(row);
                string current = draft.Repeat ?? flow.Rule;
                DateTime anchor;
                if (!Planner.TryDate(draft.ScheduleFrom ?? draft.DueOn ?? flow.RuleFrom, ReferenceDay, out anchor)) anchor = ReferenceDay;
                owner.PickRepeat(current, draft.DueOn != null, delegate(string rule)
                {
                    if (rule == current) return;
                    Cancel(row); row.Model = null;
                    if (rule != null)
                    {
                        draft.ScheduleFrom = draft.ScheduleFrom ?? draft.DueOn ?? flow.RuleFrom;
                        draft.DueOn = null;
                    }
                    else draft.ScheduleFrom = null;
                    draft.NoAutoDate = rule == null && flow.Rule != null;
                    draft.Repeat = rule;
                    ApplyAppearance(); controller.Changed();
                }, row.Repeat, anchor: anchor);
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
            // The date and project preview may appear after WPF scrolled just the caret into view.
            row.Plate.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if (e.HeightChanged && row.Input.IsKeyboardFocused && e.NewSize.Height > e.PreviousSize.Height)
                    RevealDraft(row);
            };
            row.Input.GotKeyboardFocus += delegate { RevealDraft(row); };
            drafts.Children.Add(row.Plate); rows.Add(row);
        }

        internal static string[] SplitLines(string paste)
        { return paste.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).Where(line => line.Length > 0).ToArray(); }

        string EffectiveProject(TaskDraft draft)
        {
            return draft.ProjectChosen || draft.ProjectId != null || !String.IsNullOrWhiteSpace(draft.Text)
                ? draft.ProjectId : Project.DefaultId(owner.Note.ProjectFilter);
        }
        void ShowProject(DraftRow row, InputWorkflow flow)
        {
            var p = Palette.Get(owner.Note.Theme);
            bool routed = flow.Error == null && (flow.RoutesTask || (flow.Intent != null && flow.Intent.Action == "project"));
            var project = routed ? flow.Destination : Project.Find(controller.Store, EffectiveProject(row.Draft));
            string name = project == null ? "未分类" : project.Name;
            row.ProjectButton.Content = Ui.ProjectLabel(project, p, 63, row.Draft.ProjectChosen ||
                (owner.Note.ProjectFilter != null && project == null) ? "未分类" : "项目 ▾", false);
            row.ProjectButton.IsEnabled = !routed || flow.RoutesTask;
            ToolTipService.SetShowOnDisabled(row.ProjectButton, true);
            row.ProjectButton.ToolTip = !row.ProjectButton.IsEnabled ? flow.Caption + " · 回车确认" :
                routed && flow.CreatesProject ? "确认后新建「" + name + "」并添加任务 · 点击更改归属" :
                "当前归属 · " + name + " · 点击更改项目";
            AutomationProperties.SetHelpText(row.ProjectButton, row.ProjectButton.ToolTip.ToString());
        }
        public void UpdateProjects()
        {
            RefreshRoutes();
        }
        void UpdateRow(DraftRow row)
        {
            Palette p = Palette.Get(owner.Note.Theme);
            row.Hint.Visibility = row.Draft.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            row.Input.ToolTip = row.Draft.Text.Length == 0 && !row.Input.IsKeyboardFocused ?
                "试试「新建一个设计项目，明天交初稿」\n接着说「把刚才那条改到下周五」" : null;
            ToolTipService.SetPlacement(row.Input, System.Windows.Controls.Primitives.PlacementMode.Top);
            row.Add.IsEnabled = !String.IsNullOrWhiteSpace(row.Draft.Text) && (rows.Count != 1 || row.Pending == null);
            bool removable = owner.Note.Drafts.Count > 1 && !row.Add.IsEnabled;
            row.Add.Visibility = removable ? Visibility.Collapsed : Visibility.Visible;
            row.Remove.Visibility = removable ? Visibility.Visible : Visibility.Collapsed;
            row.Remove.ToolTip = IsEmpty(row.Draft) ? "移除此空行" : "移除此空行及本行设置";
            row.Plate.BorderBrush = Ui.Brush(row.Plate.IsKeyboardFocusWithin ? (p.Key == "slate" ? "#80807E" : p.Accent) : (p.Key == "slate" ? "#D5D5D1" : p.Line));
            collapse.Visibility = owner.Note.Drafts.Any(IsEmpty) ? Visibility.Visible : Visibility.Collapsed;
            int count = owner.Note.Drafts.Count(d => !String.IsNullOrWhiteSpace(d.Text));
            saveAll.IsEnabled = count > 0;
            saveAll.Content = count == 0 ? "全部添加" : "添加 " + count + " 条";
        }
        public void ApplyAppearance()
        {
            Palette p = Palette.Get(owner.Note.Theme);
            ((TextBlock)actions.Children[0]).Foreground = Ui.Brush(p.Muted);
            saveAll.Foreground = Ui.Brush(p.Paper); saveAll.Background = Ui.Brush(p.Accent); collapse.Foreground = Ui.Brush(p.Muted);
            foreach (DraftRow row in rows)
            {
                row.Plate.Background = Ui.Brush(p.Key == "dark" ? "#272729" : "#FFFFFF");
                row.Input.Foreground = Ui.Brush(p.Ink); row.Input.FontFamily = new FontFamily(owner.Note.Font + ", Microsoft YaHei UI");
                row.Input.FontSize = Math.Max(13, Math.Min(18, owner.Note.FontSize - 1));
                row.Hint.Foreground = Ui.Brush(p.Muted);
                row.Date.Foreground = row.Repeat.Foreground = Ui.Brush(p.Muted);
                row.Add.Background = Ui.Brush(p.Accent); row.Add.Content = Ui.Icon("plus", p.Paper);
                row.Remove.Content = Ui.Glyph("close", p.Muted, 15);
                UpdateRow(row);
            }
            RefreshRoutes();
        }

        void RevealDraft(DraftRow row)
        {
            if (rows.Count < 2) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(delegate
            {
                if (row.Input.IsKeyboardFocused && row.Plate.IsVisible && row.Plate.ActualHeight <= scroll.ViewportHeight)
                    row.Plate.BringIntoView();
            }));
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
                item.Hint.Text = rows.Count == 1 ? "写任务或指令，回车确认" : "任务 " + n;
                item.Add.ToolTip = rows.Count == 1 ? "添加任务 · Enter" : "只添加这一条";
                AutomationProperties.SetName(item.Input, "新增任务 " + n);
                AutomationProperties.SetName(item.ProjectButton, "设置项目 " + n);
                AutomationProperties.SetName(item.Date, "设置截止日期 " + n);
                AutomationProperties.SetName(item.Repeat, "设置重复 " + n);
                AutomationProperties.SetName(item.Add, "添加任务 " + n);
                AutomationProperties.SetName(item.Remove, "移除空行 " + n);
                AutomationProperties.SetName(item.ProposedDate, "调整识别日期 " + n);
                AutomationProperties.SetName(item.TagButton, "编辑草稿标签 " + n);
                AutomationProperties.SetName(item.UseWritten, "按文字选择项目 " + n);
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

        SubmittedTask Snapshot(DraftRow row, DateTime reference, InputWorkflow flow)
        {
            // Never retain an input control or the mutable draft used for the next task.
            var d = row.Draft;
            var input = flow.Source(d);
            bool sameDay = row.ReferenceDay == reference;
            var preview = sameDay ? row.Model : null;
            return new SubmittedTask {
                Source = input, ReferenceDay = reference, Request = sameDay ? row.Pending : null,
                Prepared = TaskRecognition.Prepare(input, reference, preview),
                Automatic = !flow.UnsupportedRepeat && d.Tags == null && preview == null && !d.PreviewAttempted && !input.SkipRecognition &&
                    input.Repeat == null && input.Text.Length <= 3000
            };
        }

        void Submit(IList<DraftRow> selected, bool all)
        {
            var reference = ReferenceDay;
            var inputs = new List<SubmittedTask>();
            var projects = new List<Project>();
            List<PlannerTask> added;
            var routes = Routes();
            try
            {
                foreach (var row in selected)
                {
                    var flow = routes[row];
                    if (selected.Count == 1 && StartCommand(row, flow)) return;
                    if (flow.Error != null) throw new ArgumentException(flow.Error);
                    if (!flow.AddsTask) throw new ArgumentException("请用这一行右侧的按钮单独执行指令");
                    if (flow.UnsupportedRepeat && rows.Count > 1)
                        throw new ArgumentException("第 " + (rows.IndexOf(row) + 1) + " 行暂不支持这种周期，请手选重复方式或拆成多条");
                    if (selected.Count > 1 && flow.Rule == null && row.Draft.Repeat == null && flow.Intent == null && !row.Draft.SkipRecognition &&
                        InputWorkflow.MayNeedModel(row.Draft.Text) && AskForIntent(row)) return;
                    if (flow.Proposed != null && !projects.Contains(flow.Proposed)) projects.Add(flow.Proposed);
                    if (flow.Project != null && !controller.Store.Projects.Contains(flow.Project) &&
                        !selected.Any(r => routes[r].Proposed == flow.Project))
                        throw new ArgumentException("「" + flow.Project.Name + "」尚未创建，请一起添加或先提交建项目的那一行");
                    var item = Snapshot(row, reference, flow);
                    if (rows.Count == 1 && ReviewBeforeSubmit(row, flow, item)) return;
                    inputs.Add(item);
                }
                added = controller.Tasks.Add(inputs.Select(i => i.Prepared), owner.SelectedDay, owner.Note.Id, projects);
            }
            catch (ArgumentException e) { owner.Notice(e.Message); return; }
            FinishSubmission(selected, all, inputs, projects, added);
        }

        void FinishSubmission(IList<DraftRow> selected, bool all, List<SubmittedTask> inputs, List<Project> projects, List<PlannerTask> added)
        {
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
                row.Draft.DueOn = null; row.Draft.Repeat = null; row.Draft.ScheduleFrom = null; row.Draft.Tags = null;
                row.Draft.NoAutoDate = row.Draft.SkipRecognition = row.Draft.PreviewAttempted = false;
                row.Draft.ProjectId = null; row.Draft.ProjectChosen = false; row.Draft.OverrideForProject = null;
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
            lastAdded = added.Count == 1 ? added[0] : null;
            owner.AfterAdd(added, projects, inputs.Any(i => i.Source.ProjectChosen));
            controller.AfterSubmission(added, inputs);
        }
    }
}
