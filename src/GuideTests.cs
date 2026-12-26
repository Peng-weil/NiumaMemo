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
        static void GuideSnapshot(FrameworkElement view, string path)
        {
            var image = new RenderTargetBitmap((int)view.ActualWidth * 2, (int)view.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
            image.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(path)) encoder.Save(file);
        }

        internal static void TaskGuide(string root, Action<bool,string> check)
        {
            var folder = Path.Combine(root, "task-guide");
            var disk = new Persistence(folder);
            var store = disk.Load();
            var note = store.CreateBlank();
            store.Welcomed = true; // Installed but never used before this update.
            using (var controller = new Controller(Application.Current, store, disk, null, false))
            {
                var host = controller.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)host.Content;
                    var bounds = new Rect(0, 0, note.Width, note.Height);
                    Action layout = delegate { view.Measure(bounds.Size); view.Arrange(bounds); view.UpdateLayout(); };
                    Action<string> click = name => {
                        layout(); var button = Named<Button>(view, name);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    Func<FeatureGuide> popup = () => Visible<FeatureGuide>(view).SingleOrDefault();
                    layout();
                    var input = Named<TextBox>(view, "新增任务 1");
                    host.ShowTasks(DateTime.Today.AddDays(-1)); layout();
                    check(!host.TryShowFirstGuide() && popup() == null, "查看历史日期不出现新手引导");
                    host.ShowTasks(DateTime.Today); layout();
                    input.Text = "不应覆盖"; check(!host.TryShowFirstGuide(), "已有草稿的用户不会被自动打断");
                    input.Clear();
                    note.Markdown = "已有笔记";
                    check(!host.TryShowFirstGuide(), "已有笔记的用户无需重看使用指引");
                    note.Markdown = "";
                    store.PlannerTasks.Add(new PlannerTask { NoteId = note.Id, Text = "已有任务" });
                    check(!host.TryShowFirstGuide(), "已有任务的用户不自动弹出指引");
                    store.PlannerTasks.Clear();
                    note.Drafts.Single().Repeat = "daily";
                    check(!host.TryShowFirstGuide(), "有重复设置的输入框不弹首次指引");
                    note.Drafts.Single().Repeat = null; host.Render(); layout();
                    check(host.TryShowFirstGuide(), "曾打开旧版但未开始使用的空白便签也能看到新指引");
                    layout(); controller.Flush();
                    check(popup() != null && !Visible<TaskRowView>(view).Any() &&
                        Visible<TextBlock>(view).Any(t => t.Text == "暂无待办") &&
                        !Visible<Button>(view).Any(b => AutomationProperties.GetName(b).StartsWith("填入示例")) &&
                        input.Text == "" && store.PlannerTasks.Count == 0 && store.Projects.Count == 0,
                        "首次使用只弹出指引，列表保留空状态，输入框和数据均无示例");
                    string[] targets = { "新增任务 1", "设置项目 1", "分阶段任务", "笔记", "便签菜单" };
                    foreach (var variant in new[] { "slate", "dark" })
                    {
                        if (variant == "dark")
                        {
                            note.Theme = variant; host.Render();
                            bounds = new Rect(0, 0, Note.MinNoteWidth, Note.MinNoteHeight);
                            layout(); host.OpenMenu(); click("使用指引");
                        }
                        bool fits = true;
                        for (int i = 0; i < targets.Length; i++)
                        {
                            layout();
                            var guide = popup();
                            var target = Named<FrameworkElement>(view, targets[i]);
                            Rect box = target.TransformToAncestor(view)
                                .TransformBounds(new Rect(target.RenderSize));
                            var hole = guide.TransformToAncestor(view).TransformBounds(guide.Spotlight);
                            var dialog = guide.TransformToAncestor(view).TransformBounds(guide.DialogBounds);
                            fits &= !hole.IsEmpty && hole.Contains(new Point(box.Left + box.Width/2, box.Top + box.Height/2)) &&
                                bounds.Contains(dialog) && !hole.IntersectsWith(dialog) && dialog.Width >= 270 &&
                                Visible<Button>(guide).All(b => dialog.Contains(b.TransformToAncestor(view).TransformBounds(new Rect(b.RenderSize))));
                            if (!fits) throw new Exception("指引位置异常 " + targets[i] + " target=" + box + " hole=" + hole + " dialog=" + dialog);
                            GuideSnapshot(view, Path.Combine(folder, variant + "-" + (i + 1) + ".png"));
                            if (i == 1)
                            {
                                click("上一步");
                                check(Visible<TextBlock>(popup()).Any(t => t.Text == "1 / 5"), "指引可以返回上一步 " + variant);
                                click("下一步");
                            }
                            click(i == targets.Length - 1 ? "完成" : "下一步");
                        }
                        check(fits && popup() == null && !host.TryShowFirstGuide(),
                            "五步弹窗准确指向真实控件，不遮挡目标且完成后不会再弹出 " + variant);
                    }
                    controller.Flush();
                    check(disk.Load().TaskGuideDismissed && input.Text == "" && !store.PlannerTasks.Any() &&
                        !File.ReadAllText(disk.FilePath).Contains("使用指引"), "引导仅记住已看过，不写入正文或任务");
                    input.Text = "明天提交周报"; layout();
                    check(Named<Button>(view, "调整识别日期 1").IsEnabled, "关闭引导后直接输入仍然显示离线日期预览");
                    host.OpenMenu(); click("使用指引"); click("下一步"); click("跳过指引");
                    check(input.Text == "明天提交周报" && popup() == null && !store.PlannerTasks.Any(), "中途跳过不填入或提交已有草稿");
                    input.Text = "下月中旬交终稿"; click("添加任务 1");
                    TaskReviewTests.ConfirmIfOpen(view);
                    var task = store.PlannerTasks.Single();
                    check(task.Text == "交终稿" && task.DueDate == new DateTime(DateTime.Today.Year, DateTime.Today.Month, 15).AddMonths(1) &&
                        WorkDates.Group(task, DateTime.Today) == WorkGroup.Later && popup() == null,
                        "手动输入下月中旬，按下月十五日进入长期任务");
                    check(Visible<TextBlock>(view).Any(t => t.Text.Contains("勾右侧方框完成")),
                        "首次成功添加后提示怎么编辑和完成任务");
                    controller.Tasks.Remove(task); layout(); controller.Flush();
                    check(!host.TryShowFirstGuide() && popup() == null, "第一条任务删除后引导保持关闭");
                    host.ShowNotes(); layout(); host.Editor.Input.Selection.Text = "会议记录";
                    var original = note.Markdown; var format = note.RichText;
                    host.OpenMenu(); click("使用指引");
                    check(Visible<TextBlock>(popup()).Any(t => t.Text == "插入提纲") &&
                        Visible<TextBlock>(popup()).Any(t => t.Text == "1 / 3"), "笔记页只介绍当前页面上的功能");
                    click("下一步"); click("下一步"); click("完成");
                    check(note.View == "note" && note.Markdown == original && note.RichText == format,
                        "重看指引不切换页面，不改变笔记内容和格式");
                }
                finally { controller.Exiting = true; host.Close(); }
            }
            var existing = disk.Load();
            existing.Notes[0].View = "tasks"; existing.Notes[0].Markdown = ""; existing.Notes[0].RichText = null;
            using (var reopened = new Controller(Application.Current, existing, disk, null, false))
            {
                var owner = reopened.GetWindow(existing.Notes[0]);
                try { check(!owner.TryShowFirstGuide(), "重开软件时不重复弹出已看过的指引"); }
                finally { reopened.Exiting = true; owner.Close(); }
            }
        }
    }
}
