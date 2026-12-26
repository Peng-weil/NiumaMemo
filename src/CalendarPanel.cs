using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    public sealed class CalendarPanel : Grid
    {
        readonly NoteStore store;
        readonly Note owner;
        readonly Palette colors;
        readonly bool deadline, startMode, completion;
        readonly Func<DateTime, string> completionError, completionPreview;
        readonly DateTime reference;
        readonly Action<DateTime?> choose;
        readonly Grid dates = new Grid();
        readonly Button monthLabel, previous, next, apply;
        readonly TextBox typed;
        readonly TextBlock status, placeholder;
        readonly Border input;
        DateTime month;
        DateTime? selected, focusedDate;
        string entryMessage;
        bool entryError;
        static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

        public CalendarPanel(NoteStore store, Palette colors, DateTime initial, string title, bool canClear,
                             Action<DateTime?> choose, Action close)
            : this(store, colors, initial, title, canClear, choose, close, true) { }

        public CalendarPanel(NoteStore store, Palette colors, DateTime initial, string title, bool canClear,
                             Action<DateTime?> choose, Action close, bool hasSelection, Note owner = null,
                             DateTime? schedulingDay = null, bool scheduleStart = false, DateTime? completionToday = null,
                             Func<DateTime, string> completionError = null, Func<DateTime, string> completionPreview = null)
        {
            this.store = store;
            this.owner = owner;
            this.colors = colors;
            this.choose = choose;
            completion = completionToday.HasValue;
            this.completionError = completionError;
            this.completionPreview = completionPreview;
            if (completion) canClear = false;
            deadline = !completion && (canClear || scheduleStart);
            startMode = scheduleStart;
            // Use the same day as task recognition for shortcuts, preview and
            // submit. The top-level calendar always navigates from real today.
            reference = completion ? completionToday.Value.Date :
                deadline && schedulingDay.HasValue ? schedulingDay.Value.Date : DateTime.Today;
            if (completion && initial.Date > reference) initial = reference;
            bool relative = !completion && reference != DateTime.Today;
            selected = hasSelection ? initial.Date : (DateTime?)null;
            // A month-only deadline opens that month without selecting a day.
            month = FirstOfMonth(initial);
            Margin = new Thickness(12, 6, 12, 8);
            Height = 338;
            foreach (int size in new[] { 31, 35, 33, 21, 158, 38, 22 })
                RowDefinitions.Add(new RowDefinition { Height = new GridLength(size) });

            Grid header = Columns(1);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock name = Ui.Text(title, 14, colors.Ink);
            name.FontWeight = FontWeights.SemiBold;
            header.Children.Add(name);
            if (completion)
            {
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.ToolTip = title;
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var hint = Ui.Text("点选日期即保存", 11, colors.Muted);
                hint.Margin = new Thickness(4, 0, 5, 0);
                Add(header, hint, 0, 1);
            }
            if (relative)
            {
                var basis = Ui.Text("按 " + Planner.FormatDate(reference, "yyyy.M.d") + " 计算", 11, colors.Muted);
                basis.HorizontalAlignment = HorizontalAlignment.Right;
                basis.Margin = new Thickness(0, 0, 6, 0);
                basis.ToolTip = "相对日期和未写年份的月日从所选任务日算起";
                header.Children.Add(basis);
            }
            Add(header, Ui.IconButton("close", "关闭日期选择", colors.Muted, close), 0, header.ColumnDefinitions.Count - 1);
            Children.Add(header);

            Grid shortcuts = Columns(canClear ? 4 : 3);
            AddShortcut(shortcuts, 0, relative ? "当天" : "今天", "今天");
            AddShortcut(shortcuts, 1, completion ? "昨天" : relative ? "次日" : "明天", completion ? "昨天" : "明天");
            AddShortcut(shortcuts, 2, completion ? "前天" : "下周一", completion ? "前天" : "下周一");
            if (canClear) AddShortcut(shortcuts, 3, "无截止", null);
            Add(this, shortcuts, 1, 0);

            Grid navigation = new Grid();
            foreach (int size in new[] { 34, 0, 34 })
                navigation.ColumnDefinitions.Add(new ColumnDefinition { Width = size == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(size) });
            previous = FlatButton("‹", "上个月", delegate { MoveMonth(-1); });
            next = FlatButton("›", "下个月", delegate { MoveMonth(1); });
            previous.FontSize = next.FontSize = 19;
            monthLabel = FlatButton("", "回到本月", delegate { month = FirstOfMonth(completion ? reference : DateTime.Today); Refresh(); });
            monthLabel.FontWeight = FontWeights.SemiBold;
            monthLabel.FontSize = 13;
            Add(navigation, previous, 0, 0);
            Add(navigation, monthLabel, 0, 1);
            Add(navigation, next, 0, 2);
            Add(this, navigation, 2, 0);

            Grid weekdays = Columns(7);
            for (int i = 0; i < 7; i++)
            {
                TextBlock nameOfDay = Ui.Text("一二三四五六日"[i].ToString(), 11, i < 5 ? colors.Muted : colors.Accent);
                nameOfDay.HorizontalAlignment = HorizontalAlignment.Center;
                Add(weekdays, nameOfDay, 0, i);
                dates.ColumnDefinitions.Add(new ColumnDefinition());
            }
            for (int i = 0; i < 6; i++) dates.RowDefinitions.Add(new RowDefinition());
            KeyboardNavigation.SetTabNavigation(dates, KeyboardNavigationMode.Once);
            dates.PreviewKeyDown += OnCalendarKey;
            Add(this, weekdays, 3, 0);
            Add(this, dates, 4, 0);

            Grid entry = Columns(1);
            entry.Margin = new Thickness(0, 6, 0, 1);
            entry.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            input = new Border
            {
                CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 0, 9, 0),
                BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 7, 0)
            };
            Grid field = new Grid();
            typed = Ui.Input("输入日期", selected.HasValue ? Planner.DateKey(selected.Value) : "", 13, colors.Ink);
            typed.MaxLength = 24;
            typed.ToolTip = completion ? "可输入昨天、前天或完整日期。只写月日时取今天或最近一次过去的日期" :
                deadline ? "输入 12.10 选下一次 12 月 10 日，也可输入完整年月日" : "输入日期，如 12.10 或 2026-12-10";
            placeholder = Ui.Text(completion ? "昨天、12.10 或完整日期" : "输入日期，如 12.10", 12, colors.Muted);
            placeholder.IsHitTestVisible = false;
            field.Children.Add(typed);
            field.Children.Add(placeholder);
            input.Child = field;
            entry.Children.Add(input);
            apply = FlatButton("确定", "确认输入的日期", ApplyInput);
            apply.Background = Ui.Brush(colors.Accent);
            apply.Foreground = Ui.Brush(colors.Paper);
            Add(entry, apply, 0, 1);
            Add(this, entry, 5, 0);
            status = Ui.Text("", 11, colors.Muted);
            status.Margin = new Thickness(3, 0, 0, 0);
            if (completion)
            {
                AutomationProperties.SetAutomationId(status, "CompletionPreview");
                status.TextTrimming = TextTrimming.CharacterEllipsis;
            }
            Add(this, status, 6, 0);

            typed.TextChanged += delegate { UpdateInput(true); };
            typed.GotKeyboardFocus += delegate { input.BorderBrush = Ui.Brush(colors.Accent); };
            typed.LostKeyboardFocus += delegate { input.BorderBrush = Ui.Brush(colors.Line); };
            typed.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; if (!completion || !e.IsRepeat) ApplyInput(); }
                else if (e.Key == Key.Up && Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    FocusDay(selected.HasValue && FirstOfMonth(selected.Value) == month ? selected.Value : month);
                }
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; close(); }
            };
            UpdateInput(false);
            Loaded += delegate
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
                {
                    if (IsVisible) { typed.Focus(); typed.SelectAll(); }
                }));
            };
        }

        internal void FitInto(double available)
        {
            if (available >= 354) return;
            Margin = new Thickness(12, 3, 12, 3);
            int[] rows = { 26, 30, 26, 16, 126, 32, 18 };
            int extra = Math.Max(0, Math.Min(64, (int)Math.Floor(available) - 284));
            rows[4] += extra / 2;
            rows[2] += extra / 8;
            rows[1] += extra / 8;
            rows[5] += extra / 8;
            rows[6] += extra / 8;
            Height = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                RowDefinitions[i].Height = new GridLength(rows[i]); Height += rows[i];
            }
        }

        static Grid Columns(int count)
        {
            Grid grid = new Grid();
            for (int i = 0; i < count; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            return grid;
        }

        static void Add(Grid grid, UIElement item, int row, int column)
        {
            Grid.SetRow(item, row);
            Grid.SetColumn(item, column);
            grid.Children.Add(item);
        }

        Button FlatButton(string text, string name, Action action)
        {
            Button button = Ui.Button(text, name, action);
            button.MinHeight = 0;
            button.Padding = new Thickness(0);
            button.FontSize = 12;
            button.Foreground = Ui.Brush(colors.Ink);
            button.BorderThickness = new Thickness(1);
            return button;
        }

        void AddShortcut(Grid parent, int column, string name, string expression)
        {
            DateTime date;
            bool valid = TryInput(expression, reference, deadline, completion, out date);
            string tip = valid ? name + " · " + Planner.DateKey(date) : expression == null ? "清除截止日期" : "超出日期范围";
            Button shortcut = FlatButton(name, tip, delegate {
                if (valid) SelectDate(date);
                else if (expression == null) choose(null);
            });
            shortcut.IsEnabled = valid || expression == null;
            if (completion && valid) BindCompletion(shortcut, date);
            shortcut.Margin = new Thickness(column == 0 ? 0 : 3, 3, column == parent.ColumnDefinitions.Count - 1 ? 0 : 3, 3);
            shortcut.Background = Ui.Brush(colors.Line);
            shortcut.Foreground = Ui.Brush(valid ? colors.Accent : colors.Ink);
            Add(parent, shortcut, 0, column);
        }

        string CompletionError(DateTime date)
        {
            if (date > reference) return "完成日期不能晚于今天";
            string error = completionError == null ? null : completionError(date);
            return error != null && String.IsNullOrWhiteSpace(error) ? "这一天不能记录完成" : error;
        }

        void SelectDate(DateTime date)
        {
            if (completion)
            {
                // Recheck on activation, including Enter, in case the task changed
                // since the calendar was opened.
                string error = CompletionError(date);
                if (error != null) { ShowStatus(error, true); return; }
            }
            choose(date);
        }

        void BindCompletion(Button button, DateTime date)
        {
            string error = CompletionError(date);
            if (error != null)
            {
                button.IsEnabled = false;
                button.ToolTip = error;
                ToolTipService.SetShowOnDisabled(button, true);
                AutomationProperties.SetHelpText(button, error);
            }
            button.MouseEnter += delegate { PreviewDate(date); };
            button.MouseLeave += delegate {
                if (focusedDate.HasValue) PreviewDate(focusedDate.Value);
                else ShowStatus(entryMessage, entryError);
            };
            button.GotKeyboardFocus += delegate { focusedDate = date; PreviewDate(date); };
            button.LostKeyboardFocus += delegate { focusedDate = null; ShowStatus(entryMessage, entryError); };
        }

        string CompletionText(DateTime date)
        {
            string detail = completionPreview == null ? null : completionPreview(date);
            return String.IsNullOrWhiteSpace(detail) ? date.ToString("yyyy年M月d日 dddd", Chinese) :
                Planner.FormatDate(date, "yyyy.M.d") + "  ·  " + detail;
        }

        void PreviewDate(DateTime date)
        {
            string error = CompletionError(date);
            ShowStatus(error ?? CompletionText(date), error != null);
        }

        void ShowStatus(string text, bool invalid)
        {
            status.Text = text;
            status.ToolTip = text;
            status.Foreground = Ui.Brush(invalid ? colors.Key == "dark" ? "#FFA399" : "#A43D33" : colors.Muted);
        }

        static DateTime FirstOfMonth(DateTime value) { return new DateTime(value.Year, value.Month, 1); }

        void MoveMonth(int delta)
        {
            if ((delta < 0 && !previous.IsEnabled) || (delta > 0 && !next.IsEnabled)) return;
            month = month.AddMonths(delta);
            Refresh();
        }

        void Refresh()
        {
            previous.IsEnabled = month != DateTime.MinValue;
            next.IsEnabled = month < FirstOfMonth(completion ? reference : DateTime.MaxValue);
            monthLabel.Content = month.ToString("yyyy年 M月", Chinese);
            dates.Children.Clear();
            DateTime today = completion ? reference : DateTime.Today;
            int padding = ((int)month.DayOfWeek + 6) % 7;
            DateTime first = month.AddDays(-padding);
            int count = Math.Min(42, (DateTime.MaxValue.Date - first).Days + 1);
            for (int i = 0; i < count; i++)
            {
                DateTime date = first.AddDays(i);
                bool picked = date == selected;
                bool isToday = date == today;
                bool marked = !deadline && !completion && Planner.HasDayMarker(store, date, owner == null ? null : owner.Id,
                    owner == null ? null : owner.ProjectFilter);
                string tip = Planner.DateKey(date) + (isToday ? " 今天" : "") + (picked ? " 已选" : "") + (marked ? " 有记录" : "");
                Button day = FlatButton("", tip, delegate { SelectDate(date); });
                if (completion) BindCompletion(day, date);
                day.Tag = date;
                day.Margin = new Thickness(3, 1, 3, 1);
                if (picked) day.Background = Ui.Brush(colors.Accent);
                if (isToday) day.BorderBrush = Ui.Brush(colors.Accent);
                Grid cell = new Grid();
                day.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                day.VerticalContentAlignment = VerticalAlignment.Stretch;
                TextBlock number = Ui.Text(date.Day.ToString(), 12, picked ? colors.Paper : isToday ? colors.Accent : colors.Ink);
                number.HorizontalAlignment = HorizontalAlignment.Center;
                if (picked || isToday) number.FontWeight = FontWeights.SemiBold;
                else if (date.Month != month.Month) number.Opacity = 0.38;
                if (marked)
                {
                    number.Margin = new Thickness(0, 0, 0, 2);
                    cell.Children.Add(new Border
                    {
                        Width = 3, Height = 3, CornerRadius = new CornerRadius(2),
                        Background = Ui.Brush(picked ? colors.Paper : colors.Accent),
                        Margin = new Thickness(0, 0, 0, 1),
                        VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center
                    });
                }
                cell.Children.Add(number);
                day.Content = cell;
                Add(dates, day, i / 7, i % 7);
            }
        }

        void FocusDay(DateTime date, int direction = 1)
        {
            if (completion)
            {
                if (date > reference) date = reference;
                // Walk past disabled days without navigating to an empty month
                // or dropping keyboard focus off the calendar.
                DateTime targetMonth = FirstOfMonth(date);
                while (CompletionError(date) != null)
                {
                    if ((direction < 0 && date == targetMonth) ||
                        (direction > 0 && (date == reference || date.Day == DateTime.DaysInMonth(date.Year, date.Month)))) return;
                    date = date.AddDays(direction);
                }
            }
            if (FirstOfMonth(date) != month) { month = FirstOfMonth(date); Refresh(); }
            foreach (Button button in dates.Children)
                if ((DateTime)button.Tag == date) { button.Focus(); break; }
        }

        void OnCalendarKey(object sender, KeyEventArgs e)
        {
            Button button = Keyboard.FocusedElement as Button;
            if (button == null || !(button.Tag is DateTime) || Keyboard.Modifiers != ModifierKeys.None) return;
            DateTime date = (DateTime)button.Tag;
            int step;
            switch (e.Key)
            {
                case Key.Left: step = -1; break;
                case Key.Right: step = 1; break;
                case Key.Up: step = -7; break;
                case Key.Down: step = 7; break;
                case Key.Home: step = 0; date = completion ? reference : DateTime.Today; break;
                case Key.PageUp: case Key.PageDown:
                    int delta = e.Key == Key.PageUp ? -1 : 1;
                    if ((delta < 0 && FirstOfMonth(date) == DateTime.MinValue) ||
                        (delta > 0 && FirstOfMonth(date) == FirstOfMonth(DateTime.MaxValue))) return;
                    step = 0;
                    date = date.AddMonths(delta);
                    break;
                default: return;
            }
            e.Handled = true;
            if ((date - DateTime.MinValue).Days + step >= 0 && (DateTime.MaxValue - date).Days >= step)
                FocusDay(date.AddDays(step), step < 0 || e.Key == Key.PageUp || e.Key == Key.Home ? -1 : 1);
        }

        void UpdateInput(bool edited)
        {
            DateTime? oldSelection = selected;
            AutomationProperties.SetHelpText(typed, "");
            placeholder.Visibility = typed.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            input.BorderBrush = Ui.Brush(typed.IsKeyboardFocused ? colors.Accent : colors.Line);
            status.Foreground = Ui.Brush(colors.Muted);
            DateTime date;
            if (completion)
            {
                bool parsed = TryInput(typed.Text, reference, false, true, out date);
                bool blank = String.IsNullOrWhiteSpace(typed.Text);
                string error = parsed ? CompletionError(date) : blank ? "可输入昨天、前天、月日或完整年月日" :
                    "请填写有效日期，如昨天、12.10 或完整年月日";
                selected = error == null ? date : (DateTime?)null;
                apply.IsEnabled = selected.HasValue;
                if (edited && selected.HasValue) month = FirstOfMonth(date);
                entryMessage = error ?? CompletionText(date);
                entryError = !blank && error != null;
                ShowStatus(entryMessage, entryError);
                AutomationProperties.SetHelpText(typed, entryMessage);
                if (!edited || selected != oldSelection) Refresh();
                return;
            }
            if (TryInput(typed.Text, reference, deadline, out date))
            {
                selected = date;
                if (edited) month = FirstOfMonth(date);
                status.Text = (date == DateTime.Today ? "今天 · " : "") + date.ToString("yyyy年M月d日 dddd", Chinese);
                if (deadline && date < reference)
                {
                    status.Text += !startMode && date < DateTime.Today ? " · 已过期" : " · 早于所选日期";
                    status.Foreground = Ui.Brush(colors.Key == "dark" ? "#EBAD94" : "#A54D3D");
                }
            }
            else
            {
                selected = null;
                status.Text = deadline ? "可直接点选日期，或输入后按回车" : "圆点表示当天有任务或日志";
            }
            if (!deadline && selected.HasValue) status.Text += "   ·   圆点表示有记录";
            if (!edited || selected != oldSelection) Refresh();
        }

        void ApplyInput()
        {
            DateTime date;
            if (TryInput(typed.Text, reference, deadline, completion, out date)) { SelectDate(date); return; }
            typed.Focus();
            typed.SelectAll();
            status.Text = "日期无效，请填写月日或完整年月日";
            status.Foreground = input.BorderBrush = Ui.Brush(colors.Key == "dark" ? "#EBAD94" : "#A54D3D");
            if (completion)
            {
                entryMessage = status.Text;
                entryError = true;
                ShowStatus(entryMessage, entryError);
            }
            AutomationProperties.SetHelpText(typed, status.Text);
        }

        static int DaysToMonday(DateTime day) { return 7 - ((int)day.DayOfWeek + 6) % 7; }
        public static DateTime NextMonday(DateTime today) { return today.Date.AddDays(DaysToMonday(today)); }

        public static bool TryInput(string text, DateTime today, bool deadline, out DateTime result)
        {
            return TryInput(text, today, deadline, false, out result);
        }

        static bool TryInput(string text, DateTime today, bool deadline, bool completion, out DateTime result)
        {
            result = today.Date;
            if (String.IsNullOrWhiteSpace(text)) return false;
            try { text = text.Trim().Normalize(NormalizationForm.FormKC).Replace('。', '.'); }
            catch (ArgumentException) { return false; }
            if (deadline && text == "当天") text = "今天";
            if (deadline && text == "次日") text = "明天";
            if (completion && (text == "昨天" || text == "前天"))
            {
                int offset = text == "昨天" ? 1 : 2;
                if (today.Date < DateTime.MinValue.AddDays(offset)) return false;
                result = today.Date.AddDays(-offset);
                return true;
            }
            if (text == "下周一")
            {
                if (today.Date > DateTime.MaxValue.Date.AddDays(-DaysToMonday(today))) return false;
                result = NextMonday(today); return true;
            }
            Match parts = Regex.Match(text, @"^([0-9]{1,2})(?:[./-]|月)([0-9]{1,2})日?$");
            if (!parts.Success)
            {
                if (Regex.IsMatch(text, @"[^\x00-\x7F年月日今明后天]")) return false;
                return Planner.TryDate(text, today, out result);
            }
            int monthNumber = Int32.Parse(parts.Groups[1].Value, CultureInfo.InvariantCulture);
            int day = Int32.Parse(parts.Groups[2].Value, CultureInfo.InvariantCulture);
            if (monthNumber < 1 || monthNumber > 12 || day < 1) return false;
            // A leap day can be eight years away when the intervening century is not a leap year.
            int depth = completion || deadline ? 8 : 0;
            for (int i = 0; i <= depth; i++)
            {
                int year = today.Year + (completion ? -i : i);
                if (year < 1 || year > 9999) break;
                if (day > DateTime.DaysInMonth(year, monthNumber)) continue;
                DateTime candidate = new DateTime(year, monthNumber, day);
                if (completion ? candidate <= today.Date : !deadline || candidate >= today.Date)
                { result = candidate; return true; }
            }
            return false;
        }

        public static void RunDateTests(Action<bool, string> check)
        {
            DateTime today = new DateTime(2026, 12, 28, 9, 0, 0);
            DateTime result;
            check(TryInput("12.10", today, true, out result) && result == new DateTime(2027, 12, 10)
                && TryInput("１２。２８", today, true, out result) && result == today.Date, "截止日期简写优先今天或下一次，支持全角输入");
            check(TryInput("2026-12-10", today, true, out result) && result == new DateTime(2026, 12, 10)
                && TryInput("12.10", today, false, out result) && result == new DateTime(2026, 12, 10), "完整日期和浏览日历可选择过去");
            check(TryInput("2月29日", today, true, out result) && result == new DateTime(2028, 2, 29)
                && !TryInput("2.30", today, true, out result) && !TryInput("2027-02-29", today, true, out result), "截止日期跳到下一个有效闰日并拒绝无效日期");
            check(NextMonday(today) == new DateTime(2027, 1, 4) && NextMonday(today.AddDays(6)) == new DateTime(2027, 1, 4)
                && TryInput("明天", today, true, out result) && result == today.Date.AddDays(1), "下周一从周一至周日一致，明天按实际日期计算");
        }
    }
}
