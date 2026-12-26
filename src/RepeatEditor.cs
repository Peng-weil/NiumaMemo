using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace LightNote
{
    // Reused by the composer, the confirmation dialog and already saved tasks.
    // Editing this panel never mutates the source. Only Apply returns a rule.
    internal sealed class RepeatEditor : Grid
    {
        static readonly string[] Units = { "daily", "weekly", "monthly", "yearly" };
        const string Week = "一二三四五六日";
        readonly Palette colors;
        readonly DateTime anchor, from;
        readonly PlannerTask existing;
        readonly Action<string> accept;
        internal readonly TextBox Interval;
        readonly Button minus, plus, apply;
        readonly Button[] units = new Button[4], weekdays = new Button[7];
        readonly StackPanel weekPanel;
        readonly Button resetDays;
        readonly RepeatBasis basis;
        readonly UniformGrid preview;
        readonly TextBlock status;
        string unit, days, result;
        bool explicitDays, after;
        string AnchorDay { get { return ((char)('1' + ((int)anchor.DayOfWeek + 6) % 7)).ToString(); } }

        internal RepeatEditor(Palette p, string current, DateTime start, DateTime selectedDay,
            PlannerTask existing, Action<string> accept, Action cancel)
        {
            colors = p; anchor = start.Date; this.existing = existing; this.accept = accept;
            from = existing == null || selectedDay < anchor ? anchor : selectedDay.Date;
            var rule = RepeatRule.Parse(current ?? "weekly");
            unit = rule.Unit;
            after = rule.AfterCompletion;
            explicitDays = rule.Days.Length != 0;
            days = explicitDays ? rule.Days : AnchorDay;
            Margin = new Thickness(14, 8, 14, 10);
            Resources["ButtonRadius"] = new CornerRadius(4);
            var fields = new StackPanel();
            Children.Add(fields);
            var header = new DockPanel();
            var close = Ui.IconButton("close", "关闭自定义重复", p.Muted, cancel);
            DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
            var title = Ui.Text("自定义重复", 15, p.Ink);
            title.FontWeight = FontWeights.SemiBold; header.Children.Add(title);
            fields.Children.Add(header);

            var cadence = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            cadence.Children.Add(Ui.Text("每", 13, p.Ink));
            var stepper = new DockPanel();
            minus = Option("−", "减少间隔", () => Step(-1));
            plus = Option("+", "增加间隔", () => Step(1));
            plus.Width = minus.Width = 24;
            plus.FontSize = minus.FontSize = 16;
            DockPanel.SetDock(plus, Dock.Right);
            stepper.Children.Add(minus); stepper.Children.Add(plus);
            Interval = Ui.Input("重复间隔", rule.Interval.ToString(CultureInfo.InvariantCulture), 13, p.Ink);
            Interval.TextAlignment = TextAlignment.Center;
            Interval.ToolTip = "输入 1 到 999 的整数，或按 ↑ ↓ 调整";
            stepper.Children.Add(Interval);
            var box = new Border { Child = stepper, Width = 89, BorderBrush = Ui.Brush(p.Line),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Margin = new Thickness(7, 0, 8, 0) };
            Interval.GotKeyboardFocus += delegate { box.BorderBrush = Ui.Brush(p.Accent); };
            Interval.LostKeyboardFocus += delegate { box.BorderBrush = Ui.Brush(p.Line); };
            cadence.Children.Add(box);
            var options = new UniformGrid { Rows = 1, Columns = 4 };
            for (int i = 0; i < units.Length; i++)
            {
                string label = "天周月年"[i].ToString(), key = Units[i];
                units[i] = Option(label, "按" + label + "重复", delegate { unit = key; Refresh(); });
                options.Children.Add(units[i]);
            }
            cadence.Children.Add(options); fields.Children.Add(cadence);

            weekPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            var weekTitle = new DockPanel { Height = 22 };
            resetDays = Ui.Button("随开始日", "取消指定星期", delegate { explicitDays = false; days = AnchorDay; Refresh(); });
            resetDays.ToolTip = "按开始日所在的星期重复，也可改为按完成日计算";
            resetDays.Foreground = Ui.Brush(p.Accent); resetDays.FontSize = 11.5;
            resetDays.MinHeight = 20; resetDays.Padding = new Thickness(4, 0, 4, 0);
            DockPanel.SetDock(resetDays, Dock.Right); weekTitle.Children.Add(resetDays);
            var hint = Ui.Text("重复日（可多选）", 11.5, p.Muted);
            weekTitle.Children.Add(hint); weekPanel.Children.Add(weekTitle);
            var week = new UniformGrid { Rows = 1, Columns = 7, Margin = new Thickness(-2, 0, -2, 0) };
            for (int i = 0; i < weekdays.Length; i++)
            {
                string value = (i + 1).ToString(CultureInfo.InvariantCulture);
                weekdays[i] = Option(Week[i].ToString(), "星期" + Week[i], delegate {
                    days = days.Contains(value) ? days.Replace(value, "") : days + value;
                    explicitDays = true;
                    Refresh();
                });
                week.Children.Add(weekdays[i]);
            }
            weekPanel.Children.Add(week); fields.Children.Add(weekPanel);
            basis = new RepeatBasis(p, delegate(bool useCompletion) {
                after = useCompletion;
                if (after && days.Length == 0) { explicitDays = false; days = AnchorDay; }
                Refresh();
            });
            basis.Margin = new Thickness(0, 6, 0, 0);
            fields.Children.Add(basis);
            status = Ui.Text("", 11.5, p.Muted);
            status.Margin = new Thickness(0, 7, 0, 4);
            AutomationProperties.SetAutomationId(status, "RepeatStatus");
            fields.Children.Add(status);
            // Keep the controls stationary while a number is being replaced,
            // or while the last weekday is cleared and another is selected.
            preview = new UniformGrid { Rows = 1, Columns = 3, MinHeight = 35 };
            AutomationProperties.SetAutomationId(preview, "RepeatPreview");
            fields.Children.Add(preview);
            var footer = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 9, 0, 0) };
            var back = Ui.Button("取消", "取消自定义重复", cancel);
            back.Foreground = Ui.Brush(p.Muted); back.Padding = new Thickness(10, 3, 10, 3);
            footer.Children.Add(back);
            apply = Ui.Button("应用", "应用重复设置", Submit);
            apply.Background = Ui.Brush(p.Accent); apply.Foreground = Ui.Brush(p.Paper);
            apply.Margin = new Thickness(5, 0, 0, 0); apply.Padding = new Thickness(16, 3, 16, 3);
            footer.Children.Add(apply); fields.Children.Add(footer);
            Interval.TextChanged += delegate { Refresh(); };
            Interval.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Up || e.Key == Key.Down) { Step(e.Key == Key.Up ? 1 : -1); e.Handled = true; }
                else if (e.Key == Key.Enter) { e.Handled = true; if (!e.IsRepeat) Submit(); }
            };
            Refresh();
        }

        Button Option(string label, string name, Action click)
        {
            var button = Ui.Button(label, name, click);
            button.Padding = new Thickness(0); button.Margin = new Thickness(2, 0, 2, 0);
            button.Foreground = Ui.Brush(colors.Ink); button.MinHeight = 28;
            return button;
        }
        void Select(Button button, bool selected)
        {
            button.Foreground = Ui.Brush(selected ? colors.Paper : colors.Ink);
            button.Background = Ui.Brush(selected ? colors.Accent : colors.Dot);
            AutomationProperties.SetItemStatus(button, selected ? "已选" : "未选");
        }

        int Count()
        {
            int n;
            return Int32.TryParse(Interval.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
        }
        void Step(int delta)
        {
            int value = Count();
            if ((delta > 0 && value >= 999) || (delta < 0 && value <= 1)) return;
            Interval.Text = Math.Min(999, value + delta).ToString(CultureInfo.InvariantCulture);
            Interval.SelectAll();
        }

        void Refresh()
        {
            int n = Count();
            minus.IsEnabled = n > 1; plus.IsEnabled = n < 999;
            for (int i = 0; i < units.Length; i++) Select(units[i], unit == Units[i]);
            bool fixedDays = unit == "weekly" && explicitDays && days.Length > 0;
            bool relative = after && !fixedDays;
            basis.Set(relative, fixedDays);
            weekPanel.Visibility = unit == "weekly" && !relative ? Visibility.Visible : Visibility.Collapsed;
            resetDays.Visibility = explicitDays ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < weekdays.Length; ++i) Select(weekdays[i], days.IndexOf((char)('1' + i)) >= 0);
            result = RepeatRule.Make(unit, n, fixedDays ? days : "", relative);
            string error = result == null ? "请输入 1 到 999 的整数" :
                unit == "weekly" && !relative && days.Length == 0 ? "请至少选一个重复日" : null;
            preview.Children.Clear();
            preview.Columns = relative ? 1 : 3;
            string summary = "执行预览  ·  从 " + Planner.FormatDate(anchor, "yyyy.M.d") + " 起";
            if (error == null)
            {
                var sample = new PlannerTask { CreatedOn = Planner.DateKey(anchor), Repeat = result,
                    CompletedDays = existing == null ? null : existing.CompletedDays,
                    CompletedFor = existing != null && CompletionDate.SameSchedule(existing, result, anchor)
                        ? existing.CompletedFor : null };
                if (relative)
                {
                    // The next date is conditional until this one is checked.
                    // Never imply that an overdue item has skipped a cycle.
                    var due = Recurrence.Due(sample, DateTime.MaxValue);
                    if (due.HasValue)
                    {
                        summary = "本次计划  " + Planner.FormatDate(due.Value, "yyyy.M.d") +
                            (due < from ? "  ·  已顺延" : "");
                        var tick = due.Value < from ? from : due.Value;
                        var next = Recurrence.After(result, tick);
                        string note = next.HasValue ? "若 " + Planner.FormatDate(tick, "M.d") + " 完成，下次为 " +
                            Planner.FormatDate(next.Value, "yyyy.M.d") : "下次日期超出日历范围";
                        var text = Ui.Text(note, 12, colors.Ink);
                        text.TextWrapping = TextWrapping.Wrap;
                        preview.Children.Add(text);
                    }
                }
                else
                {
                    DateTime cursor = from;
                    for (int i = 0; i < 3; ++i)
                    {
                        DateTime? next = Recurrence.Next(sample, cursor);
                        if (!next.HasValue) break;
                        AddDate(next.Value, i);
                        if (next.Value == DateTime.MaxValue.Date) break;
                        cursor = next.Value.AddDays(1);
                    }
                }
                if (preview.Children.Count == 0) error = "请调整开始日期或重复日";
            }
            status.Text = error ?? summary;
            status.Foreground = Ui.Brush(error == null ? colors.Muted : colors.Key == "dark" ? "#FFA399" : "#A43D33");
            apply.IsEnabled = error == null;
        }

        void AddDate(DateTime date, int index)
        {
            var cell = new StackPanel();
            var stamp = Ui.Text(Planner.FormatDate(date, "yyyy.M.d"), 12, colors.Ink);
            var day = Ui.Text("周" + Week[((int)date.DayOfWeek + 6) % 7], 11, colors.Muted);
            stamp.TextAlignment = day.TextAlignment = TextAlignment.Center;
            cell.Children.Add(stamp); cell.Children.Add(day);
            preview.Children.Add(new Border { Child = cell, BorderBrush = Ui.Brush(colors.Line),
                BorderThickness = new Thickness(index == 0 ? 0 : 1, 0, 0, 0) });
        }

        void Submit()
        {
            if (apply.IsEnabled) accept(result);
        }
    }
}
