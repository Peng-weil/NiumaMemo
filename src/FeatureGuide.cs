using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace LightNote
{
    // Keep the real controls visible through the mask. The guide never builds
    // a sample task, asks for recognition or changes the current view.
    internal sealed class FeatureGuide : Panel
    {
        internal sealed class Step
        {
            internal readonly string Title, Text;
            internal readonly FrameworkElement[] Targets;
            internal Step(string title, string text, params FrameworkElement[] targets)
            { Title = title; Text = text; Targets = targets; }
        }

        readonly IList<Step> steps;
        readonly Action dismiss;
        readonly Border card;
        readonly TextBlock title, detail, position;
        readonly Button next, back, skip;
        readonly Brush scrim, outline;
        int index;
        internal Rect Spotlight { get; private set; }
        internal Rect DialogBounds { get; private set; }
        bool below;

        internal FeatureGuide(Palette p, IList<Step> steps, Action dismiss)
        {
            this.steps = steps; this.dismiss = dismiss;
            AutomationProperties.SetName(this, "使用指引");
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.Cycle);
            Background = Brushes.Transparent;
            scrim = Ui.Brush(p.Key == "dark" ? "#92000000" : "#50000000");
            outline = Ui.Brush(p.Key == "dark" ? "#E6E6E6" : "#FFFFFF");
            var body = new StackPanel { Margin = new Thickness(15, 12, 15, 12) };
            var heading = new DockPanel();
            position = Ui.Text("", 12, p.Muted); position.FontFamily = Ui.Figures;
            DockPanel.SetDock(position, Dock.Right); heading.Children.Add(position);
            title = Ui.Text("", 15, p.Ink); title.FontWeight = FontWeights.SemiBold;
            heading.Children.Add(title); body.Children.Add(heading);
            detail = Ui.Text("", 12.5, p.Ink);
            detail.TextWrapping = TextWrapping.Wrap; detail.LineHeight = 20;
            detail.Margin = new Thickness(0, 6, 0, 12);
            body.Children.Add(detail);
            var bar = new DockPanel { LastChildFill = false };
            skip = Ui.Button("跳过", "跳过指引", dismiss);
            skip.ToolTip = "关闭指引 · Esc"; skip.Foreground = Ui.Brush(p.Muted);
            skip.Padding = new Thickness(0, 3, 9, 3);
            back = Ui.Button("上一步", "上一步", () => Display(index - 1));
            back.Foreground = Ui.Brush(p.Ink); back.Margin = new Thickness(0, 0, 5, 0);
            next = Ui.Button("", "下一步", Advance);
            next.Background = Ui.Brush(p.Accent); next.Foreground = Ui.Brush(p.Paper);
            next.MinWidth = 68; next.ToolTip = null;
            foreach (var b in new[] { skip, next, back })
            {
                b.MinHeight = 28; b.FontSize = 12.5;
                if (b != skip) { b.Padding = new Thickness(10, 3, 10, 3); DockPanel.SetDock(b, Dock.Right); }
                bar.Children.Add(b);
            }
            body.Children.Add(bar);
            card = new Border {
                CornerRadius = new CornerRadius(9), Child = body,
                Background = Ui.Brush(p.Paper), BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(p.Line),
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3,
                    Direction = 270, Opacity = 0.17 }
            };
            Children.Add(card);
            MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.OriginalSource == this) { e.Handled = true; dismiss(); }
            };
            Loaded += delegate { InvalidateArrange(); FocusNext(); };
            Display(0);
        }

        internal void FocusNext()
        {
            var owner = Window.GetWindow(this);
            if (IsVisible && owner != null && owner.IsActive) next.Focus();
        }

        void Display(int page)
        {
            if (page < 0 || page >= steps.Count) return;
            index = page;
            Step step = steps[index];
            title.Text = step.Title; detail.Text = step.Text;
            position.Text = (index + 1) + " / " + steps.Count;
            back.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
            bool last = index == steps.Count - 1;
            skip.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
            next.Content = last ? "完成" : "下一步";
            AutomationProperties.SetName(next, (string)next.Content);
            AutomationProperties.SetHelpText(next, position.Text + "  " + step.Title + "  " + step.Text);
            InvalidateMeasure(); InvalidateVisual();
            FocusNext();
        }

        void Advance()
        {
            if (index + 1 == steps.Count) dismiss();
            else Display(index + 1);
        }

        internal bool HandleKey(KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { dismiss(); return true; }
            if (e.Key == Key.Left || e.Key == Key.Right)
            {
                if (!e.IsRepeat) Display(index + (e.Key == Key.Left ? -1 : 1));
                return true;
            }
            // Block delivery to the task field during the Loaded/focus transition.
            if (e.Key == Key.Enter)
            {
                if (!e.IsRepeat)
                {
                    if (skip.IsKeyboardFocused) dismiss();
                    else if (back.IsKeyboardFocused) Display(index - 1);
                    else Advance();
                }
                return true;
            }
            if (!IsKeyboardFocusWithin) { FocusNext(); return true; }
            return false;
        }

        protected override Size MeasureOverride(Size available)
        {
            card.Measure(new Size(Math.Min(316, Math.Max(0, available.Width - 24)), Double.PositiveInfinity));
            return new Size();
        }

        protected override Size ArrangeOverride(Size size)
        {
            if (size.Width < 32 || size.Height < 32) return size;
            Rect spot = Rect.Empty;
            foreach (var element in steps[index].Targets)
            {
                if (element.Visibility != Visibility.Visible || element.ActualWidth < 1 || element.ActualHeight < 1 ||
                    element.FindCommonVisualAncestor(this) == null) continue;
                Rect item = element.TransformToVisual(this).TransformBounds(new Rect(element.RenderSize));
                spot.Union(item);
            }
            if (!spot.IsEmpty)
            {
                spot.Inflate(3, 2);
                spot.Intersect(new Rect(3, 3, size.Width - 6, size.Height - 6));
            }
            double w = Math.Min(316, size.Width - 24), h = card.DesiredSize.Height;
            double x = (size.Width - w) / 2, y = (size.Height - h) / 2;
            if (!spot.IsEmpty)
            {
                x = Math.Max(12, Math.Min(size.Width - w - 12, spot.Left + (spot.Width - w) / 2));
                below = size.Height - spot.Bottom >= spot.Top;
                y = below ? spot.Bottom + 13 : spot.Top - h - 13;
            }
            y = Math.Max(6, Math.Min(size.Height - h - 6, y));
            var bounds = new Rect(Math.Round(x), Math.Round(y), w, h);
            if (Spotlight != spot || DialogBounds != bounds) InvalidateVisual();
            Spotlight = spot; DialogBounds = bounds;
            card.Arrange(bounds);
            return size;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
            mask.Children.Add(new RectangleGeometry(new Rect(RenderSize)));
            Rect spot = Spotlight, box = DialogBounds;
            if (!spot.IsEmpty) mask.Children.Add(new RectangleGeometry(spot, 7, 7));
            dc.DrawGeometry(scrim, null, mask);
            if (spot.IsEmpty) return;
            dc.DrawRoundedRectangle(null, new Pen(outline, 1.5), spot, 7, 7);
            double tip = Math.Max(box.Left + 17, Math.Min(box.Right - 17, spot.Left + spot.Width / 2));
            double y = below ? box.Top : box.Bottom, direction = below ? 1 : -1;
            var arrow = new StreamGeometry();
            using (var c = arrow.Open())
            {
                c.BeginFigure(new Point(tip - 8, y + direction), true, true);
                c.LineTo(new Point(tip, y - 7 * direction), false, false);
                c.LineTo(new Point(tip + 8, y + direction), false, false);
            }
            dc.DrawGeometry(card.Background, null, arrow);
        }
    }

    public sealed partial class TaskComposer
    {
        internal void AppendGuideSteps(List<FeatureGuide.Step> steps)
        {
            // Replaying on a scrolled list must not move the input caret or the viewport.
            var r = rows.FirstOrDefault(row => row.Plate.ActualHeight > 0 &&
                row.Plate.TranslatePoint(new Point(), scroll).Y >= -1 &&
                row.Plate.TranslatePoint(new Point(), scroll).Y + row.Plate.ActualHeight <= scroll.ActualHeight + 1) ?? rows[0];
            steps.Add(new FeatureGuide.Step("添加任务",
                rows.Count == 1 ? "写下任务，回车后核对识别结果。试试\n「新建一个设计项目，明天交初稿」。" :
                "点右侧的加号添加这一条。\n按 Ctrl + Enter 可一次添加所有草稿。", r.Plate));
            string how = r.Draft.Repeat != null ? "点重复方式可改为每天或工作日。\n取消重复后，可以选择截止日期。" :
                r.Draft.DueOn != null ? "点项目名称分类，点日期修改截止日期。\n清除日期后，可以设为重复任务。" :
                "点「项目」分类，点日历选截止日期。\n也能直接写「明天」。点双箭头设重复。";
            steps.Add(new FeatureGuide.Step("项目、日期和重复", how, r.ProjectButton, r.Date, r.Repeat));
        }
    }

    public sealed partial class NoteWindow
    {
        bool showFirstTaskTip;

        internal bool TryShowFirstGuide()
        {
            var store = controller.Store;
            // Previously launched, untouched installations may have Welcomed set already.
            if (store.TaskGuideDismissed || store.Archive != null || store.Notes.Count != 1 ||
                store.Projects.Count != 0 || store.PlannerTasks.Count != 0 || Note.Trashed ||
                (Note.Title != "便签" && Note.Title != "便签 1") ||
                Note.ProjectFilter != null || Note.View != "tasks" || !String.IsNullOrEmpty(Note.JournalDate) ||
                !String.IsNullOrEmpty(Note.Markdown) || !String.IsNullOrEmpty(Note.RichText) ||
                !composer.BlankInput || selectedDay != DateTime.Today || overlay.Visibility == Visibility.Visible) return false;
            ShowGuide();
            showFirstTaskTip = true;
            return true;
        }

        internal void ShowGuide()
        {
            var steps = new List<FeatureGuide.Step>();
            if (Note.View == "tasks")
            {
                composer.AppendGuideSteps(steps);
                steps.Add(new FeatureGuide.Step("分阶段任务",
                    "点左下角，给整个任务设一个总截止日。\n逐项勾选阶段，全部勾完后任务自动完成。", quickAction));
                steps.Add(new FeatureGuide.Step("写笔记",
                    "点左上角的「笔记」记录想法或会议内容。\n笔记自动保存在这张便签里。", tabs["note"]));
            }
            else
            {
                steps.Add(new FeatureGuide.Step("插入提纲",
                    "点左下角的「插入提纲」，可以直接插入工作日志、会议纪要或项目进展的提纲。", quickAction));
                steps.Add(new FeatureGuide.Step("切换到任务",
                    "点左上角的「任务」添加待办。笔记会自动保存在这张便签里。", tabs["tasks"]));
            }
            steps.Add(new FeatureGuide.Step("便签菜单",
                "点「…」打开便签列表或「存档与同步」。\n想再看一遍，选「使用指引」。", more));
            var guide = new FeatureGuide(palette, steps, delegate { CloseOverlay(true); });
            doubleTab.Reset(); openCommands = null; returnFocus = null;
            overlay.Children.Clear(); overlay.Background = Brushes.Transparent;
            overlay.Children.Add(guide); overlay.Visibility = Visibility.Visible;
            if (!controller.Store.TaskGuideDismissed)
            {
                controller.Store.TaskGuideDismissed = true;
                controller.Changed();
            }
            guide.FocusNext();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(guide.FocusNext));
        }
    }
}
