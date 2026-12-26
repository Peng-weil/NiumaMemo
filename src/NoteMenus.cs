using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace LightNote
{
    public sealed partial class NoteWindow
    {
        StackPanel openCommands;
        bool IsCompact { get { return (Layout.ActualHeight > 0 ? Layout.ActualHeight : Height - 2) < 365; } }

        StackPanel CommandList()
        {
            return Ui.MenuRows();
        }

        void Divide(StackPanel items)
        {
            items.Children.Add(new Border { Margin = new Thickness(7, 3, 7, 3), Height = 1, Background = Ui.Brush(palette.Line) });
        }

        void Command(StackPanel items, string icon, string text, Action action, string tip = null,
                     string key = null, bool danger = false, bool selected = false)
        {
            string ink = danger ? (palette.Key == "dark" ? "#FFAC99" : "#BA3F36") : selected ? palette.Accent : palette.Ink;
            string glyphInk = danger || selected ? ink : palette.Muted;
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement glyph = Ui.Glyph(selected ? "check" : icon, glyphInk, 15);
            glyph.HorizontalAlignment = HorizontalAlignment.Left;
            line.Children.Add(glyph);
            var caption = Ui.Text(text, 12.5, ink);
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(caption, 1); line.Children.Add(caption);
            if (key != null)
            {
                var shortcut = Ui.Text(key, 11, palette.Muted);
                shortcut.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(shortcut, 2); line.Children.Add(shortcut);
            }
            Button command = Ui.Button("", text, delegate { CloseOverlay(items is RepeatChoices && reviewPlate != null); action(); });
            command.Content = line; command.ToolTip = tip;
            command.MinHeight = IsCompact ? 25 : 27; command.Padding = new Thickness(8, 1, 8, 1);
            command.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (selected) command.Background = Ui.Brush("#20828282");
            command.MouseEnter += delegate { if (IsActive && openCommands == items) command.Focus(); };
            items.Children.Add(command);
        }

        // Keep short commands attached to their initiating control. Overlays
        // with an actual form (date picker, settings) are still centered.
        void Flyout(StackPanel items, double width, FrameworkElement anchor, IInputElement back,
            bool alignRight = true, bool preferAbove = false, Point? pointer = null)
        {
            returnFocus = back ?? Keyboard.FocusedElement;
            doubleTab.Reset();
            overlay.Children.Clear(); overlay.Background = Brushes.Transparent; openCommands = items;
            var plate = new Border {
                Width = width, Child = items, Background = Ui.Brush(palette.Paper), CornerRadius = new CornerRadius(Ui.MenuRadius),
                BorderBrush = Ui.Brush(palette.Key == "dark" ? "#4A4A4B" : "#DADAD8"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Effect = new DropShadowEffect { Color = Color.FromRgb(0, 0, 0), ShadowDepth = 2, Direction = 270, BlurRadius = 10, Opacity = 0.16 }
            };
            double w = Layout.ActualWidth > 0 ? Layout.ActualWidth : Width - 2;
            double h = Layout.ActualHeight > 0 ? Layout.ActualHeight : Height - 2;
            plate.Measure(new Size(width, Double.PositiveInfinity));
            double height = plate.DesiredSize.Height;
            Point point = new Point(w - 10, 34);
            double aw = 0, ah = 0;
            if (pointer.HasValue)
            {
                point = ((UIElement)Content).TranslatePoint(pointer.Value, Layout);
                if (point.X + width > w - 5 && point.X >= width + 5) alignRight = true;
            }
            else if (anchor != null && anchor.IsDescendantOf(Layout))
            {
                point = anchor.TranslatePoint(new Point(0, 0), Layout);
                aw = anchor.ActualWidth; ah = anchor.ActualHeight;
            }
            double x = alignRight ? point.X + aw - width : point.X;
            double y = point.Y + ah + 3;
            if ((preferAbove || y + height > h - 5) && point.Y > height + 5) y = point.Y - height - 3;
            if (anchor == more) x = w - width - 8;
            plate.Margin = new Thickness(Math.Max(5, Math.Min(w - width - 5, x)),
                Math.Max(4, Math.Min(h - height - 5, y)), 0, 0);
            KeyboardNavigation.SetTabNavigation(plate, KeyboardNavigationMode.Cycle);
            overlay.Children.Add(plate); overlay.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
            {
                if (openCommands != items || !items.IsVisible) return;
                var buttons = items.Children.OfType<Button>();
                (buttons.FirstOrDefault(b => b.IsMouseOver) ?? buttons.First()).Focus();
            }));
        }

        bool NavigateMenu(Key key)
        {
            if (openCommands == null || (key != Key.Up && key != Key.Down && key != Key.Home && key != Key.End)) return false;
            var items = openCommands.Children.OfType<Button>().Where(b => b.IsEnabled).ToList();
            if (items.Count == 0) return false;
            int index = items.IndexOf(Keyboard.FocusedElement as Button);
            if (key == Key.Home) index = 0;
            else if (key == Key.End) index = items.Count - 1;
            else index = (index + (key == Key.Up ? -1 : 1) + items.Count) % items.Count;
            items[index].Focus(); return true;
        }

        internal void OpenMenu()
        {
            var menu = CommandList();
            Command(menu, "plus", "新建便签", delegate { controller.NewNote(); }, "新建空白便签，单独记录任务和笔记", "Ctrl+Shift+N");
            Command(menu, "stack", "便签列表", controller.ShowManager, "查找任务、笔记和回收站");
            Command(menu, "sync", "存档与同步", controller.ShowArchives, "用随身存档合并两台电脑的内容，或备份与恢复");
            if (OpenArchive == null) Command(menu, "pencil", "重命名", Rename, "修改当前便签的名称", "F2");
            Divide(menu);
            Command(menu, "palette", "字体和配色", ShowAppearance, "调整当前便签的字号、字重和颜色");
            Command(menu, "help", "使用指引", ShowGuide, "逐步查看当前页面的功能位置");
            if (Note.View == "tasks") Command(menu, "sparkles", "智能识别", ShowRecognitionSettings,
                controller.Models != null && controller.Models.Configured ? "管理模型和测试连接" : "本地识别已开启，可配置 AI 识别");
            if (Note.View == "tasks" && controller.Tasks.CanUndoFor(Note.Id))
                Command(menu, "undo", controller.Tasks.UndoLabelFor(Note.Id), delegate { UndoTaskChange(); FocusComposer(); },
                    controller.Tasks.CompletionMessageFor(Note.Id));
            Divide(menu);
            Note target = OpenArchive ?? Note;
            if (target != null && !target.Trashed && controller.Store.Notes.Contains(target))
                Command(menu, "trash", target == Note ? "移到回收站" : "移除这篇日志",
                    delegate { ConfirmTrash(target); }, "可在便签列表的回收站中恢复", null, true);
            Command(menu, "exit", "退出牛马备忘录", controller.Exit, "保存并退出所有便签");
            Flyout(menu, 205, more, more);
        }

        internal void ConfirmTrash(Note target)
        {
            if (!LeavePopup()) return;
            bool journal = target != Note;
            var panel = MenuPanel(journal ? "将这篇日志移到回收站？" : "将这张便签移到回收站？");
            var info = Ui.Text(journal ? target.JournalDate + " 的日志可从「便签列表」恢复。" :
                "「" + target.DisplayTitle + "」的任务、草稿和笔记都将一起移入，可从便签列表恢复。", 12, palette.Muted);
            info.TextWrapping = TextWrapping.Wrap; info.Margin = new Thickness(8, 6, 8, 12); panel.Children.Add(info);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("取消", "取消", delegate { CloseOverlay(true); });
            var confirm = Ui.Button("移到回收站", "确认移到回收站", delegate { CloseOverlay(false); if (!target.Trashed && controller.Store.Notes.Contains(target)) controller.Trash(target); });
            confirm.Background = Ui.Brush("#BC4339"); confirm.Foreground = Brushes.White;
            cancel.Foreground = Ui.Brush(palette.Ink);
            actions.Children.Add(cancel); actions.Children.Add(confirm); panel.Children.Add(actions);
            ShowOverlay(panel, 278, more); cancel.Focus();
        }

        void QuickAction()
        {
            if (Note.View == "tasks") { EditPlan(null); return; }
            var menu = CommandList();
            Command(menu, "calendar", "工作日志", delegate { AddOutline("今日完成", "待解决", "明日计划"); }, "今日完成、待解决、明日计划");
            Command(menu, "note", "会议纪要", delegate { AddOutline("会议结论", "行动项", "负责人和时间"); }, "会议结论、行动项、负责人和时间");
            Command(menu, "projects", "项目进展", delegate { AddOutline("本周进展", "风险与问题", "下一步"); }, "本周进展、风险与问题、下一步");
            Flyout(menu, 154, quickAction, Editor.Input, false, true);
        }

        void AddOutline(params string[] labels)
        {
            Editor.InsertOutline(labels);
        }

        void UpdateQuickAction()
        {
            bool tasks = Note.View == "tasks";
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Ui.Glyph(tasks ? "stages" : "note", palette.Muted, 14));
            string name = tasks ? "分阶段任务" : "插入提纲";
            content.Children.Add(Ui.Text(" " + name, 11.5, palette.Muted));
            quickAction.Content = content;
            System.Windows.Automation.AutomationProperties.SetName(quickAction, name);
            quickAction.ToolTip = tasks ? "设置总截止日，按阶段安排进度  ·  连按两次 Tab" : "在光标处插入可编辑的提纲  ·  连按两次 Tab";
        }

        sealed class RepeatChoices : StackPanel { }

        public void PickRepeat(string current, bool dated, Action<string> choose, IInputElement back,
            Action changeStart = null, DateTime? anchor = null, PlannerTask existing = null)
        {
            var menu = new RepeatChoices { Margin = new Thickness(5) };
            if (existing != null && AddCompletionCommand(menu, existing, back)) Divide(menu);
            if (dated)
            {
                var hint = Ui.Text("改为重复后，不再单设截止日期", 11, palette.Muted);
                hint.Margin = new Thickness(8, 4, 3, 5); menu.Children.Add(hint);
            }
            string[] presets = { null, "daily", "weekdays", "weekly", "monthly", "yearly" };
            var parsed = RepeatRule.Parse(current);
            bool after = parsed != null && parsed.AfterCompletion;
            string frequency = after ? RepeatRule.Make(parsed.Unit, parsed.Interval) : current;
            foreach (string rule in presets)
            {
                Command(menu, "repeat", WorkDates.RuleLabel(rule), delegate
                {
                    choose(after && rule != null && rule != "weekdays" ? RepeatRule.Make(rule, 1, afterCompletion: true) : rule);
                    if (back != null) Keyboard.Focus(back);
                }, after && rule == "weekdays" ? "选择工作日后将按固定星期执行" : null, null, false, rule == frequency);
            }
            bool custom = !presets.Contains(frequency);
            Command(menu, "filter", "自定义重复", delegate {
                var start = anchor ?? selectedDay;
                var editor = new RepeatEditor(palette, current, start, selectedDay, existing, delegate(string value) {
                    CloseOverlay(true);
                    choose(value);
                }, delegate { CloseOverlay(true); });
                ShowOverlay(editor, 338, back, editor.Interval);
            }, "设置间隔、重复日或下次起算方式", custom ? WorkDates.ShortRule(frequency) : null, false, custom);
            if (current != null && changeStart != null && anchor.HasValue)
            {
                Divide(menu);
                if (parsed != null && parsed.Days.Length == 0)
                    Command(menu, "repeat", after ? "改为按原计划算" : "改为按完成日算",
                        delegate { choose(RepeatRule.Make(parsed.Unit, parsed.Interval, afterCompletion: !after)); },
                        after ? "从原开始日期排期，完成得早晚不改变计划" : "到期未完成时保留在待办，勾选后再计算下次日期");
                Command(menu, "calendar", "开始日期", changeStart, "调整重复任务的起始日期",
                    Planner.FormatDate(anchor.Value, "yyyy.M.d"));
            }
            if (reviewEditor != null)
            {
                ShowOverlay(menu, 206, back);
                openCommands = menu;
            }
            else Flyout(menu, 208, Keyboard.FocusedElement as Button ?? back as FrameworkElement, back);
        }

        bool AddCompletionCommand(StackPanel menu, PlannerTask task, IInputElement back)
        {
            var choice = CompletionDate.For(task, selectedDay, controller.Today);
            if (choice == null) return false;
            Command(menu, "calendar", choice.Original.HasValue ? "修改完成日期" : "选择完成日期",
                delegate { PickCompletionDate(task, back); }, "补记或提前完成，按实际日期保存");
            return true;
        }

        public void TaskMenu(PlannerTask task, Action edit, Action schedule, IInputElement back, Point? pointer = null)
        {
            var menu = CommandList();
            if (AddCompletionCommand(menu, task, back) && task.Repeat != null && task.CompletedDays != null &&
                !Planner.DoneOn(task, selectedDay))
            {
                var key = Planner.DateKey(selectedDay);
                var last = task.CompletedDays.Where(d => String.CompareOrdinal(d, key) < 0).Max();
                DateTime previous;
                if (Planner.TryDate(last, selectedDay, out previous))
                    Command(menu, "calendar", "修改上次完成日期", delegate { PickCompletionDate(task, back, previous); },
                        "上次完成于 " + Planner.FormatDate(previous, "yyyy.M.d"));
            }
            if (task.ClosedEarly && task.CompletedOn == Planner.DateKey(selectedDay))
                Command(menu, "repeat", "重新打开任务", delegate { controller.Tasks.Complete(task, false, selectedDay); board.Reveal(task); }, "保留原有阶段进度");
            if (!task.HasStages || task.Done) Command(menu, "pencil", "编辑任务", edit, null, "F2");
            if (task.Repeat == null && !task.Done && !Planner.DoneOn(task, selectedDay))
                Command(menu, "stages", task.HasStages ? "编辑分阶段任务" : "拆为分阶段任务",
                    delegate { EditPlan(task); }, "设置总截止日和每一步的日期");
            if (!String.IsNullOrWhiteSpace(task.OriginalText) && !String.Equals(task.OriginalText, task.Text, StringComparison.Ordinal))
                Command(menu, "note", "查看原文", delegate { ShowTaskOriginal(task.OriginalText, back); });
            Command(menu, "projects", "设置项目", delegate { AssignProject(task, back); });
            Command(menu, "tag", "编辑标签", delegate { EditTags(task, back); }, "添加、修改或隐藏时间标签和节点标签");
            if (!task.HasStages && !Planner.DoneOn(task, selectedDay) && task.Repeat == null)
                Command(menu, "calendar", "截止日期", schedule);
            if (!task.HasStages && task.StartDate <= selectedDay && (!Planner.DoneOn(task, selectedDay) || task.Repeat != null))
                Command(menu, "repeat", "重复", delegate { ChangeRepeat(task, back); }, WorkDates.RuleLabel(task.Repeat), WorkDates.ShortRule(task.Repeat));
            Divide(menu);
            Command(menu, "trash", "删除任务", delegate
            {
                bool series = task.HasStages || task.Repeat != null || (task.CompletedDays != null && task.CompletedDays.Count > 0);
                if (!series) { controller.Tasks.Remove(task); FocusComposer(); return; }
                var confirm = MenuPanel(task.HasStages ? "删除总任务和全部阶段？" : "删除任务及所有完成记录？");
                var info = Ui.Text(task.Text, 13, palette.Muted); info.TextWrapping = TextWrapping.Wrap;
                info.MaxHeight = 76; info.Margin = new Thickness(9, 6, 8, 12); confirm.Children.Add(info);
                MenuAction(confirm, "取消", "取消删除", FocusComposer);
                MenuAction(confirm, "确认删除", "确认删除任务", delegate { controller.Tasks.Remove(task); FocusComposer(); });
                ShowOverlay(confirm, 272, back);
            }, "删除后可撤销", null, true);
            Flyout(menu, 174, back as FrameworkElement, back, false, false, pointer);
        }

        void ShowTaskOriginal(string original, IInputElement back)
        {
            var panel = MenuPanel("任务原文");
            var text = Ui.Input("任务原文", original, 13, palette.Ink);
            text.IsReadOnly = true;
            text.AcceptsReturn = true;
            text.TextWrapping = TextWrapping.Wrap;
            text.VerticalContentAlignment = VerticalAlignment.Top;
            text.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            text.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            text.MaxHeight = IsCompact ? 176 : 240;
            text.Margin = new Thickness(8, 7, 5, 8);
            panel.Children.Add(text);
            ShowOverlay(panel, 318, back);
        }
    }
}
