using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace LightNote
{
    internal static class CompletionCalendarTests
    {
        internal static void Run(Action<bool, string> check)
        {
            var today = new DateTime(2027, 1, 2);
            var blocked = today.AddDays(-4);
            var saved = new List<DateTime?>();
            int closed = 0;
            var panel = new CalendarPanel(new NoteStore(), Palette.Get("dark"), today.AddDays(3),
                "实际完成日期", false, saved.Add, () => ++closed, true,
                completionToday: today, completionError: date => date == blocked ? "这一天已有完成记录" : null,
                completionPreview: date => {
                    if (date > today || date == blocked) throw new InvalidOperationException("不可预览无效日期");
                    return "原定 12.29 · 下次 " + Planner.FormatDate(date.AddDays(14), "M.d");
                });
            panel.FitInto(284);
            Action layout = delegate {
                panel.Measure(new Size(284, Double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, 284, panel.DesiredSize.Height)); panel.UpdateLayout();
            };
            layout();
            Func<string, Button> button = name => MonthUiTests.Named<Button>(panel, name);
            Func<DateTime, Button> day = date => MonthUiTests.Visible<Button>(panel)
                .Single(b => b.Tag is DateTime && (DateTime)b.Tag == date);
            Action<Button> activate = b => { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout(); };
            var typed = MonthUiTests.Named<TextBox>(panel, "输入日期");
            var apply = button("确认输入的日期");
            var status = MonthUiTests.Visible<TextBlock>(panel).Single(
                b => AutomationProperties.GetAutomationId(b) == "CompletionPreview");
            check(typed.Text == "2027-01-02" && !button("下个月").IsEnabled && !day(today.AddDays(1)).IsEnabled &&
                panel.DesiredSize.Height <= 284 && status.TranslatePoint(new Point(0, status.ActualHeight), panel).Y <= panel.ActualHeight,
                "实际完成日以传入的今天为界，窄暗色日历可读且不能进入下个月");
            check(status.Text.Contains("下次 1.16") && saved.Count == 0, "默认选中日期展示下次执行日期，不自动提交");
            var prior = day(today.AddDays(-1));
            prior.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            check(status.Text.Contains("下次 1.15") && saved.Count == 0, "悬停预览以实际完成日重新计算，不保存记录");
            prior.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
            check(status.Text.Contains("下次 1.16"), "移出预览恢复输入框对应的日期");
            activate(day(today.AddDays(1)));
            activate(button("下个月"));
            check(saved.Count == 0 && !button("下个月").IsEnabled, "未来日期即使直接触发按钮也不会写入");
            activate(button("上个月"));
            check(button("下个月").IsEnabled && !day(blocked).IsEnabled &&
                AutomationProperties.GetHelpText(day(blocked)) == "这一天已有完成记录", "禁选日期标注具体原因");
            activate(day(blocked));
            check(saved.Count == 0 && status.Text == "这一天已有完成记录", "禁选日期不能绕过校验");
            activate(button("回到本月"));
            activate(day(today.AddDays(-1)));
            check(saved.SequenceEqual(new DateTime?[] { today.AddDays(-1) }), "单击日历日期一次只保存一条完成记录");
            activate(button("今天 · 2027-01-02"));
            activate(button("昨天 · 2027-01-01"));
            activate(button("前天 · 2026-12-31"));
            check(saved.Skip(1).SequenceEqual(new DateTime?[] { today, today.AddDays(-1), today.AddDays(-2) }),
                "快捷完成日可跨年选择今天、昨天和前天");

            Action<string, DateTime> submit = (text, expected) => {
                typed.Text = text; layout();
                int count = saved.Count;
                if (!apply.IsEnabled) throw new InvalidOperationException("日期应可选择 " + text);
                activate(apply);
                check(saved.Count == count + 1 && saved.Last() == expected, "实际完成日期输入 " + text);
            };
            submit("昨天", today.AddDays(-1));
            submit("前天", today.AddDays(-2));
            submit("1.2", today);
            submit("１２。３１", today.AddDays(-2));
            submit("2月29日", new DateTime(2024, 2, 29));
            submit("2025/12/30", new DateTime(2025, 12, 30));
            int before = saved.Count;
            foreach (string text in new[] { "2027-01-03", "明天", "2026-12-29", "2.30", "" })
            {
                typed.Text = text; layout();
                check(!apply.IsEnabled && !String.IsNullOrWhiteSpace(status.Text), "阻止提交无效完成日 " + text);
                activate(apply);
            }
            check(saved.Count == before, "无效输入和禁选日期无法通过确认按钮提交");
            typed.Text = "昨天"; layout();
            blocked = today.AddDays(-1);
            activate(apply);
            activate(button("昨天 · 2027-01-01"));
            check(saved.Count == before && status.Text == "这一天已有完成记录", "提交时重新校验编辑期间变化的任务");
            activate(button("关闭日期选择"));
            check(closed == 1 && saved.Count == before, "取消日期选择不影响已有记录");
        }
    }
}
