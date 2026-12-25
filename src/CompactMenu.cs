using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace LightNote
{
    public sealed class CompactMenu : SoftWindow
    {
        static CompactMenu current;
        readonly StackPanel rows = new StackPanel { Margin = new Thickness(4) };
        Button first;
        public CompactMenu()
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
            PanelTheme.Compact(button); button.Height = 29; button.ToolTip = null;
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
            Place(point.X, point.Y + 2, true);
        }
        public void ShowAtPixels(double x, double y) { Place(x, y, false); }
        void Place(double x, double y, bool alignRight)
        {
            if (current != null && current != this) current.Close(); current = this;
            double scale; using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = graphics.DpiX / 96.0;
            System.Drawing.Rectangle work = Forms.Screen.FromPoint(new System.Drawing.Point((int)x, (int)y)).WorkingArea;
            FrameworkElement root = (FrameworkElement)Content; root.Measure(new Size(Width, Double.PositiveInfinity)); double height = root.DesiredSize.Height;
            double left = x / scale - (alignRight ? Width - Shell.Margin.Right : Shell.Margin.Left);
            Left = Math.Max(work.Left / scale, Math.Min(left, work.Right / scale - Width));
            Top = Math.Max(work.Top / scale, Math.Min(y / scale - Shell.Margin.Top, work.Bottom / scale - height));
            Show(); Activate(); if (first != null) first.Focus();
        }
    }
}
