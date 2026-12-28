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
    public sealed partial class PlannerBoard : Grid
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
                SetOpen(true);
            }
            public void SetProject(Project project, Palette p)
            {
                string name = project == null ? Ui.UnclassifiedName : project.Name;
                Heading.Text = name;
                Heading.MaxWidth = 188; Heading.TextTrimming = TextTrimming.CharacterEllipsis;
                projectDot.Visibility = Visibility.Visible;
                projectDot.Child = project == null ? Ui.UnclassifiedDot(p) : Ui.ProjectDot(project.Color, p);
                AutomationProperties.SetName(toggle, "展开或收起项目 " + name);
                toggle.ToolTip = name + "\n项目内先显示当日重复任务和有截止日期的任务，未设截止日期的排在最后";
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
            if (row.Task.NextStage != null) row.MatchAnchor(row.Task.NextStage.Id);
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
            sections.Add(WorkGroup.Daily, new Section("今日待办", "这一天需要完成的重复任务，包括按完成日顺延的任务", false));
            sections.Add(WorkGroup.Soon, new Section("近期截止", "已逾期、7 天内截止，或只指定了本月的任务及阶段", false));
            sections.Add(WorkGroup.Later, new Section("长期任务", "任务或当前阶段在 7 天以后截止，到期前自动移入近期", false));
            sections.Add(WorkGroup.Undated, new Section("未设截止日期", "一直保留到完成。点任务右侧的日历可设置截止日期", false));
            sections.Add(WorkGroup.Upcoming, new Section("下次重复", "不计入当天待办。点日期查看那一天，点双箭头可提前完成或修改安排", false));
            sections.Add(WorkGroup.Finished, new Section("已完成", "按完成日期从近到远排列，右键可删除。重复任务在打卡当天显示，可从日历回看。", true));
            Children.Add(dragLayer);
            edgeScroll.Tick += delegate {
                if (dragSource == null || Mouse.LeftButton != MouseButtonState.Pressed)
                { EndRowDrag(); return; }
                var cursor = Mouse.GetPosition(this);
                TrackDrag(dragSource, cursor);
                if (edgeScroll.IsEnabled)
                    scroll.ScrollToVerticalOffset(scroll.VerticalOffset + (cursor.Y < 16 ? -12 : 12));
            };
            owner.Deactivated += delegate { EndRowDrag(); };
            content.Children.Add(projectList);
            foreach (var g in new[] { WorkGroup.Daily, WorkGroup.Soon, WorkGroup.Later, WorkGroup.Undated, WorkGroup.Upcoming, WorkGroup.Finished })
                content.Children.Add(sections[g].Panel);
        }

        internal void ScrollToTop() { scroll.ScrollToTop(); }

        public void Refresh(DateTime day)
        {
            Palette p = Palette.Get(owner.Note.Theme);
            var groups = WorkDates.ForDay(controller.Store, day, owner.Note.ProjectFilter, owner.Note.Id);
            // This section is a preview only. A series occupies exactly one row
            // on a given day and never creates a second task or a future tick.
            groups[WorkGroup.Upcoming] = controller.Store.TasksFor(owner.Note.Id)
                .Where(t => t.Repeat != null && t.StartDate <= day && Project.Matches(owner.Note.ProjectFilter, t.ProjectId) &&
                    !Planner.DoneOn(t, day) && !Planner.IsPending(t, day))
                .Select(t => new { Task = t, Next = Recurrence.Next(t, day) })
                .Where(item => item.Next > day).OrderBy(item => item.Next).ThenBy(item => item.Task.Order)
                .Select(item => item.Task).ToList();
            bool byProject = ProjectOrder.Grouped(owner.Note, controller.Store);
            if (displayedDay != day || displayedFilter != owner.Note.ProjectFilter || grouped != byProject)
            {
                grouped = byProject;
                displayedDay = day; displayedFilter = owner.Note.ProjectFilter;
                foreach (var section in sections)
                    if (section.Key != WorkGroup.Finished) section.Value.SetOpen(true);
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
                bool actionable = pair.Key != WorkGroup.Finished && pair.Key != WorkGroup.Upcoming;
                if (actionable) pending += tasks.Count;
                if (grouped && actionable)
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
            // Project sections have no horizon boundary. In particular, a month-only
            // task in Soon should not jump ahead of an earlier, precise date in Later.
            var dated = groups[WorkGroup.Soon].Concat(groups[WorkGroup.Later]);
            var sorted = owner.Note.ManualDeadlineOrder ? dated.OrderBy(t => t.Order) : WorkDates.ByDeadline(dated);
            var lookup = groups[WorkGroup.Daily].Concat(sorted).Concat(groups[WorkGroup.Undated])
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
                row.Update(i + 1, day, group ?? WorkDates.Group(tasks[i], day), grouped);
            }
        }

        internal bool HasFocusedTask { get { return IsKeyboardFocusWithin && rows.Values.Any(r => r.IsKeyboardFocusWithin); } }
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
        bool CanReorder(TaskRowView row, TaskRowView other)
        {
            return row != other && row.Parent != null && row.Parent == other.Parent &&
                row.CanMove && other.CanMove &&
                (row.Group == other.Group || (grouped && row.Task.DueDate.HasValue && other.Task.DueDate.HasValue));
        }

        internal void Step(TaskRowView row, int direction)
        {
            var siblings = containers[row.Task.Id].Body.Children;
            int to = siblings.IndexOf(row) + direction;
            if (to >= 0 && to < siblings.Count)
            {
                var next = (TaskRowView)siblings[to];
                if (!CanReorder(row, next)) return;
                controller.Tasks.Move(row.Task.Id, next.Task.Id, direction > 0, displayedDay); Reveal(row.Task);
            }
        }

        // Keep the pointer captured by the handle. We can target gaps between rows and fast
        // drags without starting a native drag session or accepting drops from other apps.
        internal void TrackDrag(TaskRowView row, Point cursor, Point? origin = null)
        {
            ClearTarget();
            if (!row.CanMove || row.Parent == null || !containers.ContainsKey(row.Task.Id)) { CancelDrag(); return; }
            PositionDrag(row, cursor, origin);
            if (cursor.X < 0 || cursor.X > ActualWidth || cursor.Y < 0 || cursor.Y > ActualHeight) return;
            var panel = containers[row.Task.Id].Body;
            double y = TranslatePoint(cursor, panel).Y;
            if (y < -8 || y > panel.ActualHeight + 8) return;
            foreach (TaskRowView item in panel.Children)
            {
                double dy = y - item.TranslatePoint(new Point(), panel).Y;
                if (dy > item.ActualHeight && item != panel.Children[panel.Children.Count - 1]) continue;
                if (CanReorder(row, item))
                {
                    after = dy > item.ActualHeight / 2;
                    int slot = panel.Children.IndexOf(item) + (after ? 1 : 0);
                    int source = panel.Children.IndexOf(row);
                    if (slot != source && slot != source + 1) { target = item; ShowDropLine(item, after); }
                }
                break;
            }
        }
        internal void DropRow(TaskRowView row)
        {
            TaskRowView to = target; CancelDrag();
            if (to == null || !CanReorder(row, to)) return;
            // Dropping back into the same visible gap must not move hidden tasks
            // or change the whole note to manual deadline order.
            var siblings = ((Panel)row.Parent).Children;
            int slot = siblings.IndexOf(to) + (after ? 1 : 0);
            int current = siblings.IndexOf(row);
            if (slot != current && slot != current + 1)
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
        readonly TextBlock ordinal, label, detail;
        readonly Button tagButton;
        IInputElement TaskAnchor { get { return Group == WorkGroup.Upcoming ? date :
            check.Visibility == Visibility.Visible ? (IInputElement)check : stageToggle; } }
        internal bool CanMove { get { return Group != WorkGroup.Finished && Group != WorkGroup.Upcoming; } }
        Button schedule;
        readonly Button titleButton;
        readonly Button date, projectButton;
        readonly Grid handle;
        readonly Border location;
        FrameworkElement grip, recognitionMark;
        bool updating, dragging, showProject, showDate;
        UIElement pressedText;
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
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = DateWidth, MaxWidth = 116 });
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
            handle.MouseLeftButtonDown += StartPress;
            handle.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!handle.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
                Point cursor = e.GetPosition(board);
                if (!dragging && Math.Abs(cursor.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragging = true; board.TrackDrag(this, cursor, dragOrigin);
            };
            handle.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!handle.IsMouseCaptured) return;
                Point cursor = e.GetPosition(board);
                bool drop = dragging || Math.Abs(cursor.Y - dragOrigin.Y) >= SystemParameters.MinimumVerticalDragDistance;
                var edit = !drop && Math.Abs(cursor.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance ? pressedText : null;
                if (drop)
                { board.TrackDrag(this, cursor, dragOrigin); board.DropRow(this); }
                handle.ReleaseMouseCapture(); e.Handled = true;
                if (edit != null) owner.EditTask(Task, titleButton, edit == detail);
            };
            handle.LostMouseCapture += delegate { pressedText = null; dragging = false; board.CancelDrag(); };

            check = new CheckBox { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = CheckInset };
            AutomationProperties.SetAutomationId(check, "TaskCompletion");
            check.Checked += delegate {
                if (updating || Task.HasStages) return;
                if (day <= controller.Today) { controller.Tasks.Complete(Task, true, day); return; }
                // A tick while looking ahead means the work was done early.
                updating = true; check.IsChecked = false; updating = false;
                owner.PickCompletionDate(Task, check);
            };
            check.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                if (CompletionDate.For(Task, day, controller.Today) == null) return;
                e.Handled = true;
                owner.PickCompletionDate(Task, check);
            };
            check.Unchecked += delegate
            {
                if (updating) return;
                controller.Tasks.Complete(Task, false, day);
                board.Reveal(Task);
            };
            label = Ui.Text(task.Text, 15, "#344735"); label.TextWrapping = TextWrapping.Wrap;
            label.HorizontalAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetAutomationId(label, "TaskTitle");
            titleButton = Ui.Button("", "编辑任务", BeginEdit);
            titleButton.Content = label;
            titleButton.MinHeight = 0;
            titleButton.Background = Brushes.Transparent;
            titleButton.BorderThickness = titleButton.Padding = new Thickness(0);
            titleButton.HorizontalContentAlignment = HorizontalAlignment.Left;
            titleButton.Margin = new Thickness(4, 2, 3, 2);
            titleButton.Cursor = Cursors.Hand;
            titleButton.PreviewMouseLeftButtonDown += StartPress;
            ToolTipService.SetInitialShowDelay(titleButton, 850);
            var body = new DockPanel();
            Grid.SetColumn(body, 2); row.Children.Add(body);
            BuildStages(row, body);
            var title = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(titleButton); body.Children.Add(title);
            detail = Ui.Text("", 12.5, "#5E5F5D");
            detail.TextWrapping = TextWrapping.Wrap;
            detail.Margin = new Thickness(4, 0, 5, 5);
            detail.Cursor = Cursors.Hand;
            detail.PreviewMouseLeftButtonDown += StartPress;
            detail.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                if (!CanMove) { e.Handled = true; owner.EditTask(Task, titleButton, true); }
            };
            AutomationProperties.SetAutomationId(detail, "TaskDetail");
            Grid.SetRow(detail, 1); Grid.SetColumn(detail, 2); Grid.SetColumnSpan(detail, 2); row.Children.Add(detail);

            projectButton = Ui.Button("", "所属项目", delegate { owner.EditTask(Task, projectButton); });
            projectButton.MinHeight = 22; projectButton.Padding = new Thickness(0);
            projectButton.VerticalAlignment = VerticalAlignment.Center;
            projectButton.HorizontalContentAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(projectButton, 1); row.Children.Add(projectButton);
            date = Ui.Button("", "设置截止日期", PickSchedule);
            AutomationProperties.SetAutomationId(date, "TaskDate");
            Grid.SetColumn(date, 3); row.Children.Add(date);
            tagButton = TagViews.Create("编辑标签", delegate { owner.EditTask(Task, tagButton); });
            tagButton.HorizontalAlignment = HorizontalAlignment.Left;
            tagButton.MaxWidth = Double.PositiveInfinity;
            tagButton.MinHeight = 18;
            tagButton.Margin = new Thickness(2, 0, 0, 1);
            title.Children.Add(tagButton);
            Grid.SetColumn(check, 4); row.Children.Add(check);
            Child = row;
            IsKeyboardFocusWithinChanged += delegate { Hover(); };
            MouseEnter += delegate { Hover(); }; MouseLeave += delegate { Hover(); };
            MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { Menu(e.GetPosition((IInputElement)owner.Content)); e.Handled = true; };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Apps) { Menu(); e.Handled = true; }
                if (key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    if (!e.IsRepeat) BeginEdit();
                }
                if (Keyboard.Modifiers == ModifierKeys.Alt && CanMove && (key == Key.Up || key == Key.Down))
                { board.Step(this, key == Key.Up ? -1 : 1); e.Handled = true; }
            };
        }

        void StartPress(object sender, MouseButtonEventArgs e)
        {
            if (!CanMove || Mouse.Captured != null) return;
            dragOrigin = e.GetPosition(board);
            dragging = false;
            pressedText = sender == handle ? null : sender as UIElement;
            e.Handled = handle.CaptureMouse();
        }
        void Menu(Point? pointer = null) { owner.TaskMenu(Task, TaskAnchor, pointer); }
        void PickSchedule()
        {
            if (Group == WorkGroup.Finished)
            {
                if (CompletionDate.For(Task, day, controller.Today) != null) owner.PickCompletionDate(Task, date);
                return;
            }
            if (Group == WorkGroup.Upcoming)
            {
                DateTime? next = Recurrence.Next(Task, day);
                if (next.HasValue) { owner.ShowTasks(next.Value); board.Reveal(Task); }
                return;
            }
            owner.EditTask(Task, date);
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
            bool show = IsMouseOver && CanMove && (recognitionMark == null || handle.IsMouseOver);
            if (grip != null) grip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (recognitionMark != null) recognitionMark.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            ordinal.Visibility = show || recognitionMark != null ? Visibility.Collapsed : Visibility.Visible;
            bool controls = IsMouseOver || IsKeyboardFocusWithin;
            projectButton.Opacity = controls || showProject ? (Group == WorkGroup.Finished ? 0.7 : 1) : 0;
            date.Opacity = controls || showDate ? 1 : 0;
            Background = controls ? Ui.Brush("#12808080") : Brushes.Transparent;
        }
        internal void Update(int number, DateTime dateDay, WorkGroup group, bool grouped)
        {
            day = dateDay; Group = group; bool done = group == WorkGroup.Finished;
            Palette p = Palette.Get(owner.Note.Theme);
            updating = true; check.IsChecked = done; updating = false;
            StyleCheck(check, p);
            AutomationProperties.SetName(check, (done ? "取消完成：" : "完成：") + Task.Text);
            check.ToolTip = (done ? "取消完成 · " : "标记完成 · ") + Task.Text;
            AutomationProperties.SetName(handle, "拖动排序：" + Task.Text);
            AutomationProperties.SetName(titleButton, "编辑任务：" + Task.Text);
            ordinal.Text = number.ToString("00"); ordinal.Foreground = Ui.Brush(p.Key == "slate" ? "#8B8C89" : p.Muted);
            if (grip != null) handle.Children.Remove(grip);
            grip = Ui.Icon("drag", p.Muted); handle.Children.Add(grip);
            SetRecognitionStatus(done ? null : controller.RecognitionStatus(Task), p);
            handle.IsHitTestVisible = CanMove;
            Hover();
            var copy = TaskCaption.Read(Task.Text);
            label.Text = copy.Title;
            label.FontSize = owner.Note.FontSize;
            label.FontFamily = Ui.TaskFont(owner.Note);
            label.FontWeight = owner.Note.Bold ? FontWeights.Bold : FontWeights.Normal;
            label.Foreground = Ui.Brush(done ? p.Muted : p.Ink);
            label.TextDecorations = done ? TextDecorations.Strikethrough : null;
            detail.Visibility = copy.Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            detail.Text = copy.Detail;
            detail.FontFamily = label.FontFamily;
            detail.FontSize = Math.Max(12, Math.Round(owner.Note.FontSize * 0.88 * 2) / 2);
            detail.Foreground = label.Foreground;
            detail.TextDecorations = label.TextDecorations;
            detail.Opacity = done ? 1 : p.Key == "dark" ? 0.76 : 0.72;
            detail.ToolTip = "编辑任务说明";
            var project = Project.Find(controller.Store, Task.ProjectId);
            string projectName = project == null ? "未分类" : project.Name;
            projectButton.Content = project == null ? Ui.UnclassifiedDot(p) : Ui.ProjectDot(project.Color, p);
            projectButton.ToolTip = projectName + " · 编辑任务";
            showProject = project != null;
            AutomationProperties.SetName(projectButton, "项目：" + projectName + " · " + Task.Text);
            DateTime? due = Task.DueDate;
            var tags = MemoTag.Read(Task);
            bool monthOnly = Task.MonthOnly && due.HasValue;
            var completed = done ? WorkDates.FinishedOn(Task, day) : null;
            string when = completed.HasValue ? "完成于 " + Planner.FormatDate(completed.Value, "yyyy.M.d") +
                (due.HasValue ? " · 原截止 " + (Task.MonthOnly ? TaskRecognition.MonthText(due.Value) : Planner.FormatDate(due.Value, "yyyy.M.d")) : "") : "";
            string editTip = CanMove ? "单击编辑 · 上下拖动排序 · F2" : "编辑任务 · F2";
            if (completed.HasValue)
            {
                editTip += "\n" + when + (Task.Repeat == null ? "\n右键可删除已完成任务" : "");
                check.ToolTip += "\n" + when;
            }
            if (!String.IsNullOrEmpty(Task.OriginalText) && Task.OriginalText != Task.Text) editTip += "\n原文  " + Task.OriginalText;
            titleButton.ToolTip = new TextBlock { Text = editTip, TextWrapping = TextWrapping.Wrap, MaxWidth = 310 };
            TagViews.Render(tagButton, tags, p, false, true);
            AutomationProperties.SetName(tagButton, "编辑标签：" + Task.Text);
            string tip = Task.Repeat != null ? "修改重复安排" : due.HasValue ? "截止日期 " + Task.DueOn :
                (Task.ScheduleStart < day ? Task.CreatedOn + " 创建，" : "") + "设置截止日期";
            if (Task.Tentative) tip += " · 弹性安排，不标记逾期";
            if (Task.HasStages) tip = "总截止日 " + Task.DueOn + (done ? "" : " · 编辑阶段");
            if (monthOnly) tip = "截止日期 " + TaskRecognition.MonthText(due.Value) + " · 仅指定月份，不标记逾期";
            AutomationProperties.SetName(date, tip + "：" + Task.Text);
            date.ToolTip = tip;
            string caption = monthOnly ? TaskRecognition.MonthText(due.Value) :
                due.HasValue ? TaskRecognition.DateText(due.Value, day, false) :
                Task.Repeat != null ? WorkDates.ShortRule(Task.Repeat) :
                grouped && group == WorkGroup.Undated ? "无截止" : "";
            StyleDate(date, p, caption, Task.Tentative || monthOnly || done ? null : due, done);
            if (Task.Repeat != null && group != WorkGroup.Upcoming)
            {
                string color = p.Muted;
                var relativeDue = Recurrence.Due(Task, day);
                if (relativeDue.HasValue && !done)
                {
                    // Looking ahead by a day on an unfinished rolling task
                    // would just return that same pending occurrence.
                    int delay = (day - relativeDue.Value).Days;
                    if (delay > 0)
                    {
                        caption = delay < 1000 ? "已顺延" + delay + "天" : "已顺延";
                        color = p.Key == "dark" ? "#FFCC97" : "#A0581A";
                    }
                    var next = Recurrence.After(Task.Repeat, day);
                    string estimate = "若 " + Planner.FormatDate(day, "M.d") + " 完成" +
                        (next.HasValue ? "，下次为 " + Planner.FormatDate(next.Value, "yyyy.M.d") : "，下次日期超出日历范围");
                    date.ToolTip = "本次计划 " + Planner.FormatDate(relativeDue.Value, "yyyy.M.d") + " · " +
                        WorkDates.RuleLabel(Task.Repeat) + "再执行\n" + estimate;
                    check.ToolTip = estimate;
                }
                else
                {
                    var later = day == DateTime.MaxValue.Date ? null : Recurrence.Next(Task, day.AddDays(1));
                    date.ToolTip = WorkDates.RuleLabel(Task.Repeat) + " · 从 " + Planner.FormatDate(Task.ScheduleStart, "yyyy.M.d") + " 起" +
                        (later.HasValue ? "\n下次 " + Planner.FormatDate(later.Value, "yyyy.M.d") : "");
                }
                var rule = new StackPanel { Orientation = Orientation.Horizontal };
                rule.Children.Add(Ui.Glyph("repeat", color, 12)); rule.Children.Add(Ui.Text(" " + caption, 11, color));
                date.Content = rule;
            }
            if (!Task.HasStages && group != WorkGroup.Upcoming)
            {
                if (day > controller.Today && !done) check.ToolTip = "提前完成 · 选择实际完成日期";
                else check.ToolTip += done ? "\n右键修改完成日期" : "\n右键选择实际完成日期";
            }
            if (completed.HasValue)
            {
                caption = TaskRecognition.DateText(completed.Value, day, true);
                StyleDate(date, p, caption, null, true);
                bool editable = CompletionDate.For(Task, day, controller.Today) != null;
                date.ToolTip = when + (editable ? "\n点击修改完成日期" : "");
                date.Focusable = editable;
                date.IsHitTestVisible = true;
                date.Cursor = editable ? Cursors.Hand : Cursors.Arrow;
                AutomationProperties.SetName(date, when + "：" + Task.Text);
            }
            else date.Cursor = Cursors.Hand;
            showDate = caption.Length > 0;
            date.Visibility = showDate || !done ? Visibility.Visible : Visibility.Collapsed;
            UpdateStages(p, done);
            if (schedule != null) schedule.Visibility = Visibility.Collapsed;
            if (group == WorkGroup.Upcoming) ShowUpcoming(p);
            var previous = WorkDates.PreviousCheckIn(Task, day);
            if (previous.HasValue) date.ToolTip += "\n上次完成 " + Planner.FormatDate(previous.Value, "yyyy.M.d");
            Hover();
        }

        void ShowUpcoming(Palette p)
        {
            check.Visibility = Visibility.Collapsed;
            if (schedule == null)
            {
                schedule = Ui.Button("", "重复任务操作", delegate { owner.TaskMenu(Task, schedule); });
                schedule.Width = 21; schedule.MinHeight = 22; schedule.Padding = new Thickness(0);
                schedule.HorizontalAlignment = HorizontalAlignment.Right; schedule.Margin = CheckInset;
                Grid.SetColumn(schedule, 4); ((Grid)Child).Children.Add(schedule);
            }
            var next = Recurrence.Next(Task, day);
            if (!next.HasValue) return;
            schedule.Visibility = Visibility.Visible;
            schedule.Content = Ui.Glyph("repeat", p.Muted, 14);
            string rule = WorkDates.RuleLabel(Task.Repeat);
            schedule.ToolTip = rule + " · 提前完成、补记或修改重复安排";
            AutomationProperties.SetName(schedule, "编辑重复安排：" + Task.Text);
            string stamp = TaskRecognition.DateText(next.Value, day, false);
            string shortRule = WorkDates.ShortRule(Task.Repeat);
            string preview = shortRule + " " + stamp;
            StyleDate(date, p, stamp.Length > 5 || preview.Length > 13 ? stamp : preview, null, false);
            date.FontFamily = Ui.InterfaceFont;
            date.ToolTip = rule + " · 查看 " + Planner.FormatDate(next.Value, "yyyy.M.d");
            AutomationProperties.SetName(date, "查看下次重复 " + Planner.DateKey(next.Value) + "：" + Task.Text);
        }

        public void BeginEdit() { owner.EditTask(Task, titleButton); }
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
        internal void ReleaseDrag() { if (handle.IsMouseCaptured) handle.ReleaseMouseCapture(); }
    }
}
