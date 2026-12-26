using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LightNote
{
    internal static partial class ExperienceTests
    {
        static FrameworkElement ArchiveLayout(Window window, string folder, string name)
        {
            var view = (FrameworkElement)window.Content;
            view.Measure(new Size(window.Width, 800));
            var bounds = new Rect(0, 0, window.Width, Math.Ceiling(view.DesiredSize.Height));
            view.Arrange(bounds); view.UpdateLayout();
            foreach (var button in Visible<Button>(view))
            {
                var rect = button.TransformToAncestor(view).TransformBounds(new Rect(button.RenderSize));
                if (!bounds.Contains(rect) || rect.Width < 18 || rect.Height < 20)
                    throw new Exception("存档窗口按钮越界 " + AutomationProperties.GetName(button));
            }
            var image = new RenderTargetBitmap((int)bounds.Width * 2, (int)bounds.Height * 2, 192, 192, PixelFormats.Pbgra32);
            image.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(Path.Combine(folder, name + ".png"))) encoder.Save(file);
            return view;
        }
        internal static void ArchiveUi(string folder, Action<bool,string> check)
        {
            var dir = Path.Combine(folder, "ui-sync");
            var p = new Persistence(dir);
            var store = new NoteStore();
            var note = store.CreateBlank(); note.Width = 344; note.Height = 300;
            p.Save(store);
            var controller = new Controller(Application.Current, store, p, null, false);
            var w = controller.GetWindow(note);
            try
            {
                var task = controller.Tasks.Add(new[] { new TaskDraft { Text = "检查进度" } }, DateTime.Today, note.Id).Single();
                controller.Tasks.Complete(task, true, DateTime.Today);
                var view = (FrameworkElement)w.Content;
                var bounds = new Rect(0, 0, 344, 300);
                Action arrange = delegate { view.Measure(bounds.Size); view.Arrange(bounds); view.UpdateLayout(); };
                arrange(); w.OpenMenu(); arrange();
                var sync = Named<Button>(view, "存档与同步");
                var last = Named<Button>(view, "退出牛马备忘录");
                check(bounds.Contains(sync.TransformToAncestor(view).TransformBounds(new Rect(sync.RenderSize))) &&
                    bounds.Contains(last.TransformToAncestor(view).TransformBounds(new Rect(last.RenderSize))),
                    "最小窗口中带撤销选项的完整菜单仍可使用存档与退出");
                controller.Flush();
            }
            finally { controller.Dispose(); w.Close(); }
            var form = new ArchiveWindow(store, p);
            var first = ArchiveLayout(form, dir, "start");
            check(new[] { "创建存档", "选择存档", "导出备份", "恢复备份" }.All(x => Named<Button>(first, x).IsEnabled),
                "未关联时显示新建、选择和独立备份入口");
            form.Close();

            string path = Path.Combine(dir, "工作.niuma");
            new ArchiveExchange(p, store).Create(path, "");
            store = p.Load();
            store.PlannerTasks.Single().Text = "更新进度";
            p.Save(store);
            form = new ArchiveWindow(store, p);
            var linked = ArchiveLayout(form, dir, "linked");
            check(Visible<TextBlock>(linked).Any(t => t.Text.Contains("1 项改动待同步")) &&
                Named<Button>(linked, "立即同步").IsEnabled, "已关联时显示待同步改动数和立即同步入口");
            Named<Button>(linked, "立即同步").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(form.Exchange != null && form.Exchange.Sent == 1 && ArchiveDocument.Load(ArchiveFile.Read(path), "").Data.Tasks.Single().Text == "更新进度" &&
                ArchiveExchange.Status(p.Load()).Contains("无待同步"), "真实同步按钮能写回已绑定存档并清除待同步状态");

            var choice = ArchivePrompts.ChoiceWindow(null, "提交项目报告", "截止日期", "2030-01-20", "2030-01-22");
            var conflict = ArchiveLayout(choice, dir, "conflict");
            check(Visible<Button>(conflict).All(b => !b.IsDefault) && choice.Selection == null,
                "冲突对话框不会用回车默认覆盖任何一边");
            Named<Button>(conflict, "采用存档版本").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(choice.Selection == true, "冲突窗口能明确采用存档中的修改");
            var password = ArchivePrompts.PasswordWindow(null, true, "工作.niuma");
            var fields = ArchiveLayout(password, dir, "password");
            Named<PasswordBox>(fields, "存档密码").Password = Guid.NewGuid().ToString("N");
            Named<Button>(fields, "加密并继续").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(password.Secret == null && Visible<TextBlock>(fields).Any(t => t.Text.Contains("不一致")),
                "新建时两次密码不一致会提示，不能继续写入");
            password.Close();
        }
    }
}
