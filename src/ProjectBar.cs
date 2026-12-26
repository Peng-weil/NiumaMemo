using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LightNote
{
    // Keep the full switcher available even when only a few shortcuts fit.
    internal sealed class ProjectBar : Grid
    {
        readonly NoteWindow owner;
        readonly NoteStore store;
        readonly Button all, more;
        readonly StackPanel strip;
        readonly Border insertion = new Border { Width = 2, Height = 18, CornerRadius = new CornerRadius(1),
            IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        Button pressed, target;
        Point origin;
        bool dragging;
        readonly Dictionary<Button, double> widths = new Dictionary<Button, double>();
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
            all = Shortcut(null, "全部");
            Children.Add(all);
            strip = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true };
            Grid.SetColumn(strip, 1); Children.Add(strip);
            more = Ui.Button("", "筛选与管理项目  Ctrl+P", Open);
            more.MinHeight = 24; more.Width = 56; more.Padding = new Thickness(1);
            more.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(more, 2); Children.Add(more);
            Grid.SetColumnSpan(insertion, 3); Children.Add(insertion);
            IsVisibleChanged += delegate { if (!IsVisible) CancelPress(); };
            SizeChanged += delegate { Fit(); };
        }

        public void Open() { owner.PickProject(owner.Note.ProjectFilter, true, owner.FilterProjects, more); }

        Button Shortcut(string id, string name)
        {
            var button = Ui.Button("", "筛选：" + name, delegate { owner.FilterProjects(id); });
            ToolTipService.SetPlacement(button, System.Windows.Controls.Primitives.PlacementMode.Top);
            bool movable = Project.DefaultId(id) != null;
            button.ToolTip = (id == null ? "查看全部项目" : "只看「" + name + "」的任务") + " · 右键管理项目" +
                (movable ? "\n左右拖动排序并按项目分组 · Ctrl+←/→" : "");
            button.Tag = id; button.Padding = new Thickness(6, 1, 6, 1);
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
                pressed = button; origin = e.GetPosition(this); e.Handled = true;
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
        void CancelPress()
        {
            var button = pressed;
            pressed = target = null; dragging = false;
            insertion.Visibility = Visibility.Collapsed;
            if (button == null) return;
            button.Opacity = 1; button.ClearValue(CursorProperty);
            if (button.IsMouseCaptured) button.ReleaseMouseCapture();
        }
        void Track(Point cursor)
        {
            if (!dragging && Math.Abs(cursor.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(cursor.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragging = true; pressed.Opacity = 0.55; pressed.Cursor = Cursors.SizeWE;
            target = DropTarget(pressed, cursor);
            insertion.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
            if (target == null) return;
            bool after = strip.Children.IndexOf(target) > strip.Children.IndexOf(pressed);
            double x = target.TranslatePoint(new Point(after ? target.ActualWidth : 0, 0), this).X;
            insertion.Margin = new Thickness(Math.Max(0, x - 1), 0, 0, 0);
        }
        internal Button DropTarget(Button source, Point cursor)
        {
            if (cursor.X < 0 || cursor.X > ActualWidth || cursor.Y < -10 || cursor.Y > ActualHeight + 10) return null;
            Button hit = null;
            foreach (Button b in strip.Children)
            {
                if (b.Visibility != Visibility.Visible || (string)b.Tag == Project.Unclassified) continue;
                hit = b;
                if (cursor.X <= b.TranslatePoint(new Point(b.ActualWidth, 0), this).X) break;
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
            widths.Clear(); strip.Children.Clear(); active = null;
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
            Fit();
        }

        void Decorate(Button b, Project p, string name)
        {
            bool picked = (string)b.Tag == owner.Note.ProjectFilter;
            // Keep two draggable shortcuts beside the switcher even at minimum width.
            b.Content = Ui.ProjectLabel(p, colors, 71, name, picked);
            b.Background = picked ? Ui.Brush(colors.Key == "dark" ? "#373739" :
                colors.Key == "slate" ? "#EDEDEB" : colors.Line) : Brushes.Transparent;
            b.Measure(new Size(Double.PositiveInfinity, 26));
            widths[b] = b.DesiredSize.Width;
            if (picked && b != all) active = b;
        }

        void Fit()
        {
            if (colors == null || !widths.ContainsKey(all)) return;
            double width = (ActualWidth > 0 ? ActualWidth : owner.Width - 20) - 2;
            more.Width = widths.Values.Sum() + 56 > width ? 80 : 56;
            double available = width - more.Width - widths[all];
            if (active != null) available -= widths[active];
            int hidden = 0;
            foreach (Button b in strip.Children)
            {
                bool fits = b == active || widths[b] <= available;
                b.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
                if (fits && b != active) available -= widths[b];
                if (!fits) ++hidden;
            }
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            string group = ProjectOrder.Grouped(owner.Note, store) ? "按项目" : owner.Note.ManualDeadlineOrder ? "手动" : "按时间";
            string hint = hidden > 0 ? "另有 " + hidden + " 个项目 · " : "";
            more.ToolTip = hint + "筛选、分组和管理项目 · Ctrl+P\n拖动顶部项目，可按项目顺序分组";
            if (owner.Note.ManualDeadlineOrder)
                more.ToolTip = hint + "已手动排序，重新选择「按项目」或「按时间」可恢复组内按截止日期排序";
            if (hidden > 0) content.Children.Add(Ui.Text((hidden < 100 ? "+" + hidden : "…") + "  ", 11, colors.Muted));
            content.Children.Add(Ui.Text(group, 11.5, colors.Muted));
            content.Children.Add(Ui.Glyph("down", colors.Muted, 12));
            more.Content = content;
        }
    }
}
