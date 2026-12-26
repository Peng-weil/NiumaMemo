using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pixels = System.Drawing.Size;
using Bounds = System.Drawing.Rectangle;

namespace LightNote
{
    internal static class FrameTests
    {
        public static void Run(string root, Action<bool, string> check)
        {
            Func<double, double, FramePart> hit = (x, y) => FrameMath.Hit(x, y, 344, 300);
            const FramePart tl = FramePart.Top | FramePart.Left, tr = FramePart.Top | FramePart.Right;
            const FramePart bl = FramePart.Bottom | FramePart.Left, br = FramePart.Bottom | FramePart.Right;
            check(hit(4.5, 100) == FramePart.Left && hit(339.5, 100) == FramePart.Right &&
                  hit(120, 4.5) == FramePart.Top && hit(120, 295.5) == FramePart.Bottom &&
                  hit(13, 13) == tl && hit(331, 13) == tr && hit(13, 287) == bl && hit(327, 283) == br,
                  "四边和四角分别识别，右下拖动区覆盖至少 18 个逻辑像素");
            check(hit(6, 100) == FramePart.None && hit(338, 100) == FramePart.None &&
                  hit(120, 6) == FramePart.None && hit(120, 294) == FramePart.None &&
                  hit(15, 15) == FramePart.None && hit(172, 150) == FramePart.None &&
                  hit(-1, 100) == FramePart.None && hit(344.1, 100) == FramePart.None,
                  "标题栏和正文内部不会被识别成缩放边框");
            var press = new CaptionPress();
            int xLimit = (int)Math.Ceiling(SystemParameters.MinimumHorizontalDragDistance * 1.5);
            int yLimit = (int)Math.Ceiling(SystemParameters.MinimumVerticalDragDistance * 1.5);
            press.Begin();
            check(press.Wait(xLimit - 1, 1 - yLimit, 1.5) && press.Finish(true) && !press.Pending,
                  "150% 缩放下单击便签标题允许轻微手抖，只在松手时改名");
            press.Begin();
            check(!press.Wait(-xLimit, 0, 1.5) && !press.Wait(0, 0, 1.5) && !press.Finish(true),
                  "拖动便签标题后即使回到原位也不进入改名");
            press.Begin();
            check(!press.Wait(0, yLimit, 1.5) && !press.Finish(true), "从标题竖直拖动便签不会误触改名");
            press.Begin();
            check(!press.Finish(false) && !press.Finish(true), "按住标题时取消或失去捕获，随后松手也不会改名");

            var start = new Bounds(-896, -214, 640, 480);
            var min = new Pixels(344, 300);
            var max = new Pixels(1000, 800);
            Func<FramePart, int, int, Bounds> offset = (part, x, y) => FrameMath.Offset(start, part, x, y, min, max);
            check(offset(FramePart.Move, 1, -1) == new Bounds(-895, -215, 640, 480) &&
                  offset(FramePart.Left, 1, 25) == new Bounds(-895, -214, 639, 480) &&
                  offset(FramePart.Top, 25, -1) == new Bounds(-896, -215, 640, 481) &&
                  offset(FramePart.Right, 1, 25) == new Bounds(-896, -214, 641, 480) &&
                  offset(FramePart.Bottom, 25, -1) == new Bounds(-896, -214, 640, 479),
                  "负坐标屏幕支持单像素移动和单边缩放，忽略无关方向的偏移");
            foreach (FramePart corner in new[] { tl, tr, bl, br })
            {
                bool left = (corner & FramePart.Left) != 0, top = (corner & FramePart.Top) != 0;
                int x = left ? 2000 : -2000, y = top ? 2000 : -2000;
                foreach (var size in new[] { min, max })
                {
                    int sign = size == min ? 1 : -1;
                    var expected = new Bounds(left ? start.Right - size.Width : start.Left,
                                              top ? start.Bottom - size.Height : start.Top, size.Width, size.Height);
                    check(offset(corner, x * sign, y * sign) == expected,
                          "角落缩放固定对角点 " + corner + " " + size.Width + "×" + size.Height);
                }
            }
            var main = new Bounds(0, 0, 1280, 840);
            var other = new Bounds(-1920, -250, 1920, 1080);
            var recovered = FrameMath.Reachable(start, new[] { main }, 1.5);
            check(FrameMath.Reachable(start, new[] { main, other }, 1.5) == start &&
                  recovered.Size == start.Size && main.Contains(new Bounds(recovered.X, recovered.Y, 147, 42)),
                  "150% 缩放下保留副屏位置，断开副屏后可从主屏拖动标题栏");
            using (var resource = typeof(FrameTests).Assembly.GetManifestResourceStream("LightNote.ico"))
            {
                var icons = new System.Windows.Media.Imaging.IconBitmapDecoder(resource,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                check(icons.Frames.All(f => f.PixelWidth == f.PixelHeight) && icons.Frames.Select(f => f.PixelWidth)
                    .OrderBy(w => w).SequenceEqual(new[] {16,20,24,32,40,48,64,96,128,256}), "嵌入图标包含十种独立尺寸");
            }
            CheckMigration(root, check);
            CheckLayout(344, 300, check);
            CheckLayout(512, 558, check);
        }

        static void CheckMigration(string root, Action<bool, string> check)
        {
            string folder = Path.Combine(root, "frame-v7");
            var file = new Persistence(folder);
            var legacy = new NoteStore { Version = 7, Projects = Project.Samples() };
            var note = new Note { Left = -912.5, Top = 46.25, Width = 538.4, Height = 582.4 };
            note.Drafts.Add(new TaskDraft { Text = "未提交的资料", ProjectId = legacy.Projects[0].Id, DueOn = "2027-05-12" });
            legacy.Notes.Add(note);
            file.Save(legacy);
            byte[] original = File.ReadAllBytes(file.FilePath);
            var current = file.Load();
            var moved = current.Notes.Single();
            check(current.Version == NoteStore.CurrentVersion && moved.Left == -899.5 && moved.Top == 59.25 &&
                  Math.Abs(moved.Width - 512.4) < 0.001 && Math.Abs(moved.Height - 556.4) < 0.001,
                  "升级时去掉旧窗体的 13 像素外边距，保留小数位置及可见区域大小");
            file.Save(current);
            var reopened = file.Load().Notes.Single();
            var draft = reopened.Drafts.Single();
            check(reopened.Id == note.Id && reopened.Left == moved.Left && reopened.Top == moved.Top &&
                  reopened.Width == moved.Width && reopened.Height == moved.Height &&
                  draft.Text == "未提交的资料" && draft.ProjectId == legacy.Projects[0].Id && draft.DueOn == "2027-05-12" &&
                  File.ReadAllBytes(Path.Combine(folder, "notes.before-frame.json")).SequenceEqual(original),
                  "重开不重复调整尺寸，保留原文件、草稿、项目和截止日");
        }

        static FrameworkElement Find(DependencyObject root, string name)
        {
            if (AutomationProperties.GetName(root) == name) return root as FrameworkElement;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
            {
                var child = Find(VisualTreeHelper.GetChild(root, i), name);
                if (child != null) return child;
            }
            return null;
        }

        static void CheckLayout(int width, int height, Action<bool, string> check)
        {
            var store = new NoteStore();
            var note = new Note { Width = width, Height = height, Title = "便签 1" };
            store.Notes.Add(note);
            var controller = new Controller(Application.Current, store, null, null, false);
            var window = new NoteWindow(controller, note);
            try
            {
                var content = (FrameworkElement)window.Content;
                var rect = new Rect(0, 0, width, height);
                Action layout = delegate { content.Measure(rect.Size); content.Arrange(rect); content.UpdateLayout(); };
                layout();
                var input = (TextBox)Find(content, "新增任务 1");
                input.Text = "核对会议纪要";
                layout();
                var caption = (Button)Find(content, "重命名便签");
                var mark = Find(content, "拖动便签");
                double initialWidth = caption.ActualWidth;
                window.ShowTasks(DateTime.Today.AddYears(1)); layout();
                double yearWidth = caption.ActualWidth;
                bool yearFits = yearWidth >= initialWidth - 1;
                window.ShowTasks(DateTime.Today); layout();
                check(caption.Visibility == Visibility.Visible && caption.ActualWidth >= 28 &&
                    yearFits && ((TextBlock)caption.Content).Text == note.Title && (caption.ToolTip as string).Contains("拖动"),
                    width + " 宽的标题可单击，切到跨年日期不挤掉便签名，悬停提示改名和移动（" +
                    initialWidth + " → " + yearWidth + "）");
                caption.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                var editor = (TextBox)Find(content, "便签名称");
                var nameBounds = editor.TransformToAncestor(content).TransformBounds(new Rect(editor.RenderSize));
                var header = (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(caption));
                check(editor.SelectionLength == editor.Text.Length && editor.Text == "便签 1" &&
                    nameBounds.Bottom <= 38 && nameBounds.Width > 75 && rect.Contains(nameBounds) &&
                    header.Cursor == Cursors.SizeAll && mark.IsHitTestVisible && mark.ActualWidth >= 20 &&
                    mark.TransformToAncestor(content).TransformBounds(new Rect(mark.RenderSize)).Right < nameBounds.Left,
                    width + " 宽时单击标题原位全选，顶栏仍保留可拖动的图标和空白区域");
                editor.Text = "临时名称";
                check(window.HandleCaptionKey(Key.Escape) && note.Title == "便签 1" &&
                    !window.HandleCaptionKey(Key.Escape) && Find(content, "便签名称") == null,
                    "Esc 放弃标题修改，关闭后不再拦截快捷键");
                store.Notes.Add(new Note { Title = "其他便签" });
                window.Rename(); layout();
                editor = (TextBox)Find(content, "便签名称"); editor.Text = "  其他便签 ";
                window.HandleCaptionKey(Key.Enter);
                bool rejected = note.Title == "便签 1" && Find(content, "便签名称") == editor;
                editor.Text = "  "; window.HandleCaptionKey(Key.Enter);
                check(rejected && note.Title == "便签 1" && Find(content, "便签名称") == editor,
                    "同名或空白标题均不能覆盖原名，回车后可以原位继续修改");
                editor.Text = "  " + new string('甲', 70) + "  ";
                window.HandleCaptionKey(Key.Enter); layout();
                var titleBounds = caption.TransformToAncestor(content).TransformBounds(new Rect(caption.RenderSize));
                var date = Find(content, "查看日期");
                check(note.Title == new string('甲', 70) && window.Title.EndsWith(note.Title) &&
                    caption.Visibility == Visibility.Visible && date.Visibility == Visibility.Visible &&
                    titleBounds.Right <= date.TransformToAncestor(content).Transform(new Point()).X &&
                    input.Text == "核对会议纪要" && !store.PlannerTasks.Any(),
                    width + " 宽的长标题回车改名后自动截断显示，保留日期和未提交的草稿");
                window.ShowNotes(); layout();
                caption.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                ((TextBox)Find(content, "便签名称")).Text = "记录";
                window.CommitEditing(); layout();
                check(note.Title == "记录" && note.View == "note" && Find(content, "便签名称") == null,
                    "笔记页也可改名，退出或同步前提交有效编辑");
                window.FocusComposer(); layout();
                var names = new[] { "任务", "笔记", "查看日期", "新增任务 1", "设置项目 1", "设置截止日期 1", "设置重复 1", "添加任务 1" };
                bool fits = names.All(name =>
                {
                    var element = Find(content, name);
                    if (element == null || !element.IsEnabled || element.Visibility != Visibility.Visible ||
                        element.ActualWidth < 1 || element.ActualHeight < 1) return false;
                    var bounds = element.TransformToAncestor(content).TransformBounds(new Rect(element.RenderSize));
                    return rect.Contains(bounds);
                });
                ((Button)Find(content, "添加任务 1")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                layout();
                check(fits && store.PlannerTasks.Single().Text == "核对会议纪要" && input.Text == "",
                      width + "×" + height + " 离屏布局中入口和任务控件均位于窗口内，添加后输入框可继续使用");
                ((Button)Find(content, "查看日期")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                layout();
                var head = Find(content, "关闭日期选择");
                var apply = Find(content, "确认输入的日期");
                var top = head.TransformToAncestor(content).TransformBounds(new Rect(head.RenderSize));
                var bottom = apply.TransformToAncestor(content).TransformBounds(new Rect(apply.RenderSize));
                check(rect.Contains(top) && rect.Contains(bottom) && top.Bottom < bottom.Top && bottom.Height >= 20,
                    width + "×" + height + " 日历顶部和确认按钮可见");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }
    }
}
