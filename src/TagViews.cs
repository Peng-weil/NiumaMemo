using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightNote
{
    internal static class TagViews
    {
        internal static Button Create(string name, Action edit)
        {
            var button = Ui.Button("", name, edit);
            button.MinHeight = 22;
            button.BorderThickness = button.Padding = new Thickness(0);
            button.HorizontalAlignment = HorizontalAlignment.Right;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.MaxWidth = 144;
            button.Cursor = Cursors.Hand;
            return button;
        }

        internal static void Render(Button button, List<MemoTag> tags, Palette p, bool preview)
        {
            var shown = tags.Where(t => !t.Hidden).OrderBy(t => t.Kind == "time" ? 0 : 1).ToList();
            button.Visibility = shown.Count > 0 || preview ? Visibility.Visible : Visibility.Collapsed;
            if (button.Visibility == Visibility.Collapsed) { button.Content = null; return; }
            var strip = new WrapPanel { IsHitTestVisible = false };
            foreach (var tag in shown)
            {
                var chip = new Border { Margin = new Thickness(2, 1, 2, 1) };
                Ui.Milestone(chip, tag.Text, p, tag.Kind);
                AutomationProperties.SetHelpText(chip, tag.Category + "标签");
                strip.Children.Add(chip);
            }
            if (shown.Count == 0)
            {
                var text = Ui.Text(tags.Count > 0 ? "标签 0/" + tags.Count : "＋ 标签", 11.5, p.Muted);
                text.Margin = new Thickness(4, 0, 4, 0); strip.Children.Add(text);
            }
            button.Content = strip;
            var lines = tags.Select(t => t.Category + "  " + t.Text + (t.Hidden ? "（已隐藏）" : "")).ToList();
            lines.Add("点击编辑标签");
            string tip = String.Join("\n", lines);
            button.ToolTip = new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 270 };
            AutomationProperties.SetHelpText(button, tip);
        }
    }

    public sealed partial class NoteWindow
    {
        internal void ShowTags(List<MemoTag> initial, IInputElement back, Action<List<MemoTag>> save)
        {
            var editor = new TagEditor(palette, MemoTag.CopyOf(initial), delegate(List<MemoTag> values) {
                CloseOverlay(true);
                try { save(values); }
                catch (ArgumentException e) { Notice(e.Message); }
            }, delegate { CloseOverlay(true); });
            ShowOverlay(editor, 344, back);
        }

        internal void EditTags(PlannerTask task, IInputElement back)
        {
            if (controller.RecognitionStatus(task) != null)
            {
                controller.CancelRecognition(task);
                RefreshPlanner();
            }
            ShowTags(MemoTag.Read(task), back, delegate(List<MemoTag> tags) {
                controller.Tasks.SetTags(task, tags);
                controller.SaveCommand();
            });
        }
    }
}
