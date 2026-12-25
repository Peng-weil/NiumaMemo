using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    internal static class PanelsTests
    {
        static T Find<T>(DependencyObject root, string name) where T : FrameworkElement
        {
            var item = root as T;
            if (item != null && AutomationProperties.GetName(item) == name) return item;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = Find<T>(VisualTreeHelper.GetChild(root, i), name);
                if (child != null) return child;
            }
            return null;
        }
        static void Layout(Window window)
        {
            var view = (FrameworkElement)window.Content;
            var rect = new Rect(0, 0, window.Width, window.Height);
            view.Measure(rect.Size); view.Arrange(rect); view.UpdateLayout();
        }
        static void Click(Window window, string name)
        {
            Layout(window);
            Button button = Find<Button>((FrameworkElement)window.Content, name);
            if (button == null || !button.IsEnabled) throw new Exception("找不到可用按钮 " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        public static void Run(Action<bool, string> check)
        {
            var note = new Note { Title = "资料", Markdown = new string('字', 250) + "项目验收", Created = "2027-06-15" };
            note.Drafts.Add(new TaskDraft { Text = "发送问卷" }); note.Normalize();
            var store = new NoteStore();
            var oldLog = new Note { Title = "旧日志", JournalDate = "2027-06-01", Trashed = true };
            store.Notes.Add(note); store.Notes.Add(oldLog);
            store.Notes.Add(new Note { Title = "新日志", JournalDate = oldLog.JournalDate });
            var controller = new Controller(Application.Current, store, null, null, false);
            var host = new NoteWindow(controller, note);
            var appearance = new AppearanceWindow(controller, host);
            var list = new NotesWindow(controller);
            try
            {
                Layout(appearance);
                var content = (FrameworkElement)appearance.Content;
                Find<Slider>(content, "便签字号").Value = 30;
                Find<CheckBox>(content, "加粗字体").IsChecked = true;
                Click(appearance, "夜色"); Layout(appearance);
                var sample = Find<TextBlock>(content, "字体和配色预览");
                check(note.Theme == "dark" && note.FontSize == 30 && sample.FontSize == 30 &&
                      sample.FontWeight == FontWeights.Bold && store.DefaultTheme == "slate",
                      "配色、字号和加粗实时预览，未主动设置时不改变新便签默认值");
                Click(appearance, "设为新便签的默认样式");
                bool changed = store.DefaultTheme == "dark" && store.DefaultBold;
                Click(appearance, "已设为默认  ·  撤销");
                Click(appearance, "还原打开面板时的便签样式");
                check(changed && store.DefaultTheme == "slate" && !store.DefaultBold && note.FontSize == 14 && !note.Bold &&
                      note.Theme == "slate" && note.Markdown.EndsWith("项目验收"), "新便签默认值和当前便签样式分别还原，正文不变");
                list.Refresh(); Layout(list);
                var query = Find<TextBox>((FrameworkElement)list.Content, "搜索便签");
                query.Text = "发送问卷"; Layout(list);
                check(Find<Button>((FrameworkElement)list.Content, "打开便签：资料") != null &&
                      NotesWindow.Preview(note, "验收").Contains("验收") && NotesWindow.Preview(note, "2027-06-15") != null,
                      "搜索可定位草稿、创建日期和长文本中的匹配片段");
                Click(list, "清空搜索"); Click(list, "查看回收站"); Layout(list);
                var restore = Find<Button>((FrameworkElement)list.Content, "恢复便签：旧日志");
                check(restore != null && (string)restore.Content == "恢复为便签" && oldLog.Trashed &&
                      Find<Button>((FrameworkElement)list.Content, "打开便签：旧日志") == null,
                      "浏览回收站不会自动恢复，已有同日日志时单独提供恢复为便签的按钮");
            }
            finally { controller.Exiting = true; list.Close(); appearance.Close(); host.Close(); controller.Dispose(); }
        }
    }
}
