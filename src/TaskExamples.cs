using System;
using System.Windows;
using System.Windows.Controls;

namespace LightNote
{
    public sealed partial class NoteWindow
    {
        internal bool FirstTask
        {
            get
            {
                var store = controller.Store;
                return !store.TaskGuideDismissed && store.PlannerTasks.Count == 0 && store.Notes.Count == 1 &&
                    store.Projects.Count == 0 && selectedDay == DateTime.Today && Note.ProjectFilter == null &&
                    String.IsNullOrWhiteSpace(Note.Markdown) && String.IsNullOrEmpty(Note.RichText) && Note.Drafts.Count == 1;
            }
        }
        internal bool CanFillExample { get { return composer.CanFillExample; } }
        internal void RefreshTaskGuide()
        {
            // The composer builds its first row before the board exists.
            if (board != null) board.RefreshGuide();
        }

        void ShowTaskExamples()
        {
            ShowOverlay(TaskExamples(true), 366, more);
        }

        internal StackPanel TaskExamples(bool popup)
        {
            var panel = new StackPanel {
                MaxWidth = 380, VerticalAlignment = VerticalAlignment.Top,
                Margin = popup ? new Thickness(14, 10, 14, 13) : new Thickness(9, 9, 9, 2)
            };
            var header = TwoColumns();
            var title = Ui.Text(popup ? "任务示例" : "写下第一条任务", 14, palette.Ink);
            title.FontWeight = FontWeights.SemiBold;
            header.Children.Add(title);
            Button close;
            if (popup)
                close = Ui.IconButton("close", "关闭任务示例", palette.Muted, delegate { CloseOverlay(true); });
            else
            {
                close = Ui.Button("跳过", "跳过任务示例", delegate {
                    controller.Store.TaskGuideDismissed = true;
                    controller.Changed(); RefreshTaskGuide(); composer.FocusFirst();
                });
                close.ToolTip = "以后可从右上角「…」查看任务示例";
                close.MinHeight = 25; close.Padding = new Thickness(6, 1, 6, 1);
                close.FontSize = 12; close.Foreground = Ui.Brush(palette.Muted);
            }
            Grid.SetColumn(close, 1); header.Children.Add(close); panel.Children.Add(header);

            bool enabled = composer.CanFillExample;
            string instruction = popup ? "点选示例后可以改写，按回车添加。" : "直接输入或点选示例，按回车添加。";
            var prompt = Ui.Text(enabled ? instruction : "输入框里已有内容或设置，以下示例仅供查看。", 12, palette.Muted);
            prompt.TextWrapping = TextWrapping.Wrap;
            prompt.Margin = new Thickness(0, 0, 0, 5); panel.Children.Add(prompt);
            ExampleRow(panel, "整理会议纪要", "今日待办", popup, enabled);
            ExampleRow(panel, "明天提交周报", "近期截止", popup, enabled);
            ExampleRow(panel, "下月中旬交初稿", "长期任务", popup, enabled);

            var tip = Ui.Text(popup ? "点「项目」分类，点日历改日期，点双箭头设重复。\n长计划可用左下角的「分阶段任务」拆开做。" :
                "没写日期的任务会自动顺延，直到勾选完成。", 11.5, palette.Muted);
            tip.TextWrapping = TextWrapping.Wrap; tip.Margin = new Thickness(0, 5, 0, 0);
            panel.Children.Add(tip);
            return panel;
        }

        void ExampleRow(StackPanel panel, string text, string group, bool popup, bool enabled)
        {
            // Use the actual offline parser so the displayed date matches the composer.
            DateTime day = controller.SchedulingDay(selectedDay), due;
            var preview = TaskRecognition.Prepare(new TaskDraft { Text = text }, day, null);
            if (Planner.TryDate(preview.DueOn, day, out due))
                group += "  " + TaskRecognition.DateText(due, day, false);
            var line = TwoColumns();
            var sample = Ui.Text(text, 13, palette.Ink);
            sample.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(sample);
            var result = new StackPanel { Orientation = Orientation.Horizontal };
            result.Children.Add(Ui.Text(group, 11.5, palette.Muted));
            Grid.SetColumn(result, 1); line.Children.Add(result);
            if (!enabled)
            {
                line.Margin = new Thickness(0, 7, 0, 7);
                panel.Children.Add(line); return;
            }
            var arrow = Ui.Glyph("fill", palette.Muted, 14);
            arrow.Margin = new Thickness(10, 0, 0, 0); result.Children.Add(arrow);
            var button = Ui.Button("", "填入示例 " + text, delegate {
                if (popup) CloseOverlay(false);
                composer.FillExample(text);
            });
            button.Content = line;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Foreground = Ui.Brush(palette.Ink);
            button.BorderBrush = Ui.Brush(palette.Line);
            button.Background = Ui.Brush(palette.Key == "dark" ? "#272729" : "#80FFFFFF");
            button.Margin = new Thickness(0, 2, 0, 2);
            button.MinHeight = 30; button.Padding = new Thickness(10, 3, 8, 3);
            button.ToolTip = "填入输入框，可编辑后再添加";
            panel.Children.Add(button);
        }
    }
}
