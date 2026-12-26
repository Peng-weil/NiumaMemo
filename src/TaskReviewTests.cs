using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static class TaskReviewTests
    {
        internal static void Run(string root, Action<bool,string> check)
        {
            var day = new DateTime(2026, 12, 26);
            var store = new NoteStore();
            var note = store.CreateBlank();
            var disk = new Persistence(Path.Combine(root, "review"));
            using (var controller = new Controller(Application.Current, store, disk, null, false, day))
            {
                var window = controller.GetWindow(note);
                try
                {
                    window.ShowTasks(day);
                    var view = (FrameworkElement)window.Content;
                    var size = new Size(314, 320);
                    Action layout = delegate { view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout(); };
                    layout();
                    Func<string, TextBox> field = name => MonthUiTests.Named<TextBox>(view, name);
                    Func<string, Button> button = name => MonthUiTests.Named<Button>(view, name);
                    Action<string> click = name => {
                        var b = button(name);
                        if (!b.IsEnabled) throw new Exception("按钮不可用 " + name);
                        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    var input = field("新增任务 1");
                    const string raw = "新建一个校样任务，尽量年前完成校对（试样K7）";
                    input.Text = raw; click("添加任务 1");
                    var form = MonthUiTests.Visible<TaskReview>(view).Single();
                    var confirm = button("确认添加");
                    check(form.TitleField.Text == "完成校对" && !store.Projects.Any() && !store.PlannerTasks.Any() &&
                        MonthUiTests.Visible<TextBlock>(view).Any(t => AutomationProperties.GetAutomationId(t) == "TaskReviewSource" &&
                            t.Text.EndsWith(raw)) && confirm.ActualWidth > 50 &&
                        confirm.TranslatePoint(new Point(0, confirm.ActualHeight), view).Y <= size.Height,
                        "小窗核对页可见原句和精简标题，底部确认按钮可用");
                    form.TitleField.Text = "  ";
                    check(!confirm.IsEnabled, "空标题不能提交");
                    form.TitleField.Text = "手动复核";
                    click("确认任务项目"); click("新建项目"); field("项目名称").Text = "修订"; click("选用新项目");
                    click("确认任务标签");
                    field("标签名称 2").Text = "终审"; click("保存标签");
                    click("确认任务截止日期"); click("清除截止日期");
                    click("确认任务标签");
                    check(field("标签名称 1").Text == "终审" &&
                        !MonthUiTests.Visible<TextBox>(view).Any(f => f.Text == "春节前"),
                        "清除截止日期时清理关联节日，保留刚改过的节点");
                    click("取消标签编辑");
                    controller.Flush();
                    check(form.TitleField.Text == "手动复核" && !store.Projects.Any() && !disk.Load().Projects.Any() &&
                        !disk.Load().PlannerTasks.Any() && input.Text == raw, "切换子页面保留改动，不提前保存项目和任务");
                    click("返回修改");
                    confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    check(!store.Projects.Any() && !store.PlannerTasks.Any() && input.Text == raw && !window.OverlayOpen,
                        "返回保留原输入，过期的确认按钮不能提交旧结果");
                    click("添加任务 1"); click("确认添加");
                    var first = store.PlannerTasks.Single();
                    check(first.ProjectId == null && first.Text == "完成校对" && first.OriginalText == raw &&
                        first.DueOn == "2027-02-05" && MemoTag.Read(first).Count == 2 && !store.Projects.Any(),
                        "即使没有匹配的项目也能单独提取标题，未选用的项目不会创建");
                    input.Text = "新建一个设计项目，尽量年前完成样稿（试样K9）";
                    string original = input.Text;
                    click("添加任务 1"); field("确认任务标题").Text = "复核排版";
                    click("确认任务项目"); click("新建项目"); field("项目名称").Text = "排版"; click("选用新项目");
                    click("确认任务截止日期"); field("输入日期").Text = "2027-02-03"; click("确认输入的日期");
                    click("确认任务标签");
                    field("标签名称 1").Text = "终审"; click("添加标签"); field("标签名称 2").Text = "留存";
                    MonthUiTests.Named<CheckBox>(view, "显示标签 2").IsChecked = false;
                    click("保存标签");
                    confirm = button("确认添加");
                    click("确认添加"); confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    var restored = disk.Load();
                    var last = restored.PlannerTasks.Last();
                    check(restored.PlannerTasks.Count == 2 && restored.Projects.Single().Name == "排版" &&
                        last.Text == "复核排版" && last.DueOn == "2027-02-03" && !last.Tentative && last.OriginalText == original &&
                        last.ProjectId == restored.Projects.Single().Id && last.Tags.Count == 2 && last.Tags[0].Text == "终审" &&
                        last.Tags[1].Hidden && last.Tags[1].Text == "留存" && input.Text.Length == 0 && !window.OverlayOpen,
                        "只提交一次最终标题、项目和日期，标签显隐在重开后不变");
                    input.Text = "年前复查（试样K1）"; click("添加任务 1");
                    click("确认任务截止日期"); click("清除截止日期");
                    click("确认任务标签"); click("删除标签 1"); click("保存标签"); click("确认添加");
                    last = disk.Load().PlannerTasks.Last();
                    check(last.Text == "复查" && last.DueOn == null && !MemoTag.Read(last).Any() && last.DateLabel == null,
                        "主动清除的日期和标签不会被原文重新生成");
                    input.Text = "领用文具"; click("添加任务 1");
                    check(!window.OverlayOpen && store.PlannerTasks.Last().Text == "领用文具", "本地普通任务保持快速添加");
                }
                finally { controller.Exiting = true; window.Close(); }
            }
        }

        internal static bool ConfirmIfOpen(FrameworkElement view)
        {
            view.UpdateLayout();
            var form = MonthUiTests.Visible<TaskReview>(view).SingleOrDefault();
            if (form == null) return false;
            var button = MonthUiTests.Named<Button>(form, "确认添加");
            if (!button.IsEnabled) throw new InvalidOperationException("确认添加不可用");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.UpdateLayout();
            return true;
        }
    }
}
