using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    public sealed class ProjectPicker : Grid
    {
        readonly Controller controller;
        readonly Palette palette;
        readonly bool filtering;
        readonly Func<string, int, Project> stageProject;
        readonly DateTime day;
        readonly string noteId;
        readonly Action<string> choose;
        readonly Action cancel;
        readonly Action<bool> group;
        readonly Note note;
        readonly Project pending;
        readonly StackPanel page = new StackPanel { Margin = new Thickness(10, 8, 10, 9) };
        readonly StackPanel list = new StackPanel();
        readonly Grid results = new Grid();
        readonly ScrollViewer scroll;
        readonly List<Button> visible = new List<Button>();
        readonly TextBox search;
        readonly Border searchField;
        readonly TextBlock noMatches;
        readonly Button add;
        static readonly string[] ColorNames = { "靛蓝", "橙色", "青绿", "灰色", "紫色", "玫红", "绿色", "天蓝" };
        string selected;
        string Danger { get { return palette.Key == "dark" ? "#FFAEA6" : "#AF403F"; } }

        public ProjectPicker(Controller controller, Palette palette, string selected, bool filtering,
                             DateTime day, Action<string> choose, Action cancel, string noteId, Action<bool> group = null,
                             Project pending = null, Func<string, int, Project> stageProject = null)
        {
            this.controller = controller;
            this.palette = palette;
            this.selected = selected;
            this.filtering = filtering;
            this.stageProject = stageProject;
            this.day = day;
            this.noteId = noteId;
            note = controller.Store.Notes.FirstOrDefault(n => n.Id == noteId);
            this.group = filtering && note != null ? group : null;
            this.pending = !filtering && pending != null && Project.DefaultId(pending.Id) != null ? pending : null;
            this.choose = choose;
            this.cancel = cancel;
            MaxWidth = 286;
            MaxHeight = 342;
            Children.Add(page);
            search = Ui.Input("搜索项目", "", 13, palette.Ink);
            searchField = TextField(search, "搜索项目");
            noMatches = Ui.Text("没有匹配的项目", 12, palette.Muted);
            noMatches.HorizontalAlignment = HorizontalAlignment.Center;
            noMatches.Height = 30;
            search.TextChanged += delegate { Filter(); };
            search.PreviewKeyDown += SearchKey;
            scroll = new ScrollViewer
            {
                MaxHeight = 210, Content = list, Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            results.Children.Add(scroll);
            results.Children.Add(noMatches);
            add = Ui.Button("", "新建项目", Create);
            add.HorizontalContentAlignment = HorizontalAlignment.Left;
            add.Padding = new Thickness(7, 4, 7, 4);
            StackPanel label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(Ui.Icon("plus", palette.Accent));
            label.Children.Add(Ui.Text("  新建项目", 13, palette.Accent));
            add.Content = label;
            add.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Up) { FocusRow(visible.Count - 1); e.Handled = true; }
            };
            ShowList(null);
        }

        internal void FitInto(double available)
        {
            double buttons = group == null ? 0 : 34;
            scroll.MaxHeight = Math.Min(210 - buttons, 30 * Math.Max(1, Math.Floor((available - 132 - buttons) / 30)));
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }

        static Grid Row()
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return row;
        }

        static void At(Grid grid, UIElement element, int column)
        {
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        void Header(string title, Action back, bool showCount = false)
        {
            page.Children.Clear();
            var head = Row();
            TextBlock text = Ui.Text(title, 14, palette.Ink);
            text.FontWeight = FontWeights.SemiBold;
            text.Margin = new Thickness(5, 0, 0, 0);
            head.Children.Add(text);
            if (showCount)
            {
                var caption = Ui.Text("未完成", 11, palette.Muted);
                caption.HorizontalAlignment = HorizontalAlignment.Right;
                caption.Margin = new Thickness(0, 0, 12, 0);
                head.Children.Add(caption);
            }
            At(head, Ui.IconButton("close", "关闭" + title, palette.Muted, back), 1);
            page.Children.Add(head);
        }

        // The panel is created before the host attaches it to the overlay.
        void FocusWhenReady(FrameworkElement element)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
            {
                if (!element.IsVisible) return;
                element.Focus();
                element.BringIntoView();
                TextBox input = element as TextBox;
                if (input != null) input.SelectAll();
            }));
        }

        Border TextField(TextBox input, string hint)
        {
            var field = new Grid();
            field.Children.Add(input);
            TextBlock placeholder = Ui.Text(hint, 12, palette.Muted);
            placeholder.IsHitTestVisible = false;
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            field.Children.Add(placeholder);
            input.TextChanged += delegate { placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            var border = new Border
            {
                Height = 32, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
                Background = Ui.Brush(palette.Paper), BorderBrush = Ui.Brush(palette.Line),
                Margin = new Thickness(2, 5, 2, 7), Padding = new Thickness(9, 0, 9, 0), Child = field
            };
            input.GotKeyboardFocus += delegate { border.BorderBrush = Ui.Brush(palette.Accent); };
            input.LostKeyboardFocus += delegate { border.BorderBrush = Ui.Brush(palette.Line); };
            return border;
        }

        Grid Grouping()
        {
            var line = new Grid { Height = 30, Margin = new Thickness(5, 2, 2, 2) };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var label = Ui.Text("全部任务", 12, palette.Muted);
            label.ToolTip = "切换到全部项目，选择列表分组方式";
            line.Children.Add(label);
            foreach (bool byProject in new[] { false, true })
            {
                if (byProject && controller.Store.Projects.Count == 0) continue;
                bool picked = selected == null && ProjectOrder.Grouped(note, controller.Store) == byProject && !note.ManualDeadlineOrder;
                string name = byProject ? "按项目" : "按日期";
                var button = Ui.Button(name, name + "分组", delegate { group(byProject); });
                AutomationProperties.SetItemStatus(button, picked ? "已选" : "未选");
                button.ToolTip = byProject ? "按顶部项目顺序分组，恢复组内按截止日期排序" :
                    "按今日待办、近期截止、长期任务和未设截止日期分组，恢复按截止日期排序";
                button.Padding = new Thickness(7, 1, 7, 1); button.Height = button.MinHeight = 24;
                button.FontSize = 12; button.Foreground = Ui.Brush(picked ? palette.Paper : palette.Ink);
                button.Background = picked ? Ui.Brush(palette.Accent) : Brushes.Transparent;
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(65) });
                At(line, button, byProject ? 2 : 1);
            }
            return line;
        }

        bool PendingAvailable()
        {
            return pending != null && !controller.Store.Projects.Any(p => p.Id == pending.Id ||
                String.Equals(p.Name, pending.Name, StringComparison.OrdinalIgnoreCase));
        }

        void ShowList(string reveal, bool changed = false)
        {
            Header(changed ? "项目已变更，请重选" : filtering ? "筛选项目" : "选择项目", cancel, filtering);
            if (group != null) page.Children.Add(Grouping());
            // Keep the input alive when editing a result so returning preserves the query.
            page.Children.Add(searchField);
            page.Children.Add(results);
            page.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Brush(palette.Line),
                Margin = new Thickness(0, 5, 0, 0), Padding = new Thickness(0, 4, 0, 0)
            });
            page.Children.Add(add);
            list.Children.Clear();
            NoteStore store = controller.Store;
            bool offer = PendingAvailable();
            if (selected != null && !(filtering && selected == Project.Unclassified) &&
                (!offer || selected != pending.Id) && Project.Find(store, selected) == null)
                selected = null;
            var counts = store.Projects.ToDictionary(p => p.Id, p => 0);
            int total = 0, unassigned = 0;
            if (filtering)
            {
                foreach (PlannerTask task in store.TasksFor(noteId))
                {
                    if (!Planner.IsPending(task, day)) continue;
                    total++;
                    if (task.ProjectId != null && counts.ContainsKey(task.ProjectId)) counts[task.ProjectId]++;
                    else unassigned++;
                }
                AddRow(null, "全部项目", null, total);
            }
            if (offer) AddRow(pending, pending.Name, pending.Id, 0);
            AddRow(null, Ui.UnclassifiedName, filtering ? Project.Unclassified : null, unassigned);
            foreach (Project project in ProjectOrder.Ordered(note, store)) AddRow(project, project.Name, project.Id, counts[project.Id]);
            // The overlay is centered. Keep the search field still as matches come and go.
            scroll.Height = Math.Min(7, list.Children.Count) * 30;
            scroll.VerticalScrollBarVisibility = list.Children.Count * 30 > scroll.MaxHeight ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
            Filter();
            Button target = reveal == null ? null : visible.FirstOrDefault(b => (string)b.Tag == reveal);
            if (target != null) FocusWhenReady(target);
            else
            {
                FocusWhenReady(search);
                Button active = visible.FirstOrDefault(b => (string)b.Tag == selected);
                if (active != null) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                    if (active.IsVisible && search.Text.Length == 0) active.BringIntoView();
                }));
            }
        }

        void AddRow(Project project, string name, string id, int count)
        {
            bool active = id == selected;
            bool proposed = project != null && project == pending;
            var row = Row();
            row.Height = 30;
            row.Tag = name;
            string description = name + (proposed ? "，待创建" : filtering ? "，未完成 " + count + " 项" : "") + (active ? "，已选" : "");
            // Keep the original row's identity and caption through editing and
            // confirmation. Another note can rename or delete it at any point.
            int color = project == null ? -1 : project.Color;
            Func<bool> current = delegate
            {
                if (project == null || (proposed ? PendingAvailable() :
                    Project.Find(controller.Store, id) == project && project.Name == name && project.Color == color)) return true;
                search.Clear(); ShowList(null, true);
                return false;
            };
            var button = Ui.Button("", description, delegate { if (current()) choose(id); });
            button.Tag = id;
            button.Padding = new Thickness(7, 0, 6, 0);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (active) button.Background = Ui.Brush(palette.Key == "dark" ? "#373739" : palette.Key == "slate" ? "#EDEDEB" : palette.Line);
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23) });
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            if (filtering) content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            FrameworkElement dot;
            if (project != null) dot = Ui.ProjectDot(project.Color, palette);
            else if (filtering && id == null) dot = Ui.Icon("list", palette.Accent);
            else dot = Ui.UnclassifiedDot(palette);
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Margin = new Thickness(0, 0, 6, 0);
            content.Children.Add(dot);
            var title = Ui.Text(name, 13, active ? palette.Accent : palette.Ink);
            if (active) title.FontWeight = FontWeights.SemiBold;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            At(content, title, 1);
            if (active) At(content, Ui.Icon("check", palette.Accent), 2);
            if (filtering)
            {
                var badge = Ui.Text(count.ToString(), 12, active ? palette.Accent : palette.Muted);
                badge.FontFamily = Ui.Figures;
                badge.HorizontalAlignment = HorizontalAlignment.Right;
                badge.ToolTip = "未完成任务数";
                At(content, badge, 3);
            }
            button.Content = content;
            row.Children.Add(button);
            row.ColumnDefinitions[1].Width = new GridLength(32);
            if (proposed)
            {
                row.ColumnDefinitions[1].Width = new GridLength(42);
                var caption = Ui.Text("待创建", 11, palette.Muted);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.IsHitTestVisible = false;
                Grid.SetColumnSpan(button, 2);
                button.Padding = new Thickness(7, 0, 42, 0);
                At(row, caption, 1);
            }
            else if (project != null && stageProject == null)
            {
                var more = Ui.IconButton("more", "编辑项目 " + name, palette.Muted, delegate { Edit(project, name, color, current); });
                more.ToolTip = "编辑项目 · 名称和颜色用于所有便签";
                more.Height = 30;
                At(row, more, 1);
            }
            row.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (Keyboard.Modifiers != ModifierKeys.None) return;
                int index = visible.IndexOf(button);
                if (e.Key == Key.Down) FocusRow(index + 1);
                else if (e.Key == Key.Up) FocusRow(index - 1);
                else if (e.Key == Key.Home) FocusRow(0);
                else if (e.Key == Key.End) FocusRow(visible.Count - 1);
                else if (e.Key == Key.F2 && stageProject == null && project != null && !proposed) Edit(project, name, color, current);
                else return;
                e.Handled = true;
            };
            list.Children.Add(row);
        }

        void Filter()
        {
            string term = search.Text.Trim();
            visible.Clear();
            foreach (Grid row in list.Children)
            {
                string text = (string)row.Tag;
                bool match = text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0;
                row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) visible.Add((Button)row.Children[0]);
            }
            noMatches.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            scroll.ScrollToTop();
        }

        void SearchKey(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key == Key.Down) FocusRow(0);
            else if (e.Key == Key.Up) FocusRow(visible.Count - 1);
            else if (e.Key == Key.Enter)
            {
                if (visible.Count == 0) Create();
                else
                {
                    string term = search.Text.Trim();
                    Button best = term.Length == 0 ? visible.FirstOrDefault(b => (string)b.Tag == selected)
                        : visible.FirstOrDefault(b => String.Equals(((Grid)b.Parent).Tag as string, term, StringComparison.CurrentCultureIgnoreCase));
                    (best ?? visible[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            }
            else return;
            e.Handled = true;
        }

        void FocusRow(int index)
        {
            if (index < 0) search.Focus();
            else if (index >= visible.Count) add.Focus();
            else { visible[index].Focus(); visible[index].BringIntoView(); }
        }

        void Create() { Edit(null, search.Text.Trim(), controller.Store.Projects.Count % 8); }

        Button ActionButton(string text, Action action, bool primary)
        {
            var button = Ui.Button(text, text, action);
            button.Padding = new Thickness(12, 4, 12, 4);
            button.FontSize = 13;
            button.Foreground = Ui.Brush(primary ? palette.Paper : palette.Ink);
            if (primary) button.Background = Ui.Brush(palette.Accent);
            return button;
        }

        void Edit(Project project, string name, int color, Func<bool> current = null)
        {
            bool creating = project == null;
            if (!creating && !current()) return;
            Action back = delegate { ShowList(creating ? null : project.Id); };
            Header(creating ? "新建项目" : "编辑项目", back);
            var input = Ui.Input("项目名称", name, 13, palette.Ink);
            page.Children.Add(TextField(input, "项目名称"));
            var row = new Grid { Height = 33 };
            var swatches = new List<Button>();
            Action<int> setColor = delegate(int index)
            {
                color = index;
                for (int i = 0; i < swatches.Count; i++)
                {
                    swatches[i].BorderBrush = i == color ? Ui.Brush(palette.Accent) : Brushes.Transparent;
                    swatches[i].Background = i == color ? Ui.Brush(palette.Line) : Brushes.Transparent;
                    AutomationProperties.SetName(swatches[i], ColorNames[i] + (i == color ? "，已选" : ""));
                }
            };
            for (int i = 0; i < 8; i++)
            {
                int index = i;
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var swatch = Ui.Button("", ColorNames[i], delegate { setColor(index); });
                swatch.Width = 29;
                swatch.MinHeight = swatch.Height = 29;
                swatch.Padding = new Thickness(0);
                swatch.Content = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(5), Background = Ui.Brush(Ui.ProjectColor(i, palette)) };
                swatches.Add(swatch);
                At(row, swatch, i);
            }
            setColor(color);
            page.Children.Add(row);
            var error = Ui.Text("", 12, Danger);
            error.Margin = new Thickness(4, 4, 4, 5);
            error.TextWrapping = TextWrapping.Wrap;
            page.Children.Add(error);
            input.TextChanged += delegate { error.Text = ""; };
            Action save = delegate
            {
                Project created = null;
                try
                {
                    if (creating) created = stageProject == null ? controller.Tasks.CreateProject(input.Text.Trim(), color) :
                        stageProject(input.Text.Trim(), color);
                    else if (current()) controller.Tasks.EditProject(project, input.Text.Trim(), color);
                    else return;
                }
                catch (ArgumentException ex)
                {
                    error.Text = ex.Message;
                    input.Focus();
                    return;
                }
                if (creating) choose(created.Id);
                else { search.Clear(); ShowList(project.Id); }
            };
            input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; save(); }
            };
            var footer = Row();
            if (!creating)
            {
                Button remove = ActionButton("删除项目", delegate { ConfirmRemoval(project, input.Text, color, current); }, false);
                remove.HorizontalAlignment = HorizontalAlignment.Left;
                remove.Foreground = Ui.Brush(Danger);
                remove.Padding = new Thickness(6, 3, 6, 3);
                footer.Children.Add(remove);
            }
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(ActionButton("取消", back, false));
            actions.Children.Add(ActionButton(stageProject != null ? "选用新项目" : creating ? "创建并选择" : "保存", save, true));
            At(footer, actions, 1);
            page.Children.Add(footer);
            FocusWhenReady(input);
        }

        void ConfirmRemoval(Project project, string name, int color, Func<bool> current)
        {
            if (!current()) return;
            Action back = delegate { Edit(project, name, color, current); };
            Header("删除项目？", back);
            var prompt = Ui.Text(project.Name, 14, palette.Ink);
            prompt.TextTrimming = TextTrimming.CharacterEllipsis;
            prompt.ToolTip = project.Name;
            prompt.Margin = new Thickness(5, 7, 5, 2);
            page.Children.Add(prompt);
            var message = Ui.Text("所有便签中的相关任务和草稿都会保留，移至「未分类」。", 12, palette.Muted);
            message.TextWrapping = TextWrapping.Wrap;
            message.Margin = new Thickness(5, 3, 5, 16);
            page.Children.Add(message);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button stop = ActionButton("取消", back, false);
            actions.Children.Add(stop);
            Button remove = ActionButton("确认删除", delegate
            {
                if (!current()) return;
                controller.Tasks.RemoveProject(project);
                search.Clear();
                ShowList(null);
            }, true);
            remove.Background = Ui.Brush(Danger);
            actions.Children.Add(remove);
            page.Children.Add(actions);
            FocusWhenReady(stop);
        }
    }
}
