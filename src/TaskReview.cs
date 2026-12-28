using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightNote
{
    // The confirmation sheet and the custom interval editor share the same choice.
    internal sealed class RepeatBasis : Grid
    {
        readonly Palette colors;
        readonly Button planned, completed;
        readonly TextBlock fixedHint;

        internal RepeatBasis(Palette p, Action<bool> choose)
        {
            colors = p;
            Height = 29;
            Resources["ButtonRadius"] = new CornerRadius(4);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(65) });
            ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 87 });
            ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 87 });
            Children.Add(Ui.Text("下次起算", 12, p.Muted));
            planned = Option(1, "按原计划", "按开始日期排期，晚完成也不会推迟下次日期", () => choose(false));
            completed = Option(2, "按完成日", "勾选完成后，从实际完成日重新计算间隔", () => choose(true));
            fixedHint = Ui.Text("按指定星期执行", 12, p.Muted);
            fixedHint.Margin = new Thickness(2, 0, 0, 0);
            fixedHint.ToolTip = "已指定星期，完成日期不影响下次安排";
            SetColumn(fixedHint, 1); SetColumnSpan(fixedHint, 2);
            Children.Add(fixedHint);
        }

        Button Option(int column, string title, string hint, Action change)
        {
            var button = Ui.Button(title, title, change);
            button.ToolTip = hint; button.FontSize = 12; button.MinHeight = 25;
            button.Padding = new Thickness(1, 0, 1, 0); button.Margin = new Thickness(2);
            SetColumn(button, column); Children.Add(button);
            return button;
        }

        void Select(Button button, bool selected)
        {
            button.Background = Ui.Brush(selected ? colors.Accent : colors.Dot);
            button.Foreground = Ui.Brush(selected ? colors.Paper : colors.Ink);
            AutomationProperties.SetItemStatus(button, selected ? "已选" : "未选");
        }

        internal void Set(bool afterCompletion, bool fixedDays = false)
        {
            fixedHint.Visibility = fixedDays ? Visibility.Visible : Visibility.Collapsed;
            planned.Visibility = completed.Visibility = fixedDays ? Visibility.Collapsed : Visibility.Visible;
            Select(planned, !afterCompletion);
            Select(completed, afterCompletion);
        }
    }

    // All changes stay in this view until the owner accepts the final snapshot.
    internal sealed class TaskReview : Grid
    {
        readonly NoteWindow owner;
        readonly NoteStore store;
        readonly Palette palette;
        readonly DateTime reference;
        readonly string original;
        readonly TaskDraft prepared;
        readonly PlannerTask existing;
        readonly bool repeatLocked, plan;
        Project pending;
        internal Project PendingProject { get { return pending; } }
        readonly Action<TaskDraft> submit;
        readonly Button project, repeat, date, labels, confirm;
        readonly RepeatBasis basis;
        readonly TextBlock dateCaption, preview, error;
        internal readonly TextBox TitleField;
        internal readonly TextBox DetailField;
        readonly TaskCaption caption;
        string projectId, oneOffDue, rule;
        DateTime start;
        List<MemoTag> tags;
        bool pickedProject, pickedDate, submitting, validSchedule;

        internal TaskReview(NoteWindow owner, NoteStore store, Palette p, DateTime reference, string original,
            TaskDraft prepared, Project pending, string status, Action<TaskDraft> submit, Action cancel,
            PlannerTask existing = null, string headline = null)
        {
            this.owner = owner; this.store = store; this.palette = p; this.reference = reference;
            this.existing = existing;
            bool editing = existing != null;
            plan = editing && existing.HasStages;
            repeatLocked = editing && (plan || existing.Done || Planner.DoneOn(existing, owner.SelectedDay) ||
                owner.SelectedDay.Date < existing.StartDate);
            this.original = original; this.prepared = prepared; this.pending = pending; this.submit = submit;
            projectId = Project.DefaultId(prepared.ProjectId);
            oneOffDue = prepared.DueOn;
            rule = prepared.Repeat;
            if (editing && rule != null) start = existing.ScheduleStart;
            else if (!Planner.TryDate(prepared.ScheduleFrom, reference, out start)) start = DefaultStart();
            tags = MemoTag.ForDate(prepared.Tags ?? MemoTag.Recognized(prepared.Insight), oneOffDue);

            Margin = new Thickness(13, 8, 13, 12);
            MaxHeight = 440;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            var heading = Ui.Text(editing ? "编辑任务" : "确认任务", 14.5, p.Ink);
            heading.FontWeight = FontWeights.SemiBold;
            head.Children.Add(heading);
            var dismiss = Ui.IconButton("close", editing ? "关闭编辑任务" : "关闭确认任务", p.Muted, cancel);
            dismiss.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(dismiss);
            Children.Add(head);

            var fields = new StackPanel();
            var viewport = new ScrollViewer { Content = fields, Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            SetRow(viewport, 1); Children.Add(viewport);

            caption = TaskCaption.Read(prepared.Text, editing ? null : headline);
            TitleField = Ui.Input("确认任务标题", caption.Title, 14, p.Ink);
            TitleField.FontFamily = Ui.TaskFont(owner.Note);
            TitleField.FontWeight = owner.Note.Bold ? FontWeights.Bold : FontWeights.Normal;
            TitleField.TextWrapping = TextWrapping.Wrap;
            TitleField.MaxLines = 3;
            TitleField.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            TitleField.ToolTip = editing ? "修改任务标题 · 回车更新任务" : "修改任务标题 · 回车确认添加";
            var textPanel = new StackPanel();
            var firstLine = new DockPanel();
            textPanel.Children.Add(firstLine);
            DetailField = Ui.Input("任务说明", caption.Detail, 12.5, p.Ink);
            DetailField.FontFamily = TitleField.FontFamily;
            DetailField.AcceptsReturn = true;
            DetailField.TextWrapping = TextWrapping.Wrap;
            DetailField.MaxLines = 5;
            DetailField.MinHeight = 21;
            DetailField.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            DetailField.ToolTip = "补充任务要求或备注，留空可移除说明";
            var notes = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Brush(p.Line),
                Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(0, 4, 0, 0), Child = DetailField,
                Visibility = caption.Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible };
            textPanel.Children.Add(notes);
            var addDetail = Ui.Button("＋ 说明", "添加任务说明", delegate {
                notes.Visibility = Visibility.Visible;
                DetailField.Focus();
            });
            addDetail.MinHeight = 21; addDetail.Padding = new Thickness(4, 0, 0, 0);
            addDetail.FontSize = 11.5; addDetail.Foreground = Ui.Brush(p.Muted);
            addDetail.Visibility = caption.Detail.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            addDetail.Click += delegate { addDetail.Visibility = Visibility.Collapsed; };
            DockPanel.SetDock(addDetail, Dock.Right); firstLine.Children.Add(addDetail);
            if (caption.Suggested)
            {
                var reset = Ui.Button("用完整正文", "不用 AI 短标题", delegate {
                    TitleField.Text = prepared.Text; DetailField.Clear();
                    notes.Visibility = Visibility.Collapsed; addDetail.Visibility = Visibility.Visible;
                    TitleField.Focus(); TitleField.SelectAll();
                });
                reset.ToolTip = "用识别后的完整正文替换标题和说明";
                reset.Foreground = Ui.Brush(p.Muted); reset.FontSize = 11.5;
                reset.MinHeight = 21; reset.Padding = new Thickness(4, 0, 0, 0);
                reset.Click += delegate { reset.Visibility = Visibility.Collapsed; };
                TitleField.TextChanged += delegate { reset.Visibility = Visibility.Collapsed; };
                DetailField.TextChanged += delegate { reset.Visibility = Visibility.Collapsed; };
                DockPanel.SetDock(reset, Dock.Right); firstLine.Children.Add(reset);
            }
            firstLine.Children.Add(TitleField);
            var title = new Border { Child = textPanel, MinHeight = 33, CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, 4),
                Background = Ui.Brush(p.Key == "dark" ? "#272729" : "#FFFFFF"),
                BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(p.Line) };
            title.IsKeyboardFocusWithinChanged += delegate { title.BorderBrush = Ui.Brush(title.IsKeyboardFocusWithin ? p.Muted : p.Line); };
            fields.Children.Add(title);

            project = Field(fields, Ui.Text("所属项目", 12, p.Muted), "确认任务项目", PickProject);
            repeat = Field(fields, Ui.Text("重复", 12, p.Muted), "确认任务重复", PickRepeat);
            basis = new RepeatBasis(p, ChooseBasis);
            fields.Children.Add(basis);
            dateCaption = Ui.Text("", 12, p.Muted);
            date = Field(fields, dateCaption, "确认任务截止日期", PickDate);
            if (plan) ((FrameworkElement)repeat.Parent).Visibility = Visibility.Collapsed;
            if (repeatLocked)
            {
                repeat.IsEnabled = basis.IsEnabled = false;
                date.IsEnabled = !plan && rule == null;
                ToolTipService.SetShowOnDisabled(repeat, true);
                ToolTipService.SetShowOnDisabled(date, true);
            }
            preview = Ui.Text("", 11.5, p.Muted);
            preview.Margin = new Thickness(67, 0, 4, 4);
            preview.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(preview, "TaskReviewNext");
            fields.Children.Add(preview);
            labels = Field(fields, Ui.Text("标签", 12, p.Muted), "确认任务标签", EditTags);

            if ((!editing && caption.Detail.Length == 0) || (!String.IsNullOrWhiteSpace(original) && original.Trim() != prepared.Text))
            {
                var source = Ui.Text("原句  " + original, 11.5, p.Muted);
                source.TextWrapping = TextWrapping.Wrap;
                AutomationProperties.SetAutomationId(source, "TaskReviewSource");
                fields.Children.Add(new Border { Child = source, Margin = new Thickness(0, 6, 0, 0),
                    Padding = new Thickness(0, 7, 0, 0), BorderBrush = Ui.Brush(p.Line), BorderThickness = new Thickness(0, 1, 0, 0) });
            }
            error = Ui.Text("", 11.5, p.Key == "dark" ? "#FFA399" : "#A43D33");
            error.TextWrapping = TextWrapping.Wrap;
            error.Margin = new Thickness(0, 5, 0, 0);
            AutomationProperties.SetAutomationId(error, "TaskReviewError");
            SetRow(error, 2); Children.Add(error);

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0) };
            var back = editing ? Ui.Button("取消", "取消编辑任务", cancel) : Ui.Button("返回修改", "返回修改", cancel);
            back.Foreground = Ui.Brush(p.Muted); back.ToolTip = editing ? "放弃本次修改 · Esc" : "返回原输入框 · Esc";
            back.Padding = new Thickness(10, 3, 10, 3);
            footer.Children.Add(back);
            string action = editing ? "更新任务" : "确认添加";
            confirm = Ui.Button(action, action, Submit);
            confirm.Margin = new Thickness(5, 0, 0, 0); confirm.Padding = new Thickness(13, 3, 13, 3);
            confirm.Background = Ui.Brush(p.Accent); confirm.Foreground = Ui.Brush(p.Paper);
            confirm.ToolTip = editing ? "保存本次修改 · Ctrl+Enter" : "按当前内容添加任务 · Ctrl+Enter";
            footer.Children.Add(confirm);
            SetRow(footer, 3); Children.Add(footer);
            RefreshProject(); RefreshSchedule(); RefreshTags();
            ShowError(status);
            TitleField.TextChanged += delegate { UpdateConfirm(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Enter) return;
                if (e.IsRepeat) { e.Handled = true; return; }
                if (Keyboard.Modifiers != ModifierKeys.Control &&
                    (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource != TitleField)) return;
                e.Handled = true;
                Submit();
            };
        }

        Button Field(Panel parent, TextBlock caption, string name, Action click)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(61) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(caption);
            var button = Ui.Button("", name, click);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(5, 2, 4, 2);
            button.MinHeight = 27;
            SetColumn(button, 1); row.Children.Add(button);
            parent.Children.Add(row);
            return button;
        }

        void Display(Button button, FrameworkElement value, string icon)
        {
            var row = new DockPanel { IsHitTestVisible = false };
            if (button.IsEnabled)
            {
                var glyph = Ui.Glyph(icon, palette.Muted, 14);
                glyph.Margin = new Thickness(5, 0, 0, 0);
                DockPanel.SetDock(glyph, Dock.Right);
                row.Children.Add(glyph);
            }
            row.Children.Add(value);
            button.Content = row;
        }

        void PickProject()
        {
            owner.PickProject(projectId, false, delegate(string id) {
                projectId = Project.DefaultId(id);
                pickedProject = true;
                RefreshProject();
            }, project, pending);
        }

        internal Project StageProject(string name, int color)
        {
            // Reusing a committed task's ID here could recreate a deleted project.
            var choice = InputWorkflow.NewProject(store, existing == null ? prepared : new TaskDraft(), name);
            choice.Color = color;
            pending = choice;
            return choice;
        }

        void RefreshProject()
        {
            bool creating = pending != null && projectId == pending.Id;
            var selected = creating ? pending : Project.Find(store, projectId);
            var content = (StackPanel)Ui.ProjectLabel(selected, palette, creating ? 96 : 126, Ui.UnclassifiedName, false);
            if (creating) content.Children.Insert(0, Ui.Text("新建 ", 11.5, palette.Muted));
            if (selected == null && pending != null && !pickedProject)
            {
                var hint = Ui.Text("  可新建「" + pending.Name + "」", 11, palette.Muted);
                hint.MaxWidth = 88; hint.TextTrimming = TextTrimming.CharacterEllipsis;
                content.Children.Add(hint);
            }
            project.ToolTip = creating ? (existing == null ? "确认添加时新建「" : "更新任务时新建「") + pending.Name + "」" :
                pending != null ? "选择已有项目或新建「" + pending.Name + "」" :
                selected == null ? "选择所属项目" : "所属项目 · " + selected.Name;
            Display(project, content, "down");
        }

        bool MonthOnly { get { return !pickedDate && prepared.Insight != null && prepared.Insight.MonthOnly; } }
        string Due { get { return rule == null ? oneOffDue : null; } }

        DateTime DefaultStart()
        {
            DateTime value;
            // A month-only deadline has no user-selected day to anchor a recurrence.
            return !MonthOnly && Planner.TryDate(oneOffDue, reference, out value) && value >= owner.SelectedDay
                ? value : reference;
        }

        void PickRepeat()
        {
            if (repeatLocked) return;
            owner.PickRepeat(rule, Due != null, delegate(string value) {
                rule = value;
                if (rule != null || existing != null) ShowError(null);
                RefreshSchedule(); RefreshTags();
            }, repeat, anchor: start, existing: existing);
        }

        void ChooseBasis(bool afterCompletion)
        {
            var current = RepeatRule.Parse(rule);
            if (repeatLocked || current == null || current.Days.Length != 0 || current.AfterCompletion == afterCompletion) return;
            rule = RepeatRule.Make(current.Unit, current.Interval, afterCompletion: afterCompletion);
            RefreshSchedule();
        }

        void PickDate()
        {
            if (plan) return;
            if (rule != null)
            {
                if (repeatLocked) return;
                owner.PickDate(start, false, "开始日期", delegate(DateTime? value) {
                    if (!value.HasValue) return;
                    start = value.Value.Date;
                    RefreshSchedule();
                }, date, hasSelection: true, scheduleStart: true);
                return;
            }
            DateTime initial;
            bool selected = Planner.TryDate(oneOffDue, reference, out initial);
            owner.PickDate(selected ? initial : reference, true, "截止日期", delegate(DateTime? value) {
                oneOffDue = value.HasValue ? Planner.DateKey(value.Value) : null;
                pickedDate = true;
                start = DefaultStart();
                // Hide linked tags while changing the draft date. If the original
                // date is restored before saving, restore its tags as well.
                if (existing == null) tags = MemoTag.ForDate(tags, oneOffDue);
                RefreshSchedule(); RefreshTags();
            }, date, selected && !MonthOnly);
        }

        DateTime? Following(DateTime occurrence)
        {
            return occurrence == DateTime.MaxValue.Date ? null : Recurrence.Next(rule, start, occurrence.AddDays(1));
        }

        string Forecast(DateTime first)
        {
            if (rule == "daily" || rule == "weekdays" || rule == "weekly" || rule == "monthly")
            {
                var next = Following(first);
                if (!next.HasValue) return "首次 " + Planner.FormatDate(first, "yyyy.M.d");
                string initial = first == start ? "" :
                    "首次 " + Planner.FormatDate(first, first.Year == start.Year ? "M.d" : "yyyy.M.d") + " · ";
                return initial + "下次 " + Planner.FormatDate(next.Value, "yyyy.M.d");
            }

            // A selected weekday need not coincide with the start of the first
            // interval. Preview from the original anchor, never from a prior hit.
            var dates = new List<string>();
            int year = 0;
            DateTime? current = first;
            while (current.HasValue && dates.Count < 3)
            {
                dates.Add(Planner.FormatDate(current.Value, current.Value.Year == year ? "M.d" : "yyyy.M.d"));
                year = current.Value.Year;
                current = Following(current.Value);
            }
            return "执行日 " + String.Join(" · ", dates);
        }

        // The first date of an existing series can be long past. Compute what
        // is still outstanding, including early or backdated check-ins.
        string EditForecast(bool after)
        {
            var sample = new PlannerTask {
                CreatedOn = Planner.DateKey(start), Repeat = rule,
                CompletedDays = existing.CompletedDays,
                CompletedFor = CompletionDate.SameSchedule(existing, rule, start) ? existing.CompletedFor : null
            };
            var day = owner.SelectedDay.Date;
            var next = after ? Recurrence.Due(sample, DateTime.MaxValue) : Recurrence.Next(sample, day);
            if (!next.HasValue) return "下次日期超出日历范围";
            if (next < day) return "本次计划 " + Planner.FormatDate(next.Value, "yyyy.M.d") + " · 已顺延";
            if (next > day) return "下次 " + Planner.FormatDate(next.Value, "yyyy.M.d");
            var following = after ? Recurrence.After(rule, day) :
                day == DateTime.MaxValue.Date ? null : Recurrence.Next(sample, day.AddDays(1));
            if (!following.HasValue) return "本次 " + Planner.FormatDate(day, "yyyy.M.d");
            return (after ? "若 " + Planner.FormatDate(day, "M.d") + " 完成，下次 " : "下次 ") +
                Planner.FormatDate(following.Value, "yyyy.M.d");
        }

        void RefreshSchedule()
        {
            var parsed = RepeatRule.Parse(rule);
            bool after = parsed != null && parsed.AfterCompletion;
            string label = WorkDates.RuleLabel(after ? RepeatRule.Make(parsed.Unit, parsed.Interval) : rule);
            var frequency = Ui.Text(label, 12.5, rule == null ? palette.Muted : palette.Ink);
            frequency.TextWrapping = TextWrapping.Wrap;
            Display(repeat, frequency, "down");
            basis.Visibility = parsed != null ? Visibility.Visible : Visibility.Collapsed;
            if (parsed != null) basis.Set(after, parsed.Days.Length != 0);
            repeat.ToolTip = after ? label + " · 按实际完成日期计算下次安排" :
                parsed != null && (parsed.Unit == "monthly" || parsed.Unit == "yearly") ?
                label + " · 按开始日期重复，遇到较短月份则在当月最后一天执行" : label + " · 修改重复方式";
            if (repeatLocked) repeat.ToolTip = "完成记录保留原来的重复安排";
            dateCaption.Text = plan ? "总截止日" : rule == null ? "截止日期" : "开始日期";
            AutomationProperties.SetName(date, "确认任务" + dateCaption.Text);
            preview.Visibility = rule == null ? Visibility.Collapsed : Visibility.Visible;
            validSchedule = true;
            if (rule != null)
            {
                date.ToolTip = repeatLocked ? "完成记录保留原来的开始日期" : "修改开始日期";
                Display(date, Ui.Text(Planner.FormatDate(start, "yyyy.M.d"), 12.5, palette.Ink), "calendar");
                var first = Recurrence.Next(rule, start, start);
                DateTime earliest = existing == null ? owner.SelectedDay.Date : existing.StartDate;
                validSchedule = first.HasValue && start >= earliest;
                preview.Foreground = Ui.Brush(validSchedule ? palette.Muted : palette.Key == "dark" ? "#FFA399" : "#A43D33");
                if (!validSchedule)
                    preview.Text = !first.HasValue ? "请选择有效的开始日期" :
                        "开始日期不能早于 " + Planner.FormatDate(earliest, "yyyy.M.d");
                else if (existing != null) preview.Text = EditForecast(after);
                else if (after) preview.Text = "完成后 " + WorkDates.IntervalText(rule) + "再执行";
                else preview.Text = Forecast(first.Value);
            }
            else
            {
                DateTime value;
                bool selected = Planner.TryDate(oneOffDue, reference, out value);
                string text = !selected ? "无截止日期" : MonthOnly ? TaskRecognition.MonthText(value) : Planner.FormatDate(value, "yyyy.M.d");
                date.ToolTip = plan ? "已完成的分阶段任务保留原总截止日" : selected ? "修改或清除截止日期" : "选择截止日期";
                Display(date, Ui.Text(text, 12.5, selected ? palette.Ink : palette.Muted), "calendar");
            }
            UpdateConfirm();
        }

        void EditTags()
        {
            var current = MemoTag.ForDate(tags, Due);
            owner.ShowTags(current, labels, delegate(List<MemoTag> value) {
                tags = MemoTag.Edited(current, value);
                RefreshTags();
            });
        }

        void RefreshTags()
        {
            TagViews.Render(labels, MemoTag.ForDate(tags, Due), palette, true);
            var strip = (FrameworkElement)labels.Content;
            labels.Content = null;
            Display(labels, strip, "pencil");
        }

        internal void ShowError(string message)
        {
            error.Text = message ?? "";
            error.Visibility = String.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
            submitting = false;
            UpdateConfirm();
        }

        void UpdateConfirm()
        {
            confirm.IsEnabled = !submitting && validSchedule && !String.IsNullOrWhiteSpace(TitleField.Text);
        }

        void Submit()
        {
            if (submitting) return;
            if (!validSchedule) { date.Focus(); return; }
            if (String.IsNullOrWhiteSpace(TitleField.Text)) { ShowError("请填写任务标题"); TitleField.Focus(); return; }
            string text = caption.Compose(TitleField.Text, DetailField.Text);
            string due = Due;
            var acceptedTags = MemoTag.ForDate(tags, due);
            var prior = prepared.Insight;
            var primary = acceptedTags.Where(t => !t.Hidden).OrderBy(t => t.Kind == "node" ? 0 : 1).FirstOrDefault();
            var insight = new TaskInsight {
                Title = text, DueOn = due, Tags = MemoTag.CopyOf(acceptedTags),
                DateLabel = primary == null ? null : primary.Text, ProjectEvent = primary != null && primary.Kind == "node",
                MonthOnly = due != null && MonthOnly,
                Tentative = due != null && !pickedDate && prior != null && prior.Tentative,
                Metric = prior != null && prior.Metric != null && (text == prepared.Text || text.Contains(prior.Metric)) ? prior.Metric : null
            };
            if (existing != null && due == prepared.DueOn && MemoTag.Same(acceptedTags, prepared.Tags))
            {
                // A title or project edit must not silently select a different
                // primary tag on tasks saved by an earlier version.
                insight.DateLabel = existing.DateLabel;
                insight.ProjectEvent = existing.ProjectEvent;
            }
            var result = new TaskDraft {
                CommitId = prepared.CommitId, OriginalText = existing == null ? original : prepared.OriginalText,
                Text = text, DueOn = due,
                Repeat = rule, ScheduleFrom = rule == null ? null : Planner.DateKey(start),
                ProjectId = projectId, ProjectChosen = pickedProject || prepared.ProjectChosen,
                Tags = acceptedTags, Insight = insight
            };
            submitting = true; confirm.IsEnabled = false;
            try { submit(result); }
            catch (ArgumentException e) { ShowError(e.Message); }
        }
    }
}
