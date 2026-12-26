using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace LightNote
{
    public sealed class CompactMenu : SoftWindow
    {
        static CompactMenu current;
        readonly StackPanel rows = Ui.MenuRows();
        Button first;
        public CompactMenu() : base(false, menu: true)
        {
            Title = "牛马备忘录 · 菜单"; Width = 202; SizeToContent = SizeToContent.Height; ShowInTaskbar = false; Topmost = true;
            PanelTheme.Surface(Shell); Shell.Child = rows;
            KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Cycle);
            Deactivated += delegate { if (IsVisible) Close(); };
            Closed += delegate { if (current == this) current = null; };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    UIElement focus = Keyboard.FocusedElement as UIElement;
                    if (focus == null || !IsKeyboardFocusWithin) focus = rows;
                    focus.MoveFocus(new TraversalRequest(e.Key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
                    e.Handled = true;
                }
            };
        }
        public void Add(string label, string icon, Action action, string shortcut = null)
        {
            Button button = Ui.Button("", label, delegate { Close(); Dispatcher.BeginInvoke(new Action(action)); });
            PanelTheme.Compact(button); button.Height = 27; button.Padding = new Thickness(8, 1, 8, 1); button.ToolTip = null;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23) }); row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement glyph = Ui.Glyph(icon, icon == "plus" ? PanelTheme.Accent : PanelTheme.Muted, 14);
            glyph.HorizontalAlignment = HorizontalAlignment.Left; glyph.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(glyph);
            TextBlock text = Ui.Text(label, 12, PanelTheme.Ink); text.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(text, 1); row.Children.Add(text);
            if (!String.IsNullOrEmpty(shortcut))
            {
                TextBlock key = Ui.Text(shortcut, 10.5, PanelTheme.Muted); key.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(key, 2); row.Children.Add(key);
            }
            button.MouseEnter += delegate { if (IsActive) button.Focus(); };
            button.GotKeyboardFocus += delegate { button.Background = Ui.Brush(PanelTheme.Tint); text.Foreground = Ui.Brush(PanelTheme.Accent); };
            button.LostKeyboardFocus += delegate { button.Background = Brushes.Transparent; text.Foreground = Ui.Brush(PanelTheme.Ink); };
            button.Content = row; rows.Children.Add(button); if (first == null) first = button;
        }
        public void Separator() { rows.Children.Add(new Border { Height = 1, Background = Ui.Brush(PanelTheme.Line), Margin = new Thickness(8, 3, 8, 3) }); }
        public void ShowAtCursor() { System.Drawing.Point point = Forms.Control.MousePosition; ShowAtPixels(point.X, point.Y); }
        public void ShowBy(FrameworkElement anchor)
        {
            Point point = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
            Place(point.X, point.Y + 2, Anchor.Button);
        }
        enum Anchor { Pointer, Button, Tray }
        public void ShowAtPixels(double x, double y) { Place(x, y, Anchor.Pointer); }
        internal void ShowForTray(System.Drawing.Point click) { Place(click.X, click.Y, Anchor.Tray); }

        // Use the visible border for alignment. The transparent window also includes the shadow.
        internal static Point TrayOrigin(Point click, Rect work, Size window, Thickness shadow)
        {
            const double gap = 2;
            double width = window.Width - shadow.Left - shadow.Right;
            double height = window.Height - shadow.Top - shadow.Bottom;
            double left = click.X - width / 2;
            double top = click.Y - height - gap;
            if (click.X < work.Left || click.X >= work.Right)
            {
                left = click.X < work.Left ? work.Left + gap : work.Right - width - gap;
                top = click.Y - height / 2;
            }
            else if (top < work.Top + gap)
            {
                // Top taskbar, or a click near the top of the hidden-icons flyout.
                top = click.Y + gap;
            }
            left = Math.Max(work.Left + gap, Math.Min(left, work.Right - width - gap));
            top = Math.Max(work.Top + gap, Math.Min(top, work.Bottom - height - gap));
            return new Point(left - shadow.Left, top - shadow.Top);
        }

        void Place(double x, double y, Anchor anchor)
        {
            if (current != null && current != this) current.Close(); current = this;
            var bounds = Forms.Screen.FromPoint(new System.Drawing.Point((int)x, (int)y)).WorkingArea;
            var handle = new WindowInteropHelper(this).EnsureHandle();
            var fromPixels = HwndSource.FromHwnd(handle).CompositionTarget.TransformFromDevice;
            var click = fromPixels.Transform(new Point(x, y));
            var work = new Rect(fromPixels.Transform(new Point(bounds.Left, bounds.Top)),
                fromPixels.Transform(new Point(bounds.Right, bounds.Bottom)));
            var root = (FrameworkElement)Content;
            root.Measure(new Size(Width, Double.PositiveInfinity));
            double height = root.DesiredSize.Height;
            if (anchor == Anchor.Tray)
            {
                var point = TrayOrigin(click, work, new Size(Width, height), Shell.Margin);
                Left = point.X; Top = point.Y;
            }
            else
            {
                double left = click.X - (anchor == Anchor.Button ? Width - Shell.Margin.Right : Shell.Margin.Left);
                Left = Math.Max(work.Left, Math.Min(left, work.Right - Width));
                Top = Math.Max(work.Top, Math.Min(click.Y - Shell.Margin.Top, work.Bottom - height));
            }
            Show(); Activate(); if (first != null) first.Focus();
        }
    }
}
