using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LightNote
{
    internal static class ArchivePrompts
    {
        // Keep cancellation distinct from choosing the local side of a conflict.
        internal sealed class Prompt : SoftWindow
        {
            internal readonly StackPanel Body = new StackPanel();
            internal readonly StackPanel Actions = new StackPanel {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16, 11, 16, 14)
            };
            internal bool? Selection;
            internal string Secret;
            internal Control InitialFocus;

            internal Prompt(Window owner, string heading, double width)
            {
                Title = "牛马备忘录 · " + heading;
                Width = Math.Min(width, SystemParameters.WorkArea.Width);
                MaxHeight = SystemParameters.WorkArea.Height;
                SizeToContent = SizeToContent.Height;
                ShowInTaskbar = false;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                if (owner != null && owner.IsVisible)
                {
                    Owner = owner;
                    WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                PanelTheme.Surface(Shell);
                Layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Layout.RowDefinitions.Add(new RowDefinition());
                Layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Layout.Children.Add(MakeHeader(heading, Close));
                var page = new ScrollViewer {
                    Content = Body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(16, 0, 16, 0),
                    Focusable = false
                };
                Grid.SetRow(page, 1); Layout.Children.Add(page);
                Grid.SetRow(Actions, 2); Layout.Children.Add(Actions);
                InitialFocus = AddAction("取消", Close, false);
                Loaded += delegate { InitialFocus.Focus(); };
                PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.Key == Key.Escape) { e.Handled = true; Close(); }
                };
            }

            internal Button AddAction(string title, Action action, bool primary)
            {
                Button button = Ui.Button(title, title, action);
                PanelTheme.Compact(button);
                button.Foreground = Ui.Brush(primary ? PanelTheme.Paper : PanelTheme.Muted);
                if (primary)
                {
                    button.Background = Ui.Brush(PanelTheme.Accent);
                    button.Margin = new Thickness(6, 0, 0, 0);
                }
                Actions.Children.Add(button);
                return button;
            }

            internal void Select(bool incoming) { Selection = incoming; Close(); }
        }

        static TextBlock Lines(string value, bool muted)
        {
            var text = Ui.Text(value, muted ? 12 : 13, muted ? PanelTheme.Muted : PanelTheme.Ink);
            text.TextWrapping = TextWrapping.Wrap;
            text.LineHeight = muted ? 18 : 20;
            return text;
        }

        internal static bool Confirm(Window owner, string heading, string details, string action)
        {
            var prompt = ConfirmWindow(owner, heading, details, action);
            prompt.ShowDialog();
            return prompt.Selection == true;
        }

        internal static Prompt ConfirmWindow(Window owner, string heading, string details, string action)
        {
            var prompt = new Prompt(owner, heading, 400);
            prompt.Body.Children.Add(Lines(details, false));
            prompt.AddAction(action, delegate { prompt.Select(true); }, true);
            return prompt;
        }

        internal static bool Choose(Window owner, string subject, string field, string local, string incoming)
        {
            var prompt = ChoiceWindow(owner, subject, field, local, incoming);
            prompt.ShowDialog();
            if (!prompt.Selection.HasValue) throw new OperationCanceledException();
            return prompt.Selection.Value;
        }

        internal static Prompt ChoiceWindow(Window owner, string subject, string field, string local, string incoming)
        {
            var prompt = new Prompt(owner, "保留哪个版本？", 540);
            prompt.Body.Children.Add(Lines(subject, false));
            prompt.Body.Children.Add(Lines(field, true));
            var versions = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            versions.ColumnDefinitions.Add(new ColumnDefinition());
            versions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            versions.ColumnDefinitions.Add(new ColumnDefinition());
            versions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            versions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            versions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddVersion(prompt, versions, false, local);
            AddVersion(prompt, versions, true, incoming);
            prompt.Body.Children.Add(versions);
            return prompt;
        }

        static void AddVersion(Prompt prompt, Grid grid, bool incoming, string value)
        {
            var column = incoming ? 2 : 0;
            string source = incoming ? "随身存档" : "本机";
            var label = Lines(source, true);
            Grid.SetColumn(label, column); grid.Children.Add(label);

            var content = Ui.Input(source + "内容", String.IsNullOrEmpty(value) ? "（空）" : value, 13, PanelTheme.Ink);
            content.IsReadOnly = true;
            content.TextWrapping = TextWrapping.Wrap;
            content.VerticalContentAlignment = VerticalAlignment.Top;
            content.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            content.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            var frame = new Border {
                Background = Brushes.White, BorderBrush = Ui.Brush(PanelTheme.Line), BorderThickness = new Thickness(1),
                Padding = new Thickness(8), CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 4, 0, 7),
                MinHeight = 46, MaxHeight = 210, Child = content
            };
            Grid.SetColumn(frame, column); Grid.SetRow(frame, 1); grid.Children.Add(frame);
            string action = incoming ? "采用存档版本" : "保留本机版本";
            var button = Ui.Button(action, action, delegate { prompt.Select(incoming); });
            PanelTheme.Compact(button);
            button.BorderBrush = Ui.Brush(PanelTheme.Line);
            button.Foreground = Ui.Brush(PanelTheme.Ink);
            Grid.SetColumn(button, column); Grid.SetRow(button, 2); grid.Children.Add(button);
        }

        internal static string Password(Window owner, bool creating, string fileName)
        {
            var prompt = PasswordWindow(owner, creating, fileName);
            prompt.ShowDialog();
            string result = prompt.Secret;
            prompt.Secret = null;
            return result;
        }

        static PasswordBox PasswordField(Panel body, string title)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Lines(title, false));
            var input = new PasswordBox {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center, Foreground = Ui.Brush(PanelTheme.Ink)
            };
            AutomationProperties.SetName(input, title);
            var frame = new Border {
                Height = 30, BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(PanelTheme.Line),
                CornerRadius = new CornerRadius(5), Background = Brushes.White,
                Padding = new Thickness(7, 0, 7, 0), Child = input
            };
            input.GotKeyboardFocus += delegate { frame.BorderBrush = Ui.Brush(PanelTheme.Accent); };
            input.LostKeyboardFocus += delegate { frame.BorderBrush = Ui.Brush(PanelTheme.Line); };
            Grid.SetColumn(frame, 1); row.Children.Add(frame);
            body.Children.Add(row);
            return input;
        }

        internal static Prompt PasswordWindow(Window owner, bool creating, string fileName)
        {
            var prompt = new Prompt(owner, creating ? "设置存档密码（可选）" : "解锁存档", 390);
            prompt.Body.Children.Add(Lines(fileName, false));
            if (creating)
                prompt.Body.Children.Add(Lines("两栏留空可不加密。密码仅保护存档文件，忘记后无法找回。", true));
            var first = PasswordField(prompt.Body, "存档密码");
            var again = creating ? PasswordField(prompt.Body, "确认密码") : null;
            prompt.InitialFocus = first;
            var error = Lines("", true);
            error.Visibility = Visibility.Collapsed;
            error.Foreground = Ui.Brush("#A33D32");
            error.Margin = new Thickness(0, 6, 0, 0);
            prompt.Body.Children.Add(error);

            var accept = prompt.AddAction("解锁", delegate {
                string value = first.Password;
                if (creating && again.Password != value)
                {
                    error.Text = "两次输入的密码不一致。";
                    error.Visibility = Visibility.Visible;
                    again.Focus(); again.SelectAll();
                    return;
                }
                if (!creating && value.Length == 0) return;
                prompt.Secret = value;
                prompt.Close();
            }, true);
            Action refresh = delegate {
                error.Visibility = Visibility.Collapsed;
                bool entered;
                using (var value = first.SecurePassword) entered = value.Length > 0;
                if (creating)
                {
                    using (var value = again.SecurePassword) entered |= value.Length > 0;
                    string label = entered ? "加密并继续" : "不加密，继续";
                    accept.Content = label;
                    AutomationProperties.SetName(accept, label);
                }
                accept.IsEnabled = creating || entered;
                accept.IsDefault = entered;
            };
            first.PasswordChanged += delegate { refresh(); };
            if (creating)
            {
                again.PasswordChanged += delegate { refresh(); };
                first.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.Key == Key.Enter) { e.Handled = true; again.Focus(); }
                };
            }
            prompt.Closed += delegate { first.Clear(); if (creating) again.Clear(); };
            refresh();
            return prompt;
        }
    }
}
