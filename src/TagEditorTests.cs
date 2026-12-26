using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    internal static class TagEditorTests
    {
        static T Find<T>(DependencyObject parent, string name) where T : FrameworkElement
        {
            var element = parent as T;
            if (element != null && AutomationProperties.GetName(element) == name) return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
            {
                var child = Find<T>(VisualTreeHelper.GetChild(parent, i), name);
                if (child != null) return child;
            }
            return null;
        }

        internal static void Run(Action<bool,string> check)
        {
            var source = new List<MemoTag> {
                new MemoTag("time", "国庆前") { LinkedDue = "2030-09-30" },
                new MemoTag("node", "内部评审") { Hidden = true }
            };
            List<MemoTag> result = null;
            int cancelled = 0;
            Func<List<MemoTag>, TagEditor> editor = tags => new TagEditor(Palette.Get("slate"), tags,
                value => result = value, () => ++cancelled);
            var panel = editor(source);
            Action layout = delegate {
                panel.FitInto(284);
                panel.Measure(new Size(316, Double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, 316, panel.DesiredSize.Height)); panel.UpdateLayout();
            };
            Action<string> click = name => {
                layout();
                var b = Find<Button>(panel, name);
                if (b == null || !b.IsEnabled) throw new Exception("标签按钮不可用 " + name);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
            };
            Func<int, TextBox> field = i => Find<TextBox>(panel, "标签名称 " + i);
            Func<int, CheckBox> mark = i => Find<CheckBox>(panel, "显示标签 " + i);
            layout();
            check(mark(1).IsChecked == true && mark(2).IsChecked == false &&
                AutomationProperties.GetItemStatus(Find<Button>(panel, "时间标签 1")) == "已选择" &&
                AutomationProperties.GetItemStatus(Find<Button>(panel, "节点标签 2")) == "已选择" &&
                !Find<Button>(panel, "保存标签").IsDefault, "标签面板区分时间和节点，回车不会默认提交");
            field(1).Text = "新名字"; mark(2).IsChecked = true;
            click("删除标签 1"); click("取消标签编辑");
            check(cancelled == 1 && result == null && source.Count == 2 && source[0].Text == "国庆前" && source[1].Hidden,
                "取消编辑不会改动原标签或显示状态");

            panel = editor(source); layout();
            mark(1).IsChecked = false; mark(2).IsChecked = true;
            field(2).Text = " 终稿 "; click("添加标签");
            field(3).Text = "下旬"; click("时间标签 3"); click("保存标签");
            check(result.Count == 3 && result[0].Hidden && result[0].LinkedDue == source[0].LinkedDue &&
                !result[1].Hidden && result[1].Text == "终稿" && result[1].Kind == "node" &&
                result[2].Kind == "time" && result[2].Text == "下旬" && result[2].LinkedDue == null &&
                !source[0].Hidden && source[1].Hidden, "可隐藏、重显、编辑和新增标签，手动时间标签不绑定日期");

            panel = editor(source); result = null;
            click("节点标签 1"); click("保存标签");
            check(result[0].Kind == "node" && result[0].LinkedDue == null, "改为节点后解除识别出的时间关联");
            panel = editor(source); result = null;
            click("添加标签");
            foreach (var invalid in new[] { " ", " 内部评审 ", "甲\t乙", "甲\u202e乙", new string('字', 33) })
            {
                field(3).Text = invalid;
                click("保存标签");
                if (result != null) throw new Exception("标签校验未拦截无效内容");
            }
            field(3).Text = String.Concat(Enumerable.Repeat("e\u0301", 32));
            click("保存标签");
            check(result.Count == 3, "阻止空行、同类重名、控制字符及超长标签，按文本元素计数");
            panel = editor(null); result = null; layout();
            field(1).Text = "备选";
            click("删除标签 1"); click("保存标签");
            check(result.Count == 0, "删除最后一枚标签可明确保存空列表");

            panel = new TagEditor(Palette.Get("dark"),
                Enumerable.Range(1, 12).Select(i => new MemoTag("node", "节点 " + i)).ToList(),
                value => result = value, () => ++cancelled);
            layout();
            var ready = Find<Button>(panel, "保存标签");
            var saveRect = ready.TransformToAncestor(panel).TransformBounds(new Rect(ready.RenderSize));
            check(!Find<Button>(panel, "添加标签").IsEnabled && panel.DesiredSize.Height <= 284 &&
                saveRect.Bottom <= 284 && saveRect.Right <= 316 && field(1).ActualWidth >= 100,
                "最小深色窗口下 12 枚标签可滚动编辑，保存按钮保持可见");
            click("删除标签 3");
            check(Find<Button>(panel, "添加标签").IsEnabled && field(3).Text == "节点 4",
                "删除后重排标签序号并恢复添加入口");
        }
    }
}
