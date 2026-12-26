using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    // Keep the entire edit detached until Save. A hidden tag still belongs to the task.
    internal sealed class TagEditor : Grid
    {
        sealed class Entry
        {
            internal Grid Row;
            internal MemoTag Original;
            internal CheckBox Visible;
            internal TextBox Text;
            internal Button Time, Node, Remove;
            internal string Kind;
        }

        readonly Palette palette;
        readonly Action<List<MemoTag>> save;
        readonly List<Entry> entries = new List<Entry>();
        readonly StackPanel list = new StackPanel();
        readonly ScrollViewer viewport;
        readonly TextBlock message, empty;
        readonly Button add, apply;
        const string Hint = "勾选要显示的标签。编辑标签不会改动截止日期。";
        const int Limit = 12;

        internal TagEditor(Palette p, List<MemoTag> tags, Action<List<MemoTag>> save, Action close)
        {
            palette = p;
            this.save = save;
            Margin = new Thickness(12, 8, 12, 11);
            for (int i = 0; i < 4; ++i) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new Grid();
            var title = Ui.Text("任务标签", 14, p.Ink);
            title.FontWeight = FontWeights.SemiBold;
            head.Children.Add(title);
            var dismiss = Ui.IconButton("close", "关闭标签编辑", p.Muted, close);
            dismiss.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(dismiss);
            Children.Add(head);

            message = Ui.Text(Hint, 11.5, p.Muted);
            message.TextWrapping = TextWrapping.Wrap;
            message.Margin = new Thickness(0, 1, 0, 6);
            AutomationProperties.SetAutomationId(message, "TagHelp");
            SetRow(message, 1); Children.Add(message);

            empty = Ui.Text("暂无标签", 12, p.Muted);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Height = 34;
            list.Children.Add(empty);
            viewport = new ScrollViewer { Content = list, MaxHeight = 136, Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            SetRow(viewport, 2); Children.Add(viewport);

            var actions = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            add = Ui.Button("", "添加标签", Add);
            var caption = new StackPanel { Orientation = Orientation.Horizontal };
            caption.Children.Add(Ui.Glyph("plus", p.Accent, 14));
            caption.Children.Add(Ui.Text(" 添加标签", 12.5, p.Accent));
            add.Content = caption;
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Padding = new Thickness(2, 3, 5, 3);
            ToolTipService.SetShowOnDisabled(add, true);
            actions.Children.Add(add);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("取消", "取消标签编辑", close);
            cancel.Foreground = Ui.Brush(p.Muted); cancel.ToolTip = "放弃本次修改 · Esc";
            cancel.Padding = new Thickness(10, 3, 10, 3);
            buttons.Children.Add(cancel);
            apply = Ui.Button("保存", "保存标签", Save);
            apply.Padding = new Thickness(15, 3, 15, 3);
            apply.Background = Ui.Brush(p.Accent); apply.Foreground = Ui.Brush(p.Paper);
            apply.ToolTip = "保存标签 · Ctrl+Enter";
            apply.Margin = new Thickness(4, 0, 0, 0);
            buttons.Children.Add(apply); actions.Children.Add(buttons);
            SetRow(actions, 3); Children.Add(actions);
            foreach (var tag in tags ?? new List<MemoTag>()) Append(tag);
            if (entries.Count == 0) Append(new MemoTag("node", ""));
            Refresh();
            Loaded += delegate { if (entries.Count > 0) FocusEntry(entries[0].Text); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
                e.Handled = true;
                if (!e.IsRepeat) Save();
            };
        }

        internal void FitInto(double available)
        {
            viewport.MaxHeight = 34 * Math.Max(1, Math.Min(8, Math.Floor((available - 132) / 34)));
        }

        void FocusEntry(FrameworkElement control)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                if (!control.IsVisible) return;
                control.Focus(); control.BringIntoView();
                var field = control as TextBox;
                if (field != null) field.SelectAll();
            }));
        }

        void Add()
        {
            if (entries.Count >= Limit) return;
            var blank = entries.FirstOrDefault(e => String.IsNullOrWhiteSpace(e.Text.Text));
            if (blank == null)
            {
                Append(new MemoTag("node", ""));
                Refresh();
                blank = entries.Last();
            }
            FocusEntry(blank.Text);
        }

        void Remove(Entry e)
        {
            int i = entries.IndexOf(e);
            list.Children.Remove(e.Row);
            entries.RemoveAt(i);
            Refresh();
            if (entries.Count == 0) FocusEntry(add);
            else FocusEntry(entries[Math.Min(i, entries.Count - 1)].Text);
        }

        void Refresh()
        {
            Status();
            empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            add.IsEnabled = entries.Count < Limit;
            add.ToolTip = add.IsEnabled ? "添加时间或节点标签" : "每条任务最多 12 个标签";
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                AutomationProperties.SetName(e.Visible, "显示标签 " + (i + 1));
                AutomationProperties.SetName(e.Text, "标签名称 " + (i + 1));
                AutomationProperties.SetName(e.Time, "时间标签 " + (i + 1));
                AutomationProperties.SetName(e.Node, "节点标签 " + (i + 1));
                AutomationProperties.SetName(e.Remove, "删除标签 " + (i + 1));
            }
        }

        void Status(string error = null)
        {
            message.Text = error ?? Hint;
            message.Foreground = Ui.Brush(error == null ? palette.Muted : palette.Key == "dark" ? "#FFA399" : "#A43D33");
        }

        void Append(MemoTag tag)
        {
            var p = palette;
            var e = new Entry { Row = new Grid { Height = 34 }, Original = tag.Copy() };
            var row = e.Row;
            foreach (int width in new[] { 26, 0, 82, 26 })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ?
                    new GridLength(1, GridUnitType.Star) : new GridLength(width) });
            e.Visible = new CheckBox { IsChecked = !tag.Hidden, Foreground = Ui.Brush(p.Accent),
                Background = Ui.Brush(p.Paper), BorderBrush = Ui.Brush(p.Muted), VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "在任务旁显示此标签，取消勾选即可隐藏" };
            row.Children.Add(e.Visible);

            e.Text = Ui.Input("", tag.Text ?? "", 12.5, p.Ink);
            var hint = Ui.Text("标签名称", 12, p.Muted);
            hint.IsHitTestVisible = false;
            var content = new Grid(); content.Children.Add(e.Text); content.Children.Add(hint);
            var field = new Border { Height = 28, Child = content, CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(p.Line),
                Padding = new Thickness(7, 0, 7, 0), Background = Ui.Brush(p.Key == "dark" ? "#272729" : "#FFFFFF") };
            Action update = delegate {
                hint.Visibility = e.Text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                e.Text.Foreground = Ui.Brush(e.Visible.IsChecked == true || e.Text.IsKeyboardFocused ? p.Ink : p.Muted);
                field.BorderBrush = Ui.Brush(e.Text.IsKeyboardFocused ? p.Muted : p.Line);
            };
            e.Text.TextChanged += delegate { update(); Status(); };
            e.Text.GotKeyboardFocus += delegate { update(); };
            e.Text.LostKeyboardFocus += delegate { update(); };
            e.Visible.Checked += delegate { update(); };
            e.Visible.Unchecked += delegate { update(); };
            e.Text.PreviewKeyDown += delegate(object sender, KeyEventArgs key) {
                if (key.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
                key.Handled = true;
                int next = entries.IndexOf(e) + 1;
                if (!key.IsRepeat && next < entries.Count) FocusEntry(entries[next].Text);
            };
            update();
            SetColumn(field, 1); row.Children.Add(field);

            var segment = new Grid { Height = 26 };
            segment.ColumnDefinitions.Add(new ColumnDefinition());
            segment.ColumnDefinitions.Add(new ColumnDefinition());
            e.Time = Ui.Button("时间", "", delegate { Choose(e, "time"); });
            e.Node = Ui.Button("节点", "", delegate { Choose(e, "node"); });
            e.Time.ToolTip = "时间标签，如春节前"; e.Node.ToolTip = "节点标签，如验收评审";
            foreach (var button in new[] { e.Time, e.Node })
            {
                button.FontSize = 11.5; button.MinHeight = 22;
                button.Padding = new Thickness(1); button.Margin = new Thickness(2);
                segment.Children.Add(button);
            }
            SetColumn(e.Node, 1);
            var rail = new Border { Background = Ui.Brush(p.Line), CornerRadius = new CornerRadius(5),
                Child = segment, Height = 26, Margin = new Thickness(6, 0, 0, 0) };
            SetColumn(rail, 2); row.Children.Add(rail);
            Choose(e, tag.Kind);
            e.Remove = Ui.IconButton("close", "删除标签", p.Muted, delegate { Remove(e); });
            e.Remove.ToolTip = "移除标签，保存后生效";
            SetColumn(e.Remove, 3); row.Children.Add(e.Remove);
            entries.Add(e); list.Children.Add(row);
        }

        void Choose(Entry e, string kind)
        {
            e.Kind = kind;
            foreach (var item in new[] { e.Time, e.Node })
            {
                bool selected = (item == e.Time) == (kind == "time");
                item.Background = selected ? Ui.Brush(palette.Paper) : Brushes.Transparent;
                item.Foreground = Ui.Brush(selected ? palette.Ink : palette.Muted);
                item.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                AutomationProperties.SetItemStatus(item, selected ? "已选择" : "未选择");
            }
            Status();
        }

        void Save()
        {
            var result = new List<MemoTag>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (entries.Count > Limit) { Status("每条任务最多 12 个标签"); return; }
            foreach (var e in entries)
            {
                string name = e.Text.Text.Trim();
                string error = name.Length == 0 ? "请输入标签名称，或移除空行" :
                    e.Text.Text.Any(Char.IsControl) ? "标签名称不能包含换行或控制字符" :
                    StringInfo.ParseCombiningCharacters(name).Length > 32 ? "标签名称最多 32 个字" :
                    !seen.Add(e.Kind + ":" + name) ? "同类标签不能重名，请修改或移除重复项" : null;
                if (error != null) { Status(error); FocusEntry(e.Text); return; }
                var item = new MemoTag(e.Kind, name) { Hidden = e.Visible.IsChecked != true };
                if (name == e.Original.Text && e.Kind == e.Original.Kind) item.LinkedDue = e.Original.LinkedDue;
                result.Add(item);
                if (!MemoTag.Valid(result)) { Status("请检查标签名称，移除特殊格式或过长内容"); FocusEntry(e.Text); return; }
            }
            save(result);
        }
    }
}
