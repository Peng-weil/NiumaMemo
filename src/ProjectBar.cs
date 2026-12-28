using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    // Keep the full switcher available even when only a few shortcuts fit.
    internal sealed class ProjectBar : Grid
    {
        readonly NoteWindow owner;
        readonly NoteStore store;
        readonly Button all, more, byDate, byProject;
        readonly Border sort;
        readonly StackPanel strip;
        readonly ScrollViewer viewport;
        readonly TranslateTransform offset = new TranslateTransform();
        readonly Border ghost = new Border { IsHitTestVisible = false, Opacity = 0.82, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        readonly Border insertion = new Border { Width = 2, Height = 18, CornerRadius = new CornerRadius(1),
            IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        readonly DispatcherTimer edge = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        const double LabelWidth = 58;
        Button pressed, target;
        Point origin, grip;
        bool dragging;
        string signature;
        Button active;
        Palette colors;

        public ProjectBar(NoteWindow owner, NoteStore store)
        {
            this.owner = owner; this.store = store;
            Margin = new Thickness(10, 4, 10, 4);
            Height = 26;
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            all = Shortcut(null, "全部");
            Children.Add(all);
            strip = new StackPanel { Orientation = Orientation.Horizontal };
            viewport = new ScrollViewer { Content = strip, Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Grid.SetColumn(viewport, 1); Children.Add(viewport);
            viewport.ScrollChanged += delegate(object sender, ScrollChangedEventArgs e)
            {
                if (e.ViewportWidthChange != 0 || e.ExtentWidthChange != 0) UpdateOverflow();
                if (e.HorizontalChange != 0 && dragging) Track(Mouse.GetPosition(this));
            };
            PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
            {
                if (viewport.ScrollableWidth <= 0 || e.Delta == 0) return;
                viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset - Math.Sign(e.Delta) * 74);
                e.Handled = true;
            };
            more = Ui.Button("", "筛选与管理项目  Ctrl+P", Open);
            more.MinHeight = 24; more.Width = 24; more.Padding = new Thickness(0);
            more.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(more, 2); Children.Add(more);
            var modes = new StackPanel { Orientation = Orientation.Horizontal };
            byDate = Mode("按日期", false);
            byProject = Mode("按项目", true);
            modes.Children.Add(byDate); modes.Children.Add(byProject);
            sort = new Border { Child = modes, Padding = new Thickness(2), Margin = new Thickness(3, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(5) };
            Grid.SetColumn(sort, 3); Children.Add(sort);
            ghost.RenderTransform = offset;
            AutomationProperties.SetAutomationId(ghost, "ProjectDragPreview");
            Grid.SetColumnSpan(ghost, 4); Children.Add(ghost);
            Grid.SetColumnSpan(insertion, 4); Children.Add(insertion);
            edge.Tick += delegate
            {
                var direction = EdgeDirection(Mouse.GetPosition(this));
                if (direction == 0) edge.Stop();
                else viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset + direction * 12);
            };
            IsVisibleChanged += delegate { if (!IsVisible) CancelPress(); };
        }

        public void Open() { owner.PickProject(owner.Note.ProjectFilter, true, owner.FilterProjects, more); }

        Button Mode(string name, bool projects)
        {
            var button = Ui.Button(name, "全部任务" + name + "排序", delegate { owner.ShowAllBy(projects); });
            button.Resources["ButtonRadius"] = new CornerRadius(3);
            button.FontSize = 11.5;
            button.MinHeight = 21; button.Width = 42; button.Padding = new Thickness(0);
            return button;
        }

        void StyleMode(Button button, bool selected, string tip)
        {
            button.Background = selected ? Ui.Brush(colors.Paper) : Brushes.Transparent;
            button.Foreground = Ui.Brush(selected ? colors.Ink : colors.Muted);
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            button.ToolTip = (owner.Note.ManualDeadlineOrder ? "当前为手动排序。点击恢复自动排序。\n" : "") + tip;
            AutomationProperties.SetItemStatus(button, selected ? "已选" : "未选");
        }

        Button Shortcut(string id, string name)
        {
            var button = Ui.Button("", "筛选：" + name, delegate { owner.FilterProjects(id); });
            ToolTipService.SetPlacement(button, System.Windows.Controls.Primitives.PlacementMode.Top);
            bool movable = Project.DefaultId(id) != null;
            button.ToolTip = (id == null ? "查看全部项目" : "只看「" + name + "」的任务") + " · 右键管理项目" +
                (movable ? "\n左右拖动排序并按项目分组 · Ctrl+←/→" : "");
            button.Tag = id; button.Padding = new Thickness(4, 1, 4, 1);
            button.Margin = new Thickness(0, 0, 1, 0); button.MinHeight = 23;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.MouseRightButtonUp += delegate(object sender, System.Windows.Input.MouseButtonEventArgs e) { Open(); e.Handled = true; };
            if (movable) EnableReorder(button, id);
            return button;
        }

        // Capture before ButtonBase so releasing a drag never also applies a filter.
        void EnableReorder(Button button, string id)
        {
            button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (pressed != null || Mouse.Captured != null) return;
                button.Focus();
                if (!button.CaptureMouse()) return;
                BeginPress(button, e.GetPosition(this)); e.Handled = true;
            };
            button.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (pressed != button) return;
                if (e.LeftButton != MouseButtonState.Pressed) CancelPress();
                else Track(e.GetPosition(this));
                e.Handled = true;
            };
            button.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (pressed != button) return;
                Track(e.GetPosition(this));
                var destination = target;
                bool click = !dragging && new Rect(button.RenderSize).Contains(e.GetPosition(button));
                CancelPress(); e.Handled = true;
                if (destination != null) owner.MoveProject(id, (string)destination.Tag);
                else if (click) owner.FilterProjects(id);
            };
            button.LostMouseCapture += delegate { if (pressed == button) CancelPress(); };
            button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (pressed == button && e.Key == Key.Escape) { CancelPress(); e.Handled = true; return; }
                if (Keyboard.Modifiers != ModifierKeys.Control || (e.Key != Key.Left && e.Key != Key.Right)) return;
                var order = ProjectOrder.Ordered(owner.Note, store);
                int index = order.FindIndex(p => p.Id == id);
                int next = index + (e.Key == Key.Left ? -1 : 1);
                e.Handled = true;
                if (index < 0 || next < 0 || next >= order.Count) return;
                owner.MoveProject(id, order[next].Id);
                var moved = strip.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == id);
                if (moved != null && moved.IsVisible) moved.Focus();
            };
        }
        internal void BeginPress(Button button, Point cursor)
        {
            pressed = button; origin = cursor;
            grip = TranslatePoint(cursor, button);
        }
        internal void CancelPress()
        {
            var button = pressed;
            pressed = target = null; dragging = false;
            edge.Stop();
            ghost.Visibility = Visibility.Collapsed; ghost.Child = null;
            insertion.Visibility = Visibility.Collapsed;
            if (button == null) return;
            button.Opacity = 1; button.ClearValue(CursorProperty);
            if (button.IsMouseCaptured) button.ReleaseMouseCapture();
        }
        int EdgeDirection(Point cursor)
        {
            if (!dragging || cursor.Y < -10 || cursor.Y > ActualHeight + 10 ||
                cursor.X < 0 || cursor.X > ActualWidth) return 0;
            double x = TranslatePoint(cursor, viewport).X;
            if (x < 12 && viewport.HorizontalOffset > 0) return -1;
            if (x > viewport.ActualWidth - 12 && viewport.HorizontalOffset < viewport.ScrollableWidth) return 1;
            return 0;
        }
        internal void Track(Point cursor)
        {
            if (pressed == null) return;
            if (!dragging && Math.Abs(cursor.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(cursor.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (!dragging)
            {
                var project = Project.Find(store, (string)pressed.Tag);
                if (project == null) { CancelPress(); return; }
                dragging = true; pressed.Opacity = 0.25; pressed.Cursor = Cursors.SizeWE;
                ghost.Width = pressed.ActualWidth; ghost.Height = pressed.ActualHeight;
                ghost.Background = Ui.Brush(colors.Paper); ghost.BorderBrush = Ui.Brush(colors.Line);
                ghost.Child = Ui.ProjectLabel(project, colors, LabelWidth, null, true);
                ghost.Child.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
                ghost.Visibility = Visibility.Visible;
            }
            offset.X = cursor.X - grip.X; offset.Y = cursor.Y - grip.Y;
            edge.IsEnabled = EdgeDirection(cursor) != 0;
            target = DropTarget(pressed, cursor);
            insertion.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
            if (target == null) return;
            bool after = strip.Children.IndexOf(target) > strip.Children.IndexOf(pressed);
            double x = target.TranslatePoint(new Point(after ? target.ActualWidth : 0, 0), this).X;
            double left = viewport.TranslatePoint(new Point(), this).X;
            insertion.Margin = new Thickness(Math.Max(left, Math.Min(left + viewport.ActualWidth - 2, x - 1)), 0, 0, 0);
        }
        internal Button DropTarget(Button source, Point cursor)
        {
            if (cursor.X < 0 || cursor.X > ActualWidth || cursor.Y < -10 || cursor.Y > ActualHeight + 10) return null;
            double left = viewport.TranslatePoint(new Point(), this).X;
            double right = left + viewport.ActualWidth;
            Button hit = null;
            foreach (Button b in strip.Children)
            {
                if (b.Visibility != Visibility.Visible || (string)b.Tag == Project.Unclassified) continue;
                var x = b.TranslatePoint(new Point(), this).X;
                if (x + b.ActualWidth <= left) continue;
                if (x >= right) break;
                hit = b;
                if (cursor.X <= x + b.ActualWidth) break;
            }
            return hit == source ? null : hit;
        }

        public void Refresh()
        {
            string selected = owner.Note.ProjectFilter;
            var ordered = ProjectOrder.Ordered(owner.Note, store);
            string next = owner.Note.Theme + "|" + selected + "|" + owner.Note.GroupByProject + "|" + owner.Note.ManualDeadlineOrder + "|" +
                String.Join("|", ordered.Select(p => p.Id + ":" + p.Color + ":" + p.Name));
            if (signature == next) return;
            CancelPress();
            signature = next; colors = Palette.Get(owner.Note.Theme);
            insertion.Background = Ui.Brush(colors.Accent);
            strip.Children.Clear(); active = null;
            Decorate(all, null, "全部");
            foreach (var p in ordered)
            {
                Button b = Shortcut(p.Id, p.Name); Decorate(b, p, null);
                strip.Children.Add(b);
            }
            if (selected == Project.Unclassified)
            {
                Button b = Shortcut(Project.Unclassified, Ui.UnclassifiedName);
                Decorate(b, null, Ui.UnclassifiedName);
                strip.Children.Add(b);
            }
            bool automatic = selected == null && !owner.Note.ManualDeadlineOrder;
            bool grouped = ProjectOrder.Grouped(owner.Note, store);
            sort.Background = Ui.Brush(colors.Line);
            byProject.Visibility = ordered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            StyleMode(byDate, automatic && !grouped, "查看全部任务，按截止日期排序。未设日期的任务单独分组。");
            StyleMode(byProject, automatic && grouped, "查看全部任务，按顶部项目顺序分组。组内按截止日期排序。");
            UpdateOverflow();
            if (active != null) active.BringIntoView();
        }

        void Decorate(Button b, Project p, string name)
        {
            bool picked = (string)b.Tag == owner.Note.ProjectFilter;
            // Keep two draggable shortcuts beside the switcher even at minimum width.
            b.Content = Ui.ProjectLabel(p, colors, LabelWidth, name, picked);
            b.Background = picked ? Ui.Brush(colors.Key == "dark" ? "#373739" :
                colors.Key == "slate" ? "#EDEDEB" : colors.Line) : Brushes.Transparent;
            if (picked && b != all) active = b;
        }

        void UpdateOverflow()
        {
            if (colors == null) return;
            bool overflow = viewport.ScrollableWidth > 0;
            more.Content = Ui.Glyph(overflow ? "more" : "down", colors.Muted, 16);
            more.ToolTip = "筛选、新建和管理项目 · Ctrl+P" + (overflow ? "\n滚动鼠标滚轮可横向浏览项目" : "");
        }
    }
}
