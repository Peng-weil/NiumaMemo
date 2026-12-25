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
        StackPanel stagePanel;
        bool stagesOpen;
        FrameworkElement activeStep;
        internal FrameworkElement ActionAnchor { get { return activeStep ?? this; } }

        void UpdateStages(Palette p, bool finished)
        {
            activeStep = null;
            if (stagePanel != null) stagePanel.Children.Clear();
            if (!Task.HasStages) { stagesOpen = false; return; }
            if (stagePanel == null)
            {
                stagePanel = new StackPanel { Margin = new Thickness(1, 0, 0, 2) };
                Grid.SetRow(stagePanel, 2); Grid.SetColumn(stagePanel, 1); Grid.SetColumnSpan(stagePanel, 4);
                ((Grid)Child).Children.Add(stagePanel);
            }

            PlanStage next = Task.NextStage;
            int completed = Task.Stages.Count(s => s.Done);
            string count = completed + "/" + Task.Stages.Count;
            var header = StepLine();
            var toggle = Ui.Button("", (stagesOpen ? "收起阶段：" : "展开阶段：") + Task.Text, ToggleStages);
            AutomationProperties.SetAutomationId(toggle, "StageToggle");
            toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            toggle.MinHeight = 22; toggle.Padding = new Thickness(0, 0, 3, 0);
            toggle.BorderThickness = new Thickness(0);
            var content = new DockPanel();
            content.Children.Add(Ui.Glyph(stagesOpen ? "down" : "right", p.Muted, 14));
            var progress = Ui.Text(count, 11.5, p.Muted);
            progress.FontFamily = Ui.Figures;
            progress.Margin = new Thickness(2, 0, 7, 0);
            AutomationProperties.SetAutomationId(progress, "StageProgress");
            content.Children.Add(progress);
            bool compact = !stagesOpen && !finished && next != null;
            string title = compact ? next.Text : next == null ? "阶段已完成" : "阶段";
            var text = Ui.Text(title, 12, p.Muted);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            if (compact) AutomationProperties.SetAutomationId(text, "CurrentStage");
            content.Children.Add(compact ? LabelledStage(text, next, p) : (FrameworkElement)text);
            toggle.Content = content;
            toggle.ToolTip = (stagesOpen ? "收起阶段" : "展开阶段") + " · 已完成 " + count +
                (compact ? "\n当前阶段  " + next.Text : !finished && next == null ? "\n勾选总任务即可完成" : "");
            header.Children.Add(toggle);
            stagePanel.Children.Add(header);
            if (compact)
            {
                AddStepControls(header, next, p, false);
                activeStep = header;
            }
            else if (!finished)
            {
                var editSteps = Ui.Button("编辑阶段", "编辑阶段：" + Task.Text, delegate { owner.EditPlan(Task); });
                editSteps.FontSize = 11.5; editSteps.Foreground = Ui.Brush(p.Muted);
                editSteps.MinHeight = 22; editSteps.Padding = new Thickness(3, 0, 3, 0);
                editSteps.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(editSteps, 1); Grid.SetColumnSpan(editSteps, 2); header.Children.Add(editSteps);
            }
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
            return (FrameworkElement)stagePanel.Children[i + 1];
        }

        void ToggleStages()
        {
            stagesOpen = !stagesOpen;
            UpdateStages(Palette.Get(owner.Note.Theme), Group == WorkGroup.Finished);
            // Keep keyboard navigation on the disclosure instead of losing focus
            // when the old compact row is removed.
            if (IsVisible) ((Grid)stagePanel.Children[0]).Children[0].Focus();
        }

        static FrameworkElement LabelledStage(TextBlock name, PlanStage stage, Palette p)
        {
            if (String.IsNullOrEmpty(stage.DateLabel)) return name;
            var pair = new DockPanel();
            var badge = new Border { Margin = new Thickness(3, 0, 1, 0) };
            Ui.Milestone(badge, stage.DateLabel, p);
            if (!String.IsNullOrWhiteSpace(stage.OriginalText)) badge.ToolTip = "原文  " + stage.OriginalText;
            DockPanel.SetDock(badge, Dock.Right); pair.Children.Add(badge);
            pair.Children.Add(name);
            return pair;
        }

        // A fallback font can make a short Chinese date wider than its column.
        // Fit the full label within the date cell without growing into the checkbox.
        static readonly DataTemplate DateLabelTemplate = BuildDateLabelTemplate();
        static DataTemplate BuildDateLabelTemplate()
        {
            var scale = new FrameworkElementFactory(typeof(Viewbox));
            scale.SetValue(Viewbox.StretchDirectionProperty, StretchDirection.DownOnly);
            scale.SetValue(Viewbox.StretchProperty, Stretch.Uniform);
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
            scale.AppendChild(label);
            return new DataTemplate { VisualTree = scale };
        }

        static void FitDeadline(Button button)
        {
            button.MaxWidth = DateWidth - 1;
            button.HorizontalContentAlignment = HorizontalAlignment.Right;
            button.ContentTemplate = DateLabelTemplate;
        }

        static Grid StepLine()
        {
            var line = new Grid { MinHeight = 23 };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DateWidth) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CheckWidth) });
            return line;
        }

        void AddStepControls(Grid line, PlanStage stage, Palette p, bool finished)
        {
            DateTime? due = stage.DueDate;
            bool late = !finished && !stage.Done && due < day;
            bool urgent = !finished && !stage.Done && due == day;
            string caption = !due.HasValue ? "设置日期" : late ? ((day - due.Value).Days < 1000 ?
                "逾期 " + (day - due.Value).Days + "天" : "已逾期") :
                !finished && Task.DueDate == due && stage.DateLabel == null ? "同总截止" :
                TaskRecognition.DateText(due.Value, day, false);
            var deadline = Ui.Button(caption, "修改阶段日期：" + stage.Text, delegate { owner.EditPlan(Task, stage.Id); });
            AutomationProperties.SetAutomationId(deadline, "StageDate");
            deadline.MinHeight = 21; deadline.FontSize = 11.5;
            FitDeadline(deadline);
            deadline.HorizontalAlignment = HorizontalAlignment.Right;
            deadline.Margin = new Thickness(0, 0, 1, 0); deadline.Padding = new Thickness(1, 0, 3, 0);
            deadline.ToolTip = "阶段截止日 " + stage.DueOn + (finished ? "" : " · 编辑阶段");
            if (!String.IsNullOrEmpty(stage.OriginalText) && stage.OriginalText != stage.Text)
                deadline.ToolTip += "\n原文  " + stage.OriginalText;
            deadline.Foreground = Ui.Brush(late ? (p.Key == "dark" ? "#FFAA99" : "#B53A32") :
                urgent ? (p.Key == "dark" ? "#FFCC97" : "#A0581A") : p.Muted);
            deadline.Background = late ? Ui.Brush("#18EA4545") : urgent ? Ui.Brush("#20EFA33A") : Brushes.Transparent;
            if (finished)
            {
                // Preserve readable dates in history without implying an editable schedule.
                deadline.IsHitTestVisible = false;
                deadline.Focusable = false;
                AutomationProperties.SetName(deadline, "阶段截止日：" + stage.DueOn);
            }
            Grid.SetColumn(deadline, 1); line.Children.Add(deadline);

            var done = new CheckBox { VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, IsChecked = stage.Done, IsEnabled = !finished,
                Foreground = Ui.Brush(p.Key == "dark" ? "#78CFA2" : "#338461"),
                BorderBrush = check.BorderBrush, Background = check.Background };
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
            WorkGroup previous = Group;
            controller.Tasks.SetStageDone(Task, stage, complete, day);
            // Completing a near-term step can move the plan into a folded group.
            if (Group != previous) board.Reveal(Task);
        }
    }
}
