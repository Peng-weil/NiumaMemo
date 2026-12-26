using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LightNote
{
    public sealed class PlannerBoard : Grid
    {
        sealed class Section
        {
            public readonly StackPanel Panel = new StackPanel();
            public readonly StackPanel Body = new StackPanel();
            public readonly TextBlock Heading, Count;
            readonly Button toggle;
            readonly Border indicator, rule;
            readonly Border projectDot = new Border { Margin = new Thickness(1.5, 0, 7.5, 0), Visibility = Visibility.Collapsed };
            readonly bool completed;
            Palette colors;

            public Section(string name, string tip, bool completed)
            {
                this.completed = completed;
                var line = new DockPanel();
                rule = new Border { Height = 1, Margin = new Thickness(10, 1, 3, 0), VerticalAlignment = VerticalAlignment.Center };
                indicator = new Border { Width = 20, Margin = new Thickness(0, 0, 2, 0) };
                Heading = Ui.Text(name, 12, "#515C72"); Heading.FontWeight = FontWeights.SemiBold;
                Count = Ui.Text("", 12, "#657189"); Count.FontFamily = Ui.Figures; Count.Margin = new Thickness(7, 0, 0, 0);
                line.Children.Add(indicator); line.Children.Add(projectDot); line.Children.Add(Heading); line.Children.Add(Count); line.Children.Add(rule);
                toggle = Ui.Button("", "展开或收起" + name, delegate { SetOpen(Body.Visibility != Visibility.Visible); });
                toggle.ToolTip = tip; toggle.Content = line; toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                toggle.MinHeight = 24; toggle.Padding = new Thickness(0); toggle.Margin = new Thickness(0, 3, 0, 0);
                Panel.Children.Add(toggle); Panel.Children.Add(Body);
                SetOpen(!completed);
            }
            public void SetProject(Project project, Palette p)
            {
                string name = project == null ? Ui.UnclassifiedName : project.Name;
                Heading.Text = name;
                Heading.MaxWidth = 188; Heading.TextTrimming = TextTrimming.CharacterEllipsis;
                projectDot.Visibility = Visibility.Visible;
                projectDot.Child = project == null ? Ui.UnclassifiedDot(p) : Ui.ProjectDot(project.Color, p);
                AutomationProperties.SetName(toggle, "展开或收起项目 " + name);
                toggle.ToolTip = name + "\n项目内依次显示今日待办、近期截止、长期任务";
            }
            public void SetOpen(bool open)
            {
                Body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (colors != null) indicator.Child = Ui.Glyph(open ? "down" : "right", colors.Muted, 13);
            }
            public void Style(int count, Palette p)
            {
                colors = p;
                Panel.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
                Heading.Foreground = Ui.Brush(completed ? p.Muted : p.Ink);
                Count.Foreground = Ui.Brush(p.Muted); Count.Text = count.ToString();
                rule.Background = Ui.Brush(p.Line); toggle.Background = Brushes.Transparent;
                SetOpen(Body.Visibility == Visibility.Visible);
            }
        }

        public int PendingCount { get; private set; }
        public int LateCount { get; private set; }
        public bool HasTasks { get { return PendingCount > 0; } }
        public bool HasDue { get { return firstDue != null; } }
        PlannerTask firstDue;
        TaskRowView located;
        readonly DispatcherTimer jumpTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
        string displayedFilter;
        internal bool ShowingJump { get { return located != null; } }
        internal string EarliestLabel
        {
            get
            {
                if (firstDue == null) return "";
                var due = firstDue.ActionDate.Value;
                return "最早 " + due.ToString(firstDue.MonthOnly ? "M月" : "M.d", System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        internal string JumpTip
        {
            get
            {
                if (firstDue == null) return null;
                var next = firstDue.NextStage;
                if (next != null && next.DueDate == firstDue.ActionDate)
                    return "定位最早截止的阶段\n" + next.DueOn + "  " + next.Text + "\n" + firstDue.Text;
                return "定位最早截止的任务\n" + Planner.DueLabel(firstDue, displayedDay) + "  " + firstDue.Text;
            }
        }
        public void JumpToDue()
        {
            TaskRowView row;
            if (firstDue == null || !rows.TryGetValue(firstDue.Id, out row) || row.Group == WorkGroup.Finished) return;
            containers[row.Task.Id].SetOpen(true);
            if (located != null && located != row) located.ShowLocation(false);
            located = row;
            row.ShowLocation(true);
            jumpTimer.Stop(); jumpTimer.Start();
            owner.RefreshTaskStatus();

            // Resolve the newly opened group's position before scrolling. Never focus or
            // select the row: the composer and a pending undo must keep their state.
            scroll.UpdateLayout();
            // A fully expanded plan can be taller than the viewport. In that
            // case reveal the active step, even if many earlier ones are done.
            var targetRow = row.ActualHeight <= scroll.ViewportHeight ? row : row.ActionAnchor;
            double top = targetRow.TranslatePoint(new Point(), (UIElement)scroll.Content).Y;
            double room = Math.Max(0, scroll.ViewportHeight - targetRow.ActualHeight);
            if (top < scroll.VerticalOffset || top > scroll.VerticalOffset + room)
            {
                scroll.ScrollToVerticalOffset(Math.Max(0, top - room / 3));
                scroll.UpdateLayout();
            }
        }
        void ClearJump()
        {
            if (located == null) return;
            jumpTimer.Stop();
            located.ShowLocation(false);
            located = null;
            owner.RefreshTaskStatus();
        }

        readonly Controller controller;
        readonly NoteWindow owner;
        readonly ScrollViewer scroll;
        readonly TextBlock empty;
        readonly StackPanel emptyState;
        readonly Border mark;
        readonly Dictionary<string, TaskRowView> rows = new Dictionary<string, TaskRowView>();
        readonly Dictionary<WorkGroup, Section> sections = new Dictionary<WorkGroup, Section>();
        readonly StackPanel projectList = new StackPanel();
        readonly Dictionary<string, Section> projectSections = new Dictionary<string, Section>();
        readonly Dictionary<string, Section> containers = new Dictionary<string, Section>();
        bool grouped;
        DateTime displayedDay;
        TaskRowView target;
        bool after;

        public PlannerBoard(Controller controller, NoteWindow owner)
        {
            this.controller = controller; this.owner = owner;
            jumpTimer.Tick += delegate { ClearJump(); };
            IsVisibleChanged += delegate { if (!IsVisible) ClearJump(); };
            Margin = new Thickness(10, 0, 4, 3);
            StackPanel content = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            scroll = new ScrollViewer { Content = content, FocusVisualStyle = null,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Children.Add(scroll);
            empty = Ui.Text("", 12, "#788579"); empty.HorizontalAlignment = HorizontalAlignment.Center;
            emptyState = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(0, 0, 6, 9) };
            mark = new Border { Margin = new Thickness(0, 0, 0, 1), Opacity = 0.29 };
            emptyState.Children.Add(mark); emptyState.Children.Add(empty); Children.Add(emptyState);
            sections.Add(WorkGroup.Daily, new Section("今日待办", "未设置截止日期的任务会自动顺延，重复任务按日勾选", false));
            sections.Add(WorkGroup.Soon, new Section("近期截止", "任务或当前阶段已逾期，或在 7 天内截止", false));
            sections.Add(WorkGroup.Later, new Section("长期任务", "任务或当前阶段在 7 天以后截止，到期前自动移入近期", false));
            sections.Add(WorkGroup.Finished, new Section("已完成", "这一天完成的任务", true));
            content.Children.Add(projectList);
            foreach (var g in new[] { WorkGroup.Daily, WorkGroup.Soon, WorkGroup.Later, WorkGroup.Finished })
                content.Children.Add(sections[g].Panel);
        }

        internal void ScrollToTop() { scroll.ScrollToTop(); }

        public void Refresh(DateTime day)
        {
            Palette p = Palette.Get(owner.Note.Theme);
            var groups = WorkDates.ForDay(controller.Store, day, owner.Note.ProjectFilter, owner.Note.Id);
            bool byProject = ProjectOrder.Grouped(owner.Note, controller.Store);
            if (displayedDay != day || displayedFilter != owner.Note.ProjectFilter || grouped != byProject)
            {
                grouped = byProject;
                displayedDay = day; displayedFilter = owner.Note.ProjectFilter;
                foreach (var section in sections) section.Value.SetOpen(section.Key != WorkGroup.Finished);
                foreach (var section in projectSections.Values) section.SetOpen(true);
                scroll.ScrollToTop();
            }
            sections[WorkGroup.Daily].Heading.Text = day.Date == DateTime.Today ? "今日待办" : "当日待办";
            int pending = 0;
            containers.Clear();
            if (grouped) SyncProjects(groups, day, p);
            else if (projectSections.Count != 0)
            {
                projectSections.Clear(); projectList.Children.Clear();
            }
            foreach (var pair in sections)
            {
                List<PlannerTask> tasks = groups[pair.Key];
                if (pair.Key != WorkGroup.Finished) pending += tasks.Count;
                if (grouped && pair.Key != WorkGroup.Finished)
                {
                    pair.Value.Panel.Visibility = Visibility.Collapsed;
                    pair.Value.Body.Children.Clear();
                    continue;
                }
                pair.Value.Style(tasks.Count, p);
                Sync(pair.Value, tasks, day, pair.Key);
            }
            foreach (var id in rows.Keys.Where(id => !containers.ContainsKey(id)).ToArray()) rows.Remove(id);
            PendingCount = pending;
            LateCount = groups[WorkGroup.Soon].Count(t => !t.Tentative && !t.MonthOnly && t.ActionDate.Value < day);
            firstDue = WorkDates.ByDeadline(groups[WorkGroup.Soon].Concat(groups[WorkGroup.Later])).FirstOrDefault();
            if (located != null && (located.Task != firstDue || containers[located.Task.Id].Body.Visibility != Visibility.Visible))
                ClearJump();
            if (rows.Count == 0)
            {
                mark.Child = Brand.Mark(p.Ink, 58, 4.5);
                emptyState.MaxHeight = 94;
            }
            empty.Foreground = Ui.Brush(p.Muted);
            emptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            empty.Text = displayedFilter != null ? "当前分类暂无待办" : "暂无待办";
        }

        // The project view changes only the presentation. Keep the real time
        // groups for completion, due-date jumps, stage progress and row ordering.
        void SyncProjects(Dictionary<WorkGroup, List<PlannerTask>> groups, DateTime day, Palette p)
        {
            var ordered = ProjectOrder.Ordered(owner.Note, controller.Store);
            var valid = new HashSet<string>(ordered.Select(project => project.Id));
            var lookup = groups[WorkGroup.Daily].Concat(groups[WorkGroup.Soon]).Concat(groups[WorkGroup.Later])
                .ToLookup(t => valid.Contains(t.ProjectId) ? t.ProjectId : Project.Unclassified);
            ordered.Add(null); // unassigned tasks always follow named projects
            int index = 0;
            foreach (var project in ordered)
            {
                string id = project == null ? Project.Unclassified : project.Id;
                if (!lookup.Contains(id)) continue;
                Section section;
                if (!projectSections.TryGetValue(id, out section))
                    projectSections.Add(id, section = new Section("", "", false));
                if (projectList.Children.IndexOf(section.Panel) != index)
                {
                    if (section.Panel.Parent == projectList) projectList.Children.Remove(section.Panel);
                    projectList.Children.Insert(index, section.Panel);
                }
                ++index;
                var tasks = lookup[id].ToList();
                section.SetProject(project, p);
                section.Style(tasks.Count, p);
                Sync(section, tasks, day, null);
            }
            foreach (string id in projectSections.Keys.Where(id => !lookup.Contains(id)).ToArray())
            {
                projectList.Children.Remove(projectSections[id].Panel);
                projectSections.Remove(id);
            }
        }

        void Sync(Section section, List<PlannerTask> tasks, DateTime day, WorkGroup? group)
        {
            var panel = section.Body;
            var needed = new HashSet<string>(tasks.Select(t => t.Id));
            foreach (var row in panel.Children.OfType<TaskRowView>().Where(r => !needed.Contains(r.Task.Id)).ToList()) panel.Children.Remove(row);
            for (int i = 0; i < tasks.Count; ++i)
            {
                TaskRowView row;
                if (!rows.TryGetValue(tasks[i].Id, out row))
                {
                    row = new TaskRowView(controller, owner, this, tasks[i]); rows.Add(tasks[i].Id, row);
                }
                Panel old = row.Parent as Panel;
                if (old != panel || panel.Children.IndexOf(row) != i)
                {
                    if (old != null) old.Children.Remove(row);
                    panel.Children.Insert(Math.Min(i, panel.Children.Count), row);
                }
                containers[tasks[i].Id] = section;
                row.Update(i + 1, day, group ?? WorkDates.Group(tasks[i], day));
            }
        }

        internal bool HasFocusedTask { get { return IsKeyboardFocusWithin && rows.Values.Any(r => r.IsKeyboardFocusWithin); } }
        public void CommitEditing()
        {
            foreach (var row in rows.Values.ToArray()) row.Commit();
        }
        public bool Reveal(PlannerTask task)
        {
            TaskRowView row; if (!rows.TryGetValue(task.Id, out row)) return false;
            containers[task.Id].SetOpen(true);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (row.IsVisible) (row.ActualHeight <= scroll.ViewportHeight ? row : row.ActionAnchor).BringIntoView();
            }));
            return true;
        }
        internal void ShowMatch(PlannerTask task, string stageId)
        {
            TaskRowView row;
            if (!rows.TryGetValue(task.Id, out row)) return;
            ClearJump();
            containers[task.Id].SetOpen(true);
            var anchor = row.MatchAnchor(stageId);
            row.ShowLocation(true);
            // A search match is not necessarily the earliest deadline.
            var flash = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            flash.Tick += delegate { flash.Stop(); if (located != row) row.ShowLocation(false); };
            flash.Start();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                if (anchor.IsVisible) anchor.BringIntoView();
            }));
        }
        internal void Step(TaskRowView row, int direction)
        {
            var siblings = containers[row.Task.Id].Body.Children;
            int to = siblings.IndexOf(row) + direction;
            if (to >= 0 && to < siblings.Count)
            {
                var next = (TaskRowView)siblings[to];
                if (next.Group != row.Group) return;
                controller.Tasks.Move(row.Task.Id, next.Task.Id, direction > 0, displayedDay); Reveal(row.Task);
            }
        }

        // Keep the pointer captured by the handle. We can target gaps between rows and fast
        // drags without starting a native drag session or accepting drops from other apps.
        internal void TrackDrag(TaskRowView row, Point cursor)
        {
            CancelDrag();
            if (cursor.X < 0 || cursor.X > ActualWidth || cursor.Y < 0 || cursor.Y > ActualHeight) return;
            if (cursor.Y < 14) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 12);
            if (cursor.Y > ActualHeight - 14) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 12);
            var panel = containers[row.Task.Id].Body;
            double y = TranslatePoint(cursor, panel).Y;
            if (y < -8 || y > panel.ActualHeight + 8) return;
            foreach (TaskRowView item in panel.Children)
            {
                double dy = y - item.TranslatePoint(new Point(), panel).Y;
                if (dy > item.ActualHeight && item != panel.Children[panel.Children.Count - 1]) continue;
                if (item != row && item.Group == row.Group) { target = item; after = dy > item.ActualHeight / 2; target.Highlight(after); }
                break;
            }
        }
        internal void CancelDrag() { if (target != null) target.ClearHighlight(); target = null; }
        internal void DropRow(TaskRowView row)
        {
            TaskRowView to = target; CancelDrag();
            if (to != null && to.Parent == row.Parent && to.Group == row.Group)
                controller.Tasks.Move(row.Task.Id, to.Task.Id, after, displayedDay);
        }
    }

    public sealed partial class TaskRowView : Border
    {
        public readonly PlannerTask Task;
        internal WorkGroup Group { get; private set; }
        readonly NoteWindow owner;
        readonly Controller controller;
        readonly PlannerBoard board;
        readonly CheckBox check;
        readonly TextBlock ordinal, label;
        readonly Button tagButton;
        readonly ColumnDefinition actions;
        readonly Button detailDate;
        readonly TextBox edit;
        readonly Button date, projectButton;
        readonly Grid handle;
        readonly Border marker, location;
        FrameworkElement grip, recognitionMark;
        bool editing, updating, dragging, showProject, showDate;
        Point dragOrigin;
        DateTime day;

        public TaskRowView(Controller controller, NoteWindow owner, PlannerBoard board, PlannerTask task)
        {
            this.controller = controller; this.owner = owner; this.board = board; Task = task;
            MinHeight = 28; CornerRadius = new CornerRadius(5); Background = Brushes.Transparent;
            Grid row = new Grid();
            row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 25 });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(17) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            actions = new ColumnDefinition { Width = new GridLength(DateWidth) };
            row.ColumnDefinitions.Add(actions);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CheckWidth) });
            location = new Border { CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(3, 1, 1, 1),
                IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            AutomationProperties.SetAutomationId(location, "EarliestDeadlineHighlight");
            Grid.SetRowSpan(location, 3); Grid.SetColumnSpan(location, 5); row.Children.Add(location);
            handle = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeNS, ToolTip = "拖动排序" };
            AutomationProperties.SetAutomationId(handle, "TaskRowHandle");
            handle.MouseEnter += delegate { Hover(); };
            handle.MouseLeave += delegate { Hover(); };
            ordinal = Ui.Text("", 11.5, "#768297"); ordinal.FontFamily = Ui.Figures; ordinal.HorizontalAlignment = HorizontalAlignment.Center;
            handle.Children.Add(ordinal); row.Children.Add(handle);
            handle.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (Group == WorkGroup.Finished) return;
                dragOrigin = e.GetPosition(board); dragging = false; handle.CaptureMouse(); e.Handled = true;
            };
            handle.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!handle.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
                Point cursor = e.GetPosition(board);
                if (!dragging && Math.Abs(cursor.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragging = true; Opacity = 0.55; board.TrackDrag(this, cursor);
            };
            handle.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!handle.IsMouseCaptured) return;
                Point cursor = e.GetPosition(board);
                if (dragging || Math.Abs(cursor.Y - dragOrigin.Y) >= SystemParameters.MinimumVerticalDragDistance)
                { board.TrackDrag(this, cursor); board.DropRow(this); }
                handle.ReleaseMouseCapture(); e.Handled = true;
            };
            handle.LostMouseCapture += delegate { dragging = false; Opacity = 1; board.CancelDrag(); };

            check = new CheckBox { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = CheckInset };
            AutomationProperties.SetAutomationId(check, "TaskCompletion");
            check.Checked += delegate
            {
                if (updating) return;
                if (Task.HasStages && Group != WorkGroup.Finished && Task.NextStage != null)
                {
                    // Stay unchecked if the user dismisses the confirmation.
                    updating = true; check.IsChecked = false; updating = false;
                    owner.ConfirmPlanDone(Task, day, check);
                    return;
                }
                controller.Tasks.Complete(Task, true, day);
            };
            check.Unchecked += delegate { if (!updating) controller.Tasks.Complete(Task, false, day); };
            const double textInset = 4;
            Grid textArea = new Grid { Margin = new Thickness(textInset, 2, 3, 2), Background = Brushes.Transparent };
            label = Ui.Text(task.Text, 15, "#344735"); label.TextWrapping = TextWrapping.Wrap; label.Cursor = Cursors.IBeam;
            label.HorizontalAlignment = HorizontalAlignment.Left;
            ToolTipService.SetInitialShowDelay(label, 850);
            ToolTipService.SetShowDuration(label, 3000);
            AutomationProperties.SetAutomationId(label, "TaskTitle");
            textArea.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { if (!editing) { BeginEdit(); e.Handled = true; } };
            textArea.Children.Add(label);
            edit = Ui.Input("编辑任务内容", "", 15, "#344735"); edit.Visibility = Visibility.Collapsed;
            edit.TextWrapping = TextWrapping.Wrap; edit.MaxHeight = 135; edit.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            textArea.Children.Add(edit);
            edit.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { Commit(); owner.FocusComposer(); e.Handled = true; }
                else if (e.Key == Key.Escape) { EndEdit(); owner.FocusComposer(); e.Handled = true; }
            };
            edit.LostKeyboardFocus += delegate { if (editing) Commit(); };
            Grid.SetColumn(textArea, 2); row.Children.Add(textArea);

            projectButton = Ui.Button("", "设置项目", delegate { owner.AssignProject(Task, projectButton); });
            projectButton.MinHeight = 22; projectButton.Padding = new Thickness(0);
            projectButton.VerticalAlignment = VerticalAlignment.Center;
            projectButton.HorizontalContentAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(projectButton, 1); row.Children.Add(projectButton);
            date = Ui.Button("", "设置截止日期", PickSchedule);
            date.MinHeight = 21; date.VerticalAlignment = VerticalAlignment.Center; date.FontSize = 11.5;
            date.HorizontalAlignment = HorizontalAlignment.Right; date.Margin = new Thickness(0, 0, 1, 0);
            date.Padding = new Thickness(4, 1, 4, 1);
            Grid.SetColumn(date, 3); row.Children.Add(date);
            tagButton = TagViews.Create("编辑标签", delegate { owner.EditTags(Task, check); });
            SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if (e.WidthChanged) tagButton.MaxWidth = Math.Max(134, Math.Min(320, e.NewSize.Width * 0.45));
            };
            Grid.SetColumn(tagButton, 3); row.Children.Add(tagButton);
            detailDate = Ui.Button("", "修改截止日期", PickSchedule);
            AutomationProperties.SetAutomationId(detailDate, "TaskDateDetail");
            detailDate.FontSize = 11.5; detailDate.MinHeight = 20;
            detailDate.HorizontalAlignment = detailDate.HorizontalContentAlignment = HorizontalAlignment.Left;
            detailDate.BorderThickness = new Thickness(0); detailDate.Padding = new Thickness(0, 0, 4, 0);
            detailDate.Margin = new Thickness(textInset, -2, 0, 3);
            Grid.SetRow(detailDate, 1); Grid.SetColumn(detailDate, 2); Grid.SetColumnSpan(detailDate, 2); row.Children.Add(detailDate);
            Grid.SetColumn(check, 4); row.Children.Add(check);
            marker = new Border { Height = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            Grid.SetRowSpan(marker, 3); Grid.SetColumnSpan(marker, 5); row.Children.Add(marker); Child = row;
            IsKeyboardFocusWithinChanged += delegate { Hover(); };
            MouseEnter += delegate { Hover(); }; MouseLeave += delegate { Hover(); };
            MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { if (!editing) { Menu(e.GetPosition((IInputElement)owner.Content)); e.Handled = true; } };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (editing) return;
                if (key == Key.Apps) { Menu(); e.Handled = true; }
                if (key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    if (!e.IsRepeat)
                    {
                        if (Task.HasStages && !Task.Done) owner.EditPlan(Task);
                        else BeginEdit();
                    }
                }
                if (Keyboard.Modifiers == ModifierKeys.Alt && Group != WorkGroup.Finished && (key == Key.Up || key == Key.Down))
                { board.Step(this, key == Key.Up ? -1 : 1); e.Handled = true; }
            };
        }

        void Menu(Point? pointer = null) { owner.TaskMenu(Task, BeginEdit, PickSchedule, check, pointer); }
        void CancelRecognition()
        {
            controller.CancelRecognition(Task);
            if (recognitionMark == null) return;
            SetRecognitionStatus(controller.RecognitionStatus(Task), Palette.Get(owner.Note.Theme));
            Hover();
        }
        void PickSchedule()
        {
            CancelRecognition();
            if (Task.HasStages) { owner.EditPlan(Task); return; }
            if (Task.Repeat != null) { owner.ChangeRepeat(Task, date); return; }
            owner.PickDate(Task.DueDate ?? day, true, "截止日期", delegate(DateTime? value)
            { controller.Tasks.SetDeadline(Task, value); board.Reveal(Task); }, detailDate.IsVisible ? (IInputElement)detailDate : date.IsVisible ? (IInputElement)date : check, Task.DueDate.HasValue && !Task.MonthOnly);
        }
        void SetRecognitionStatus(string status, Palette p)
        {
            if (recognitionMark != null) handle.Children.Remove(recognitionMark);
            recognitionMark = null;
            handle.ToolTip = "拖动排序";
            AutomationProperties.SetHelpText(handle, status ?? "");
            if (String.IsNullOrEmpty(status)) return;

            string amber = p.Key == "dark" ? "#EAC08D" : "#A06B30";
            if (status.Contains("确认日期"))
                recognitionMark = Ui.Glyph("calendar", amber, 14);
            else if (status.Contains("失败"))
            {
                var mark = Ui.Text("!", 11, amber);
                mark.HorizontalAlignment = HorizontalAlignment.Center;
                mark.FontWeight = FontWeights.SemiBold;
                recognitionMark = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
                    Background = Ui.Brush("#20CA873E"), Child = mark };
            }
            else recognitionMark = Ui.Glyph("sparkles", p.Accent, 15);
            recognitionMark.IsHitTestVisible = false;
            AutomationProperties.SetName(recognitionMark, status);
            handle.Children.Add(recognitionMark);
            handle.ToolTip = status + " · 拖动排序";
        }
        void Hover()
        {
            bool show = IsMouseOver && Group != WorkGroup.Finished && (recognitionMark == null || handle.IsMouseOver);
            if (grip != null) grip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (recognitionMark != null) recognitionMark.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            ordinal.Visibility = show || recognitionMark != null ? Visibility.Collapsed : Visibility.Visible;
            bool controls = IsMouseOver || IsKeyboardFocusWithin;
            projectButton.Opacity = controls || showProject ? (Group == WorkGroup.Finished ? 0.7 : 1) : 0;
            date.Opacity = controls || showDate ? 1 : 0;
            Background = controls ? Ui.Brush("#12808080") : Brushes.Transparent;
        }
        internal void Update(int number, DateTime dateDay, WorkGroup group)
        {
            day = dateDay; Group = group; bool done = group == WorkGroup.Finished;
            Palette p = Palette.Get(owner.Note.Theme);
            updating = true; check.IsChecked = done; updating = false;
            check.Foreground = Ui.Brush(p.Accent); check.Background = Ui.Brush(p.Paper); check.BorderBrush = Ui.Brush(p.Key == "slate" ? "#9D9E99" : p.Muted);
            AutomationProperties.SetName(check, (done ? "取消完成：" : "完成：") + Task.Text);
            check.ToolTip = done ? "取消完成 · " + Task.Text :
                (Task.HasStages ? "完成整个任务 · " : "标记完成 · ") + Task.Text;
            AutomationProperties.SetName(handle, "拖动排序：" + Task.Text);
            AutomationProperties.SetName(edit, "编辑任务内容：" + Task.Text);
            ordinal.Text = number.ToString("00"); ordinal.Foreground = Ui.Brush(p.Key == "slate" ? "#8B8C89" : p.Muted);
            if (grip != null) handle.Children.Remove(grip);
            grip = Ui.Icon("drag", p.Muted); handle.Children.Add(grip);
            SetRecognitionStatus(done ? null : controller.RecognitionStatus(Task), p);
            handle.IsHitTestVisible = !done; marker.Background = Ui.Brush(p.Accent);
            Hover();
            if (!editing) label.Text = Task.Text;
            label.FontSize = edit.FontSize = owner.Note.FontSize;
            label.FontFamily = edit.FontFamily = new FontFamily(owner.Note.Font + ", Microsoft YaHei UI");
            label.FontWeight = edit.FontWeight = owner.Note.Bold ? FontWeights.Bold : FontWeights.Normal;
            label.Foreground = Ui.Brush(done ? p.Muted : p.Ink);
            edit.Foreground = Ui.Brush(p.Ink); edit.Background = Ui.Brush(p.Line);
            label.TextDecorations = done ? TextDecorations.Strikethrough : null;
            var project = Project.Find(controller.Store, Task.ProjectId);
            string projectName = project == null ? "未分类" : project.Name;
            projectButton.Content = project == null ? Ui.UnclassifiedDot(p) : Ui.ProjectDot(project.Color, p);
            projectButton.ToolTip = projectName + " · 更改项目";
            showProject = project != null;
            AutomationProperties.SetName(projectButton, "项目：" + projectName + " · " + Task.Text);
            DateTime? due = Task.DueDate;
            var tags = MemoTag.Read(Task);
            bool tagged = tags.Any(t => !t.Hidden);
            bool monthOnly = Task.MonthOnly && due.HasValue;
            bool detail = !done && due.HasValue && (tagged || monthOnly);
            label.ToolTip = String.IsNullOrEmpty(Task.OriginalText) || Task.OriginalText == Task.Text ? null :
                new TextBlock { Text = "原文  " + Task.OriginalText, TextWrapping = TextWrapping.Wrap, MaxWidth = 310 };
            TagViews.Render(tagButton, tags, p, false);
            AutomationProperties.SetName(tagButton, "编辑标签：" + Task.Text);
            bool inlineDate = !done && !detail && (!tagged || Task.Repeat != null);
            date.Visibility = inlineDate ? Visibility.Visible : Visibility.Collapsed;
            actions.Width = inlineDate ? new GridLength(DateWidth) : GridLength.Auto;
            Grid.SetColumn(tagButton, inlineDate ? 2 : 3);
            if (inlineDate && tagged)
            {
                Grid.SetRow(tagButton, 1);
                tagButton.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                Grid.SetRow(tagButton, 0);
                tagButton.HorizontalAlignment = HorizontalAlignment.Right;
            }
            detailDate.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
            bool late = due.HasValue && due.Value < day && !Task.Tentative && !monthOnly;
            bool urgent = due.HasValue && due.Value == day && !Task.Tentative && !monthOnly;
            string caption = Task.Repeat != null ? (Task.Repeat == "daily" ? "每天" : "周一至五") :
                due.HasValue ? WorkDates.Caption(due.Value, day) : Task.ScheduleStart < day ? "顺延" : "";
            bool numeric = due.HasValue && !late && (day.Date != DateTime.Today || (due.Value - day).Days > 2);
            if (numeric) caption = Planner.FormatDate(due.Value, due.Value.Year == day.Year ? "MM.dd" : "yyyy.MM.dd");
            if (due.HasValue && !late && (Task.OriginalText != null || Task.Tentative))
            {
                numeric = true;
                caption = TaskRecognition.DateText(due.Value, day, detail);
            }
            if (late) caption = (day - due.Value).Days < 1000 ? "逾期 " + (day - due.Value).Days + "天" : "已逾期";
            string tip = Task.Repeat != null ? "修改重复安排" : due.HasValue ? "截止日期 " + Task.DueOn :
                (Task.ScheduleStart < day ? Task.CreatedOn + " 创建，" : "") + "设置截止日期";
            if (Task.Tentative) tip += " · 弹性安排，不标记逾期";
            if (Task.HasStages && due.HasValue)
            {
                tip = "总截止日 " + Task.DueOn + " · 编辑阶段";
                if (!late)
                {
                    caption = TaskRecognition.DateText(due.Value, day, false);
                    if (caption.Length <= 5) { caption = "总截止 " + caption; numeric = false; }
                }
            }
            if (monthOnly) tip = "截止日期 " + TaskRecognition.MonthText(due.Value) + " · 仅指定月份，不标记逾期";
            AutomationProperties.SetName(date, tip + "：" + Task.Text); date.ToolTip = tip;
            date.FontFamily = numeric ? Ui.Figures : Ui.InterfaceFont;
            date.FontSize = numeric && caption.Length < 10 ? 12.5 : 11.5;
            date.Padding = new Thickness(numeric ? 1 : 4, 1, 3, 1);
            if (Task.HasStages && !late && !numeric)
            {
                date.Padding = new Thickness(0, 1, 3, 1);
                date.FontSize = caption.Length >= 9 ? 10.5 : 11;
            }
            if (Task.Repeat != null)
            {
                var rule = new StackPanel { Orientation = Orientation.Horizontal };
                rule.Children.Add(Ui.Glyph("repeat", p.Muted, 12)); rule.Children.Add(Ui.Text(" " + caption, 11, p.Muted));
                date.Content = rule;
            }
            else date.Content = caption.Length > 0 ? (object)caption : Ui.Glyph("calendar", p.Muted, 14);
            date.Foreground = Ui.Brush(late ? (p.Key == "dark" ? "#FFAA99" : "#B53A32") :
                urgent ? (p.Key == "dark" ? "#FFCC97" : "#A0581A") :
                due.HasValue && !numeric ? p.Accent : p.Muted);
            date.Background = late ? Ui.Brush("#18EA4545") : urgent ? Ui.Brush("#20EFA33A") : Brushes.Transparent;
            showDate = caption.Length > 0;
            UpdateStages(p, done);
            Hover();
            if (!detail)
            {
                detailDate.Content = detailDate.ToolTip = null;
                AutomationProperties.SetName(detailDate, "");
                return;
            }
            string prefix = Task.HasStages ? "总截止日  " : "截止日期  ";
            detailDate.Content = prefix + (monthOnly ? TaskRecognition.MonthText(due.Value) :
                TaskRecognition.DateText(due.Value, day, true)) + (late ? " · " + caption : "");
            detailDate.ToolTip = Task.HasStages ? tip : tip + " · 点击修改";
            detailDate.Foreground = late || urgent ? date.Foreground : Ui.Brush(p.Muted);
            detailDate.Background = date.Background;
            AutomationProperties.SetName(detailDate, tip + " · " + Task.Text);
        }

        public void BeginEdit()
        {
            if (editing) return;
            CancelRecognition();
            board.CommitEditing();
            editing = true; edit.Text = Task.Text; label.Visibility = Visibility.Collapsed; edit.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
            {
                if (editing && edit.IsVisible) { edit.Focus(); edit.SelectAll(); edit.BringIntoView(); }
            }));
        }
        internal void Commit()
        {
            if (!editing) return;
            string value = edit.Text; EndEdit();
            controller.Tasks.Rename(Task, value); label.Text = Task.Text;
        }
        void EndEdit() { editing = false; edit.Visibility = Visibility.Collapsed; label.Visibility = Visibility.Visible; }
        internal void ShowLocation(bool active)
        {
            location.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (!active) return;
            var palette = Palette.Get(owner.Note.Theme);
            location.Background = Ui.Brush(palette.Line);
            location.BorderBrush = Ui.Brush(palette.Muted);
            if (SystemParameters.ClientAreaAnimation)
                location.BeginAnimation(OpacityProperty, new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
        }
        internal void Highlight(bool after) { marker.VerticalAlignment = after ? VerticalAlignment.Bottom : VerticalAlignment.Top; marker.Visibility = Visibility.Visible; }
        internal void ClearHighlight() { marker.Visibility = Visibility.Collapsed; }
    }
}
