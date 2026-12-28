using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    public sealed partial class TaskRowView
    {
        // Both levels share these columns so dates and checkboxes stay aligned.
        const double DateWidth = 69, CheckWidth = 24;
        // A 21-unit box centered in a 24-unit column has a half-pixel offset.
        // With nested grids WPF can round that in opposite directions at 100% DPI.
        static readonly Thickness CheckInset = new Thickness(0, 0, 1, 0);
        StackPanel stagePanel;
        bool stagesOpen = true;
        Button stageToggle;
        TextBlock progress;
        FrameworkElement activeStep;
        internal FrameworkElement ActionAnchor { get { return activeStep ?? this; } }

        void BuildStages(Grid row, DockPanel body)
        {
            progress = Ui.Text("", 11.5, "#808080");
            progress.FontFamily = Ui.Figures;
            progress.Margin = new Thickness(3, 0, 0, 0);
            AutomationProperties.SetAutomationId(progress, "StageProgress");
            DockPanel.SetDock(progress, Dock.Right); body.Children.Add(progress);
            stageToggle = Ui.Button("", "收起阶段", ToggleStages);
            stageToggle.Width = 21; stageToggle.MinHeight = 22;
            stageToggle.HorizontalAlignment = HorizontalAlignment.Right;
            stageToggle.VerticalAlignment = VerticalAlignment.Center;
            stageToggle.Margin = CheckInset;
            stageToggle.BorderThickness = stageToggle.Padding = new Thickness(0);
            AutomationProperties.SetAutomationId(stageToggle, "StageToggle");
            Grid.SetColumn(stageToggle, 4); row.Children.Add(stageToggle);
            stagePanel = new StackPanel { Margin = new Thickness(1, 0, 0, 3) };
            Grid.SetRow(stagePanel, 2); Grid.SetColumn(stagePanel, 1); Grid.SetColumnSpan(stagePanel, 4);
            row.Children.Add(stagePanel);
        }

        void UpdateStages(Palette p, bool finished)
        {
            activeStep = null;
            stagePanel.Children.Clear();
            // A check-in from a former repeating schedule is independent of the plan.
            bool plan = Task.HasStages && (!finished || WorkDates.ShowsFinalCompletion(Task, day));
            check.Visibility = plan ? Visibility.Collapsed : Visibility.Visible;
            stageToggle.Visibility = progress.Visibility = plan ? Visibility.Visible : Visibility.Collapsed;
            stagePanel.Visibility = plan && stagesOpen ? Visibility.Visible : Visibility.Collapsed;
            if (!plan) return;

            PlanStage next = Task.NextStage;
            string count = Task.Stages.Count(s => s.Done) + "/" + Task.Stages.Count;
            progress.Text = count; progress.Foreground = Ui.Brush(p.Muted);
            stageToggle.Content = Ui.Glyph(stagesOpen ? "down" : "right", p.Muted, 14);
            string action = stagesOpen ? "收起阶段" : "展开阶段";
            AutomationProperties.SetName(stageToggle, action + "：" + Task.Text);
            stageToggle.ToolTip = progress.ToolTip = action + " · 已完成 " + count +
                (Task.ClosedEarly ? "\n此前已提前完成，可右键重新打开" :
                next == null ? "" : "\n当前阶段  " + next.Text);
            if (!stagesOpen) return;

            for (int i = 0; i < Task.Stages.Count; i++)
            {
                PlanStage stage = Task.Stages[i];
                var line = StepLine();
                var caption = new DockPanel { Margin = new Thickness(4, 2, 4, 2) };
                var index = Ui.Text((i + 1).ToString("00"), 11, p.Muted);
                index.FontFamily = Ui.Figures; index.Margin = new Thickness(7, 0, 8, 0);
                caption.Children.Add(index);
                var name = Ui.Text(stage.Text, 12.5, stage.Done || finished ? p.Muted : p.Ink);
                name.FontFamily = label.FontFamily;
                name.TextWrapping = TextWrapping.Wrap;
                if (stage.Done) name.TextDecorations = TextDecorations.Strikethrough;
                if (next == stage && !finished)
                {
                    activeStep = line;
                    AutomationProperties.SetAutomationId(name, "CurrentStage");
                }
                caption.Children.Add(LabelledStage(name, stage, p));
                line.Children.Add(new Border { BorderBrush = Ui.Brush(p.Line), Child = caption,
                    BorderThickness = new Thickness(1, 0, 0, 0), Margin = new Thickness(6, 0, 0, 0) });
                AddStepControls(line, stage, p, finished);
                stagePanel.Children.Add(line);
            }
        }

        internal FrameworkElement MatchAnchor(string id)
        {
            if (String.IsNullOrEmpty(id) || !Task.HasStages) return this;
            int i = Task.Stages.FindIndex(s => s.Id == id);
            if (i < 0) return this;
            stagesOpen = true;
            UpdateStages(Palette.Get(owner.Note.Theme), Group == WorkGroup.Finished);
            return i < stagePanel.Children.Count ? (FrameworkElement)stagePanel.Children[i] : this;
        }

        void ToggleStages()
        {
            stagesOpen = !stagesOpen;
            UpdateStages(Palette.Get(owner.Note.Theme), Group == WorkGroup.Finished);
        }

        static FrameworkElement LabelledStage(TextBlock name, PlanStage stage, Palette p)
        {
            if (String.IsNullOrEmpty(stage.DateLabel)) return name;
            var pair = new WrapPanel();
            var badge = new Border { Margin = new Thickness(3, 0, 1, 0) };
            Ui.Milestone(badge, stage.DateLabel, p);
            if (!String.IsNullOrWhiteSpace(stage.OriginalText)) badge.ToolTip = "原文  " + stage.OriginalText;
            pair.Children.Add(name); pair.Children.Add(badge);
            return pair;
        }

        static Grid StepLine()
        {
            var line = new Grid { MinHeight = 23 };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DateWidth) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CheckWidth) });
            return line;
        }

        static void StyleCheck(CheckBox box, Palette p)
        {
            box.Foreground = Ui.Brush(p.Key == "dark" ? "#78CFA2" : "#338461");
            box.Background = Ui.Brush(p.Paper);
            box.BorderBrush = Ui.Brush(p.Key == "slate" ? "#9D9E99" : p.Muted);
        }

        void StyleDate(Button target, Palette p, string caption, DateTime? reminder, bool readOnly)
        {
            bool late = reminder < day, urgent = reminder == day;
            if (late) caption = (day - reminder.Value).Days < 1000 ? "逾期 " + (day - reminder.Value).Days + "天" : "已逾期";
            bool numeric = caption.Length > 0 && caption.Contains(".");
            target.Content = caption.Length > 0 ? (object)caption : Ui.Glyph("calendar", p.Muted, 14);
            target.FontFamily = numeric ? Ui.Figures : Ui.InterfaceFont;
            target.FontSize = numeric && caption.Length <= 5 ? 12.5 : caption.Length >= 9 ? 10.5 : 11;
            target.MinHeight = 21; target.VerticalAlignment = VerticalAlignment.Center;
            target.HorizontalAlignment = HorizontalAlignment.Right;
            target.Margin = CheckInset; target.Padding = new Thickness(1, 1, 3, 1);
            target.Foreground = Ui.Brush(late ? (p.Key == "dark" ? "#FFAA99" : "#B53A32") :
                urgent ? (p.Key == "dark" ? "#FFCC97" : "#A0581A") : p.Muted);
            target.Background = late ? Ui.Brush("#18EA4545") : urgent ? Ui.Brush("#20EFA33A") : Brushes.Transparent;
            target.Focusable = target.IsHitTestVisible = !readOnly;
        }

        void AddStepControls(Grid line, PlanStage stage, Palette p, bool finished)
        {
            DateTime? due = stage.DueDate;
            string caption = due.HasValue ? TaskRecognition.DateText(due.Value, day, false) : "设置日期";
            var deadline = Ui.Button("", "修改阶段日期：" + stage.Text, delegate { owner.EditPlan(Task, stage.Id); });
            AutomationProperties.SetAutomationId(deadline, "StageDate");
            deadline.ToolTip = "阶段截止日 " + stage.DueOn + (finished ? "" : " · 编辑阶段");
            if (!String.IsNullOrEmpty(stage.OriginalText) && stage.OriginalText != stage.Text)
                deadline.ToolTip += "\n原文  " + stage.OriginalText;
            StyleDate(deadline, p, caption, finished || stage.Done ? null : due, finished);
            if (finished) AutomationProperties.SetName(deadline, "阶段截止日：" + stage.DueOn);
            Grid.SetColumn(deadline, 1); line.Children.Add(deadline);

            var done = new CheckBox { VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = CheckInset, IsChecked = stage.Done, IsEnabled = !Task.ClosedEarly };
            StyleCheck(done, p);
            AutomationProperties.SetAutomationId(done, "StageCompletion");
            string name = (stage.Done ? "取消完成阶段：" : "完成阶段：") + stage.Text;
            AutomationProperties.SetName(done, name);
            done.ToolTip = name + (stage.Done ? "\n完成于 " + stage.CompletedOn : "");
            done.Checked += delegate { ChangeStage(stage, true); };
            done.Unchecked += delegate { ChangeStage(stage, false); };
            Grid.SetColumn(done, 2); line.Children.Add(done);
        }

        void ChangeStage(PlanStage stage, bool complete)
        {
            PlanStage previous = Task.NextStage;
            controller.Tasks.SetStageDone(Task, stage, complete, day);
            // The next deadline can move the plan far down even within one project.
            if (!Task.Done && Task.NextStage != previous) board.Reveal(Task);
        }
    }
}
