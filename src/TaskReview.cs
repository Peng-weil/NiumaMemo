using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightNote
{
    // All changes stay in this view until the owner accepts the final snapshot.
    internal sealed class TaskReview : Grid
    {
        readonly NoteWindow owner;
        readonly NoteStore store;
        readonly Palette palette;
        readonly DateTime reference;
        readonly string original;
        readonly TaskDraft prepared;
        Project pending;
        internal Project PendingProject { get { return pending; } }
        readonly Action<TaskDraft> submit;
        readonly Button project, date, labels, confirm;
        readonly TextBlock error;
        internal readonly TextBox TitleField;
        string projectId, due;
        List<MemoTag> tags;
        bool pickedProject, pickedDate, submitting;

        internal TaskReview(NoteWindow owner, NoteStore store, Palette p, DateTime reference, string original,
            TaskDraft prepared, Project pending, string status, Action<TaskDraft> submit, Action cancel)
        {
            this.owner = owner; this.store = store; this.palette = p; this.reference = reference;
            this.original = original; this.prepared = prepared; this.pending = pending; this.submit = submit;
            projectId = Project.DefaultId(prepared.ProjectId);
            due = prepared.DueOn;
            tags = MemoTag.ForDate(prepared.Tags ?? MemoTag.Recognized(prepared.Insight), due);

            Margin = new Thickness(13, 8, 13, 12);
            MaxHeight = 440;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            var heading = Ui.Text("确认任务", 14.5, p.Ink);
            heading.FontWeight = FontWeights.SemiBold;
            head.Children.Add(heading);
            var dismiss = Ui.IconButton("close", "关闭确认任务", p.Muted, cancel);
            dismiss.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(dismiss);
            Children.Add(head);

            var fields = new StackPanel();
            var viewport = new ScrollViewer { Content = fields, Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            SetRow(viewport, 1); Children.Add(viewport);

            TitleField = Ui.Input("确认任务标题", prepared.Text, 14, p.Ink);
            TitleField.TextWrapping = TextWrapping.Wrap;
            TitleField.MaxLines = 3;
            TitleField.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            TitleField.ToolTip = "修改任务标题 · 回车确认添加";
            var title = new Border { Child = TitleField, MinHeight = 35, CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 6),
                Background = Ui.Brush(p.Key == "dark" ? "#272729" : "#FFFFFF"),
                BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(p.Line) };
            TitleField.GotKeyboardFocus += delegate { title.BorderBrush = Ui.Brush(p.Muted); };
            TitleField.LostKeyboardFocus += delegate { title.BorderBrush = Ui.Brush(p.Line); };
            fields.Children.Add(title);

            project = Field(fields, "所属项目", "确认任务项目", PickProject);
            date = Field(fields, prepared.Repeat == null ? "截止日期" : "重复方式", "确认任务截止日期", PickDate);
            labels = Field(fields, "标签", "确认任务标签", EditTags);
            RefreshProject(); RefreshDate(); RefreshTags();

            var source = Ui.Text("原句  " + original, 11.5, p.Muted);
            source.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(source, "TaskReviewSource");
            fields.Children.Add(new Border { Child = source, Margin = new Thickness(0, 6, 0, 0),
                Padding = new Thickness(0, 7, 0, 0), BorderBrush = Ui.Brush(p.Line), BorderThickness = new Thickness(0, 1, 0, 0) });
            error = Ui.Text("", 11.5, p.Key == "dark" ? "#FFA399" : "#A43D33");
            error.TextWrapping = TextWrapping.Wrap;
            error.Margin = new Thickness(0, 5, 0, 0);
            AutomationProperties.SetAutomationId(error, "TaskReviewError");
            SetRow(error, 2); Children.Add(error);

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0) };
            var back = Ui.Button("返回修改", "返回修改", cancel);
            back.Foreground = Ui.Brush(p.Muted); back.ToolTip = "返回原输入框 · Esc";
            back.Padding = new Thickness(10, 3, 10, 3);
            footer.Children.Add(back);
            confirm = Ui.Button("确认添加", "确认添加", Submit);
            confirm.Margin = new Thickness(5, 0, 0, 0); confirm.Padding = new Thickness(13, 3, 13, 3);
            confirm.Background = Ui.Brush(p.Accent); confirm.Foreground = Ui.Brush(p.Paper);
            confirm.ToolTip = "按当前内容添加任务 · Ctrl+Enter";
            footer.Children.Add(confirm);
            SetRow(footer, 3); Children.Add(footer);
            ShowError(status);
            TitleField.TextChanged += delegate {
                confirm.IsEnabled = !submitting && !String.IsNullOrWhiteSpace(TitleField.Text);
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Enter) return;
                if (e.IsRepeat) { e.Handled = true; return; }
                if (Keyboard.Modifiers != ModifierKeys.Control &&
                    (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource != TitleField)) return;
                e.Handled = true;
                Submit();
            };
        }

        Button Field(Panel parent, string caption, string name, Action click)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(61) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Ui.Text(caption, 12, palette.Muted));
            var button = Ui.Button("", name, click);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(5, 2, 4, 2);
            button.MinHeight = 29;
            SetColumn(button, 1); row.Children.Add(button);
            parent.Children.Add(row);
            return button;
        }

        void Display(Button button, FrameworkElement value, string icon)
        {
            var row = new DockPanel { IsHitTestVisible = false };
            var glyph = Ui.Glyph(icon, palette.Muted, 14);
            glyph.Margin = new Thickness(5, 0, 0, 0);
            DockPanel.SetDock(glyph, Dock.Right);
            row.Children.Add(glyph); row.Children.Add(value);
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
            var choice = InputWorkflow.NewProject(store, prepared, name);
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
            project.ToolTip = creating ? "确认添加时新建「" + pending.Name + "」" :
                pending != null ? "选择已有项目或新建「" + pending.Name + "」" :
                selected == null ? "选择所属项目" : "所属项目 · " + selected.Name;
            Display(project, content, "down");
        }

        bool MonthOnly { get { return !pickedDate && prepared.Insight != null && prepared.Insight.MonthOnly; } }

        void PickDate()
        {
            DateTime initial;
            bool selected = Planner.TryDate(due, reference, out initial);
            owner.PickDate(selected ? initial : reference, true, "截止日期", delegate(DateTime? value) {
                due = value.HasValue ? Planner.DateKey(value.Value) : null;
                pickedDate = true;
                tags = MemoTag.ForDate(tags, due);
                RefreshDate(); RefreshTags();
            }, date, selected && !MonthOnly);
        }

        void RefreshDate()
        {
            if (prepared.Repeat != null)
            {
                date.Content = Ui.Text(WorkDates.RuleLabel(prepared.Repeat), 12.5, palette.Ink);
                date.IsEnabled = false; date.ToolTip = "返回输入框可修改重复方式";
                return;
            }
            DateTime value;
            bool selected = Planner.TryDate(due, reference, out value);
            string text = !selected ? "无截止日期" : MonthOnly ? TaskRecognition.MonthText(value) : Planner.FormatDate(value, "yyyy.M.d");
            date.ToolTip = selected ? "修改或清除截止日期" : "选择截止日期";
            Display(date, Ui.Text(text, 12.5, selected ? palette.Ink : palette.Muted), "calendar");
        }

        void EditTags()
        {
            owner.ShowTags(tags, labels, delegate(List<MemoTag> value) {
                tags = MemoTag.Edited(tags, value);
                RefreshTags();
            });
        }

        void RefreshTags()
        {
            TagViews.Render(labels, tags, palette, true);
            var strip = (FrameworkElement)labels.Content;
            labels.Content = null;
            Display(labels, strip, "pencil");
        }

        internal void ShowError(string message)
        {
            error.Text = message ?? "";
            error.Visibility = String.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
            submitting = false;
            confirm.IsEnabled = !String.IsNullOrWhiteSpace(TitleField.Text);
        }

        void Submit()
        {
            if (submitting) return;
            string text = TitleField.Text.Trim();
            if (text.Length == 0) { ShowError("请填写任务标题"); TitleField.Focus(); return; }
            var prior = prepared.Insight;
            var primary = tags.Where(t => !t.Hidden).OrderBy(t => t.Kind == "node" ? 0 : 1).FirstOrDefault();
            var insight = new TaskInsight {
                Title = text, DueOn = due, Tags = MemoTag.CopyOf(tags),
                DateLabel = primary == null ? null : primary.Text, ProjectEvent = primary != null && primary.Kind == "node",
                MonthOnly = due != null && MonthOnly,
                Tentative = due != null && !pickedDate && prior != null && prior.Tentative,
                Metric = prior != null && prior.Metric != null && (text == prepared.Text || text.Contains(prior.Metric)) ? prior.Metric : null
            };
            var result = new TaskDraft {
                CommitId = prepared.CommitId, OriginalText = original, Text = text, DueOn = due,
                Repeat = prepared.Repeat, ProjectId = projectId, ProjectChosen = pickedProject || prepared.ProjectChosen,
                Tags = MemoTag.CopyOf(tags), Insight = insight
            };
            submitting = true; confirm.IsEnabled = false;
            try { submit(result); }
            catch (ArgumentException e) { ShowError(e.Message); }
        }
    }
}
