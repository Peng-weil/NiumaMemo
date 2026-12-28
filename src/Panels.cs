using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace LightNote
{
    static class PanelTheme
    {
        public const string Paper = "#FCFCFB", Ink = "#202020", Muted = "#686967", Accent = "#1C1C1B";
        public const string Line = "#E6E6E3", Tint = "#EAEAE8";

        public static void Surface(Border shell)
        {
            shell.Background = Ui.Brush(Paper); shell.BorderBrush = Ui.Brush(Line);
        }

        public static void Compact(Button button)
        {
            button.MinHeight = 26; button.FontSize = 12; button.Padding = new Thickness(10, 4, 10, 4);
        }
    }

    public sealed class FontChoice
    {
        public string Source { get; set; }
        public string Label { get; set; }
    }

    public sealed class AppearanceWindow : SoftWindow
    {
        readonly Controller controller;
        readonly NoteWindow noteWindow;
        readonly Note note;
        TextBlock sizeText, themeText, sample, defaultStatus;
        Border samplePlate;
        Button defaults, revert;
        readonly string initialFont, initialTheme;
        readonly bool initialBold;
        readonly double initialSize;
        Action undoDefaults;
        readonly List<Button> swatches = new List<Button>();
        bool ready;
        public AppearanceWindow(Controller controller, NoteWindow noteWindow)
        {
            this.controller = controller; this.noteWindow = noteWindow; note = noteWindow.Note;
            initialFont = note.Font; initialTheme = note.Theme; initialBold = note.Bold; initialSize = note.FontSize;
            Title = "牛马备忘录 · 字体和配色"; Width = 350; Height = 346; ShowInTaskbar = false;
            PanelTheme.Surface(Shell);
            Layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            Layout.RowDefinitions.Add(new RowDefinition()); Layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(51) });
            Layout.Children.Add(MakeHeader("字体和配色", Close));
            Grid body = new Grid { Margin = new Thickness(16, 1, 16, 0) };
            foreach (double h in new[] { 31.0, 44, 24, 35, 11 })
                body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(h) });
            body.RowDefinitions.Add(new RowDefinition());
            Grid familyRow = new Grid();
            familyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            familyRow.ColumnDefinitions.Add(new ColumnDefinition());
            familyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(67) });
            familyRow.Children.Add(Label("字体"));
            List<FontChoice> choices = new List<FontChoice>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FontFamily family in Fonts.SystemFontFamilies.OrderBy(f => f.Source))
            {
                string localized;
                if (!family.FamilyNames.TryGetValue(XmlLanguage.GetLanguage("zh-cn"), out localized)) localized = family.Source;
                if (seen.Add(family.Source)) choices.Add(new FontChoice { Source = family.Source, Label = localized });
            }
            string[] preferred = { "Microsoft YaHei UI", "Microsoft YaHei", "DengXian", "Segoe UI", "SimSun", "KaiTi" };
            choices = choices.OrderBy(c => { int i = Array.IndexOf(preferred, c.Source); return i < 0 ? 100 : i; }).ThenBy(c => c.Label).ToList();
            FontChoice selected = choices.FirstOrDefault(c => c.Source == note.Font);
            if (selected == null) { selected = new FontChoice { Source = note.Font, Label = note.Font }; choices.Insert(0, selected); }
            ComboBox fonts = new ComboBox { ItemsSource = choices, DisplayMemberPath = "Label", SelectedItem = selected,
                FontSize = 12, Height = 30, MaxDropDownHeight = 255, Foreground = Ui.Brush(PanelTheme.Ink),
                Background = Brushes.White, BorderBrush = Ui.Brush(PanelTheme.Line),
                Template = (ControlTemplate)XamlReader.Parse(FontPickerTemplate) };
            AutomationProperties.SetName(fonts, "便签字体");
            TextSearch.SetTextPath(fonts, "Label");
            fonts.SelectionChanged += delegate { if (ready && fonts.SelectedItem != null) { note.Font = ((FontChoice)fonts.SelectedItem).Source; Apply(); } };
            Grid.SetColumn(fonts, 1); familyRow.Children.Add(fonts);
            StackPanel weight = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            CheckBox bold = new CheckBox { IsChecked = note.Bold, Foreground = Ui.Brush(PanelTheme.Accent),
                Background = Brushes.White, BorderBrush = Ui.Brush("#9C9C9A"), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(bold, "加粗字体");
            bold.Checked += delegate { if (ready) { note.Bold = true; Apply(); } }; bold.Unchecked += delegate { if (ready) { note.Bold = false; Apply(); } };
            TextBlock weightLabel = Label("加粗"); weightLabel.Margin = new Thickness(4, 0, 0, 0); weightLabel.Cursor = Cursors.Hand;
            weightLabel.MouseLeftButtonUp += delegate { bold.IsChecked = bold.IsChecked != true; };
            weight.Children.Add(bold); weight.Children.Add(weightLabel); Grid.SetColumn(weight, 2); familyRow.Children.Add(weight);
            body.Children.Add(familyRow);
            Grid sizes = new Grid();
            sizes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) }); sizes.ColumnDefinitions.Add(new ColumnDefinition());
            sizes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            sizes.Children.Add(Label("字号"));
            Slider size = new Slider { Minimum = 12, Maximum = 30, Value = note.FontSize, TickFrequency = 1, IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true, Height = 22, Foreground = Ui.Brush(PanelTheme.Accent),
                Template = (ControlTemplate)XamlReader.Parse(SizeTemplate) };
            AutomationProperties.SetName(size, "便签字号");
            size.ValueChanged += delegate { if (ready) { note.FontSize = Math.Round(size.Value); sizeText.Text = note.FontSize.ToString("0"); Apply(); } };
            Grid.SetColumn(size, 1); sizes.Children.Add(size);
            sizeText = Ui.Text(note.FontSize.ToString("0"), 13, PanelTheme.Accent); sizeText.HorizontalAlignment = HorizontalAlignment.Right;
            sizeText.FontWeight = FontWeights.SemiBold; Grid.SetColumn(sizeText, 2); sizes.Children.Add(sizeText);
            Grid.SetRow(sizes, 1); body.Children.Add(sizes);
            Grid colorLabel = new Grid(); colorLabel.ColumnDefinitions.Add(new ColumnDefinition()); colorLabel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            colorLabel.Children.Add(Label("配色")); themeText = Ui.Text(Palette.Get(note.Theme).Name, 11.5, PanelTheme.Muted);
            Grid.SetColumn(themeText, 1); colorLabel.Children.Add(themeText); Grid.SetRow(colorLabel, 2); body.Children.Add(colorLabel);
            UniformGrid colors = new UniformGrid { Rows = 1, Columns = Palette.All.Length, Margin = new Thickness(-3, 1, -3, 0) };
            foreach (Palette palette in Palette.All)
            {
                Palette captured = palette;
                Button swatch = Ui.Button("", palette.Name, delegate { note.Theme = captured.Key; Apply(); }); swatch.Tag = palette.Key;
                swatch.Height = 29; swatch.MinHeight = 27; swatch.Margin = new Thickness(3, 0, 3, 0); swatch.Padding = new Thickness(3);
                swatch.Background = Ui.Brush(palette.Dot); swatches.Add(swatch); colors.Children.Add(swatch);
            }
            Grid.SetRow(colors, 3); body.Children.Add(colors);
            samplePlate = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 2, 10, 2),
                BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(PanelTheme.Line) };
            sample = Ui.Text("会议纪要  Aa  123", note.FontSize, Palette.Get(note.Theme).Ink);
            sample.TextTrimming = TextTrimming.CharacterEllipsis; sample.HorizontalAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetName(sample, "字体和配色预览");
            samplePlate.Child = sample; Grid.SetRow(samplePlate, 5); body.Children.Add(samplePlate);
            Grid.SetRow(body, 1); Layout.Children.Add(body);
            Grid buttons = new Grid { Margin = new Thickness(16, 10, 16, 12) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition());
            revert = Ui.Button("还原", "还原打开面板时的便签样式", delegate
            {
                ready = false;
                fonts.SelectedItem = selected;
                bold.IsChecked = note.Bold = initialBold;
                size.Value = note.FontSize = initialSize;
                note.Font = initialFont; note.Theme = initialTheme;
                ready = true; Apply();
            });
            PanelTheme.Compact(revert); revert.Margin = new Thickness(0, 0, 8, 0);
            revert.BorderBrush = Ui.Brush(PanelTheme.Line); revert.Foreground = Ui.Brush(PanelTheme.Ink);
            revert.MinWidth = 68; buttons.Children.Add(revert);
            defaults = Ui.Button("", "设为新便签的默认样式", ToggleDefaults);
            PanelTheme.Compact(defaults);
            defaults.Background = Ui.Brush(PanelTheme.Tint); defaults.Foreground = Ui.Brush(PanelTheme.Accent);
            Grid.SetColumn(defaults, 1); buttons.Children.Add(defaults);
            defaultStatus = Ui.Text("当前为新便签的默认样式", 12, PanelTheme.Muted);
            defaultStatus.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(defaultStatus, 1); buttons.Children.Add(defaultStatus);
            Grid.SetRow(buttons, 2); Layout.Children.Add(buttons); ready = true; UpdatePreview();
            Activated += delegate { UpdatePreview(); };
            Loaded += delegate { fonts.Focus(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape && !fonts.IsDropDownOpen) { Close(); e.Handled = true; } };
        }
        static TextBlock Label(string value) { return Ui.Text(value, 12, PanelTheme.Ink); }
        bool IsDefault()
        {
            var store = controller.Store;
            return note.Font == store.DefaultFont && note.Theme == store.DefaultTheme &&
                   note.FontSize == store.DefaultFontSize && note.Bold == store.DefaultBold;
        }
        void ToggleDefaults()
        {
            if (IsDefault())
            {
                if (undoDefaults != null) { undoDefaults(); undoDefaults = null; }
            }
            else
            {
                var store = controller.Store;
                string font = store.DefaultFont, theme = store.DefaultTheme;
                bool bold = store.DefaultBold;
                double size = store.DefaultFontSize;
                undoDefaults = delegate
                {
                    store.DefaultFont = font; store.DefaultTheme = theme;
                    store.DefaultFontSize = size; store.DefaultBold = bold; controller.Changed();
                };
                controller.SetDefaults(note);
            }
            UpdatePreview();
        }
        void Apply() { noteWindow.Render(); controller.Changed(); UpdatePreview(); }
        void UpdatePreview()
        {
            Palette palette = Palette.Get(note.Theme); themeText.Text = palette.Name; samplePlate.Background = Ui.Brush(palette.Paper);
            sizeText.Text = note.FontSize.ToString("0");
            bool changed = note.Font != initialFont || note.FontSize != initialSize || note.Theme != initialTheme || note.Bold != initialBold;
            revert.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            bool current = IsDefault();
            defaults.Visibility = current && undoDefaults == null ? Visibility.Collapsed : Visibility.Visible;
            defaultStatus.Visibility = defaults.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            defaults.Content = !current ? "设为新便签的默认样式" : "已设为默认  ·  撤销";
            defaults.ToolTip = !current ? "仅影响之后新建的便签" : "恢复之前的新便签默认样式";
            AutomationProperties.SetName(defaults, (string)defaults.Content);
            sample.Foreground = Ui.Brush(palette.Ink);
            sample.FontFamily = note.View == "tasks" ? Ui.TaskFont(note) : new FontFamily(note.Font + ", Microsoft YaHei UI");
            sample.FontSize = note.FontSize; sample.FontWeight = note.Bold ? FontWeights.Bold : FontWeights.Normal;
            foreach (Button swatch in swatches)
            {
                bool selected = (string)swatch.Tag == palette.Key;
                swatch.BorderBrush = Ui.Brush(selected ? PanelTheme.Accent : "#120E172C");
                swatch.BorderThickness = new Thickness(selected ? 1.5 : 1);
                swatch.Content = selected ? Ui.Icon("check", palette.Ink) : null;
                AutomationProperties.SetItemStatus(swatch, selected ? "已选" : "");
            }
        }
        const string FontPickerTemplate = @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
            xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
          <Grid>
            <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
              <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'/></ControlTemplate></ToggleButton.Template>
            </ToggleButton>
            <Border x:Name='Field' CornerRadius='4' BorderThickness='1' BorderBrush='{TemplateBinding BorderBrush}' Background='{TemplateBinding Background}' IsHitTestVisible='False'>
              <Grid>
                <TextBlock VerticalAlignment='Center' TextTrimming='CharacterEllipsis' Margin='9,0,25,0' Text='{Binding SelectedItem.Label, RelativeSource={RelativeSource TemplatedParent}}'/>
                <Path Data='M0,0 L4,4 8,0' StrokeThickness='1.4' Stroke='#686967' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,9,0'/>
              </Grid>
            </Border>
            <Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False'>
              <Border Background='White' CornerRadius='4' BorderBrush='#D2D2CD' BorderThickness='1' Padding='3'
                MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>
                <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' CanContentScroll='True'>
                  <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Field' Property='BorderBrush' Value='#1C1C1B'/></Trigger>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Field' Property='BorderBrush' Value='#81817D'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>";
        const string SizeTemplate = @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
            xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
          <Grid Background='Transparent'>
            <Grid.Resources>
              <ControlTemplate x:Key='Rail' TargetType='RepeatButton'>
                <Border Background='{TemplateBinding Background}' Height='3' CornerRadius='1.5'/>
              </ControlTemplate>
            </Grid.Resources>
            <Track x:Name='PART_Track' VerticalAlignment='Center'>
              <Track.DecreaseRepeatButton><RepeatButton Focusable='False' Background='#1C1C1B' Template='{StaticResource Rail}' Command='Slider.DecreaseLarge'/></Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width='14' Height='14' Cursor='Hand'>
                  <Thumb.Template><ControlTemplate TargetType='Thumb'><Ellipse Fill='White' Stroke='#1C1C1B' StrokeThickness='2.4'/></ControlTemplate></Thumb.Template>
                </Thumb>
              </Track.Thumb>
              <Track.IncreaseRepeatButton><RepeatButton Focusable='False' Background='#E2E2DE' Template='{StaticResource Rail}' Command='Slider.IncreaseLarge'/></Track.IncreaseRepeatButton>
            </Track>
          </Grid>
        </ControlTemplate>";
    }

    public sealed class NotesWindow : SoftWindow
    {
        readonly Controller controller;
        TextBox query;
        StackPanel cards;
        ScrollViewer scroll;
        Button activeTab, trashTab;
        bool trashed;
        public NotesWindow(Controller controller)
        {
            this.controller = controller; Title = "牛马备忘录 · 便签列表"; Width = 438; Height = 444; ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; PanelTheme.Surface(Shell);
            Layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            Layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            Layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(45) });
            Layout.RowDefinitions.Add(new RowDefinition());
            Layout.Children.Add(MakeHeader("便签列表", Hide));
            Border search = new Border { Background = Brushes.White, BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(PanelTheme.Line),
                CornerRadius = new CornerRadius(4), Margin = new Thickness(16, 0, 16, 0), Padding = new Thickness(9, 0, 3, 0) };
            Grid searchGrid = new Grid();
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition()); searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 11.5,6.5 A 5,5 0 1 1 1.5,6.5 A 5,5 0 1 1 11.5,6.5 M 10,10 L 14,14"),
                Stroke = Ui.Brush(PanelTheme.Muted), StrokeThickness = 1.4, StrokeEndLineCap = PenLineCap.Round, Width = 16, Height = 16,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
            query = Ui.Input("搜索便签", "", 12.5, PanelTheme.Ink);
            TextBlock hint = Ui.Text("搜索便签、任务、阶段、笔记或日期", 12, PanelTheme.Muted); hint.IsHitTestVisible = false;
            Button clear = Ui.IconButton("close", "清空搜索", PanelTheme.Muted, delegate { query.Clear(); query.Focus(); });
            clear.Visibility = Visibility.Collapsed;
            query.GotKeyboardFocus += delegate { search.BorderBrush = Ui.Brush("#858582"); };
            query.LostKeyboardFocus += delegate { search.BorderBrush = Ui.Brush(PanelTheme.Line); };
            search.MouseLeftButtonDown += delegate { query.Focus(); };
            query.TextChanged += delegate {
                bool empty = String.IsNullOrEmpty(query.Text);
                hint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                clear.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                Refresh(); scroll.ScrollToTop();
            };
            Grid.SetColumn(query, 1); Grid.SetColumn(hint, 1); Grid.SetColumn(clear, 2);
            searchGrid.Children.Add(query); searchGrid.Children.Add(hint); searchGrid.Children.Add(clear);
            search.Child = searchGrid; Grid.SetRow(search, 1); Layout.Children.Add(search);
            Grid bar = new Grid { Margin = new Thickness(16, 0, 16, 0) };
            StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            activeTab = Ui.Button("全部便签", "查看全部便签", delegate { trashed = false; Refresh(); scroll.ScrollToTop(); });
            trashTab = Ui.Button("回收站", "查看回收站", delegate { trashed = true; Refresh(); scroll.ScrollToTop(); });
            PanelTheme.Compact(activeTab); PanelTheme.Compact(trashTab); trashTab.Margin = new Thickness(3, 0, 0, 0);
            tabs.Children.Add(activeTab); tabs.Children.Add(trashTab); bar.Children.Add(tabs);
            Button add = Ui.Button("", "新建便签", delegate { Hide(); controller.NewNote(); }); PanelTheme.Compact(add);
            add.Background = Ui.Brush(PanelTheme.Accent); add.VerticalAlignment = VerticalAlignment.Center; add.HorizontalAlignment = HorizontalAlignment.Right;
            StackPanel addLabel = new StackPanel { Orientation = Orientation.Horizontal };
            addLabel.Children.Add(Ui.Glyph("plus", "#FFFFFF", 13)); TextBlock addText = Ui.Text("新建便签", 12, "#FFFFFF");
            addText.Margin = new Thickness(4, 0, 0, 0); addLabel.Children.Add(addText); add.Content = addLabel; bar.Children.Add(add);
            Grid.SetRow(bar, 2); Layout.Children.Add(bar);
            Border line = new Border { Height = 1, Background = Ui.Brush(PanelTheme.Line), VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetRow(line, 2); Layout.Children.Add(line);
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(9, 3, 5, 8) };
            cards = new StackPanel { Margin = new Thickness(0, 0, 4, 0) }; scroll.Content = cards; Grid.SetRow(scroll, 3); Layout.Children.Add(scroll);
            IsVisibleChanged += delegate
            {
                if (IsVisible) return;
                trashed = false; query.Clear(); scroll.ScrollToTop();
            };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) { if (!controller.Exiting) { e.Cancel = true; Hide(); } };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.N && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
                { e.Handled = true; if (!e.IsRepeat) { Hide(); controller.NewNote(); } return; }
                if (e.Key == Key.Escape) { if (query.Text.Length > 0) { query.Clear(); query.Focus(); } else Hide(); e.Handled = true; }
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { query.Focus(); query.SelectAll(); e.Handled = true; }
                if (query.IsKeyboardFocused && (e.Key == Key.Down || (e.Key == Key.Enter && !trashed)))
                {
                    var first = cards.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Button>()).FirstOrDefault();
                    if (first == null) return;
                    if (e.Key == Key.Down) first.Focus();
                    else first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    e.Handled = true;
                }
            };
        }
        internal void FocusSearch()
        {
            // WPF restores a hidden window's previous keyboard focus on activation.
            // Wait until that handoff is complete before accepting a search.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(delegate
            {
                if (!IsVisible || !IsActive) return;
                Keyboard.Focus(query);
                query.SelectAll();
            }));
        }
        static void Tab(Button button, string title, int count, bool selected)
        {
            button.Content = title + "  " + count;
            button.Background = selected ? Ui.Brush(PanelTheme.Tint) : Brushes.Transparent;
            button.Foreground = Ui.Brush(selected ? PanelTheme.Accent : PanelTheme.Muted);
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            AutomationProperties.SetItemStatus(button, selected ? "已选" : "");
        }
        internal static bool JournalConflict(NoteStore store, Note note)
        {
            return !String.IsNullOrEmpty(note.JournalDate) &&
                store.Notes.Any(other => other != note && !other.Trashed && other.JournalDate == note.JournalDate);
        }
        void Restore(Note note, bool asNote)
        {
            // A new entry for the same day may have been written while this page was in the trash.
            if (!note.Trashed || asNote != JournalConflict(controller.Store, note)) { Refresh(); return; }
            if (asNote) { note.JournalDate = null; note.View = "note"; }
            Hide(); controller.Restore(note);
        }
        internal static string Preview(Note note, string term)
        {
            var hit = NoteLookup.Find(note, null, term, DateTime.Today);
            return hit == null ? null : hit.Preview;
        }

        void CardMenu(Note note, Button anchor)
        {
            var menu = new CompactMenu { Owner = this };
            menu.Add("打开便签", "show", delegate { Hide(); controller.ShowNote(note); });
            menu.Add("重命名", "pencil", delegate {
                Hide(); controller.ShowNote(note); controller.GetWindow(note).Rename();
            });
            if (controller.IsOpen(note))
                menu.Add("收起便签", "hide", delegate { controller.HideNote(note); Refresh(); });
            menu.Separator();
            menu.Add("移到回收站", "trash", delegate {
                Hide(); controller.ShowNote(note); controller.GetWindow(note).ConfirmTrash(note);
            });
            if (anchor != null) menu.ShowBy(anchor); else menu.ShowAtCursor();
        }
        void Empty(bool searching)
        {
            var state = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 56, 0, 0) };
            var plate = new Border { Width = 38, Height = 38, Background = Ui.Brush("#EAEAE8"), CornerRadius = new CornerRadius(12),
                Child = Ui.Glyph(trashed ? "trash" : "note", "#777772", 18) };
            state.Children.Add(plate);
            var label = Ui.Text(searching ? "没有匹配的便签" : trashed ? "回收站为空" : "暂无便签", 13, PanelTheme.Muted);
            label.HorizontalAlignment = HorizontalAlignment.Center; label.Margin = new Thickness(0, 10, 0, 6); state.Children.Add(label);
            if (searching)
            {
                Button reset = Ui.Button("查看全部", "清空当前筛选", delegate { query.Clear(); query.Focus(); });
                PanelTheme.Compact(reset); reset.Foreground = Ui.Brush(PanelTheme.Accent); state.Children.Add(reset);
            }
            cards.Children.Add(state);
        }
        public void Refresh()
        {
            if (cards == null) return;
            cards.Children.Clear(); string search = query.Text.Trim();
            var byNote = controller.Store.PlannerTasks.ToLookup(t => t.NoteId);
            var today = DateTime.Today;
            var snippets = controller.Store.Notes.ToDictionary(n => n, n => NoteLookup.Find(n, byNote[n.Id], search, today));
            List<Note> matched = controller.Store.Notes.Where(n => snippets[n] != null).ToList();
            int discarded = matched.Count(n => n.Trashed);
            Tab(activeTab, "全部便签", matched.Count - discarded, !trashed);
            Tab(trashTab, "回收站", discarded, trashed);
            List<Note> visible = matched.Where(n => n.Trashed == trashed).Reverse()
                .OrderByDescending(n => controller.IsCurrent(n)).ThenByDescending(n => controller.IsOpen(n)).ToList();
            if (visible.Count == 0) { Empty(search.Length > 0); return; }
            foreach (Note note in visible)
            {
                Note captured = note; Palette palette = Palette.Get(note.Theme);
                Grid grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Border dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2), BorderThickness = new Thickness(1),
                    BorderBrush = Ui.Brush("#120E172C"), Background = Ui.Brush(palette.Dot), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                grid.Children.Add(dot);
                TextBlock title = Ui.Text(note.DisplayTitle, 13, PanelTheme.Ink);
                title.FontWeight = FontWeights.SemiBold; title.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetColumn(title, 1); grid.Children.Add(title);
                var match = snippets[note];
                TextBlock preview = Ui.Text(match.Preview, 12, PanelTheme.Muted); preview.Margin = new Thickness(0, 3, 0, 0);
                preview.TextTrimming = TextTrimming.CharacterEllipsis; Grid.SetRow(preview, 1); Grid.SetColumn(preview, 1); grid.Children.Add(preview);
                if (cards.Children.Count > 0) cards.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 0, 8, 0), Background = Ui.Brush(PanelTheme.Line) });
                if (trashed)
                {
                    bool asNote = JournalConflict(controller.Store, note);
                    Button restore = Ui.Button(asNote ? "恢复为便签" : "恢复", "恢复便签：" + note.DisplayTitle, delegate { Restore(captured, asNote); });
                    PanelTheme.Compact(restore); restore.Foreground = Ui.Brush(PanelTheme.Accent); restore.Background = Ui.Brush(PanelTheme.Tint);
                    restore.Margin = new Thickness(8, 0, 0, 0); restore.VerticalAlignment = VerticalAlignment.Center;
                    restore.ToolTip = asNote ? "当天已有日志，恢复为独立便签，保留两份内容" : "恢复并打开";
                    Grid.SetRowSpan(restore, 2); Grid.SetColumn(restore, 2); grid.Children.Add(restore);
                    grid.Margin = new Thickness(8); cards.Children.Add(grid);
                }
                else
                {
                    bool journal = !String.IsNullOrEmpty(note.JournalDate);
                    bool current = controller.IsCurrent(note);
                    string state = journal ? "日志" : current ? "当前" : controller.IsOpen(note) ? "已打开" : "已收起";
                    var status = Ui.Text(state, 11, current ? "#16734C" : PanelTheme.Muted);
                    status.Margin = new Thickness(8, 0, 0, 0); status.HorizontalAlignment = HorizontalAlignment.Right;
                    if (current) status.FontWeight = FontWeights.SemiBold;
                    Grid.SetColumn(status, 2); grid.Children.Add(status);
                    if (match.Pending > 0)
                    {
                        var count = Ui.Text("待办 " + match.Pending, 11.5, PanelTheme.Muted);
                        count.Margin = new Thickness(8, 3, 0, 0); count.HorizontalAlignment = HorizontalAlignment.Right;
                        Grid.SetColumn(count, 2); Grid.SetRow(count, 1); grid.Children.Add(count);
                    }
                    else Grid.SetColumnSpan(preview, 2);
                    var card = Ui.Button("", "打开便签：" + note.DisplayTitle, delegate {
                        Hide(); controller.ShowNote(captured);
                        if (!journal) controller.GetWindow(captured).OpenListMatch(match);
                    });
                    card.HorizontalContentAlignment = HorizontalAlignment.Stretch; card.Padding = new Thickness(7);
                    card.ToolTip = note.DisplayTitle + " · " + (journal ? note.JournalDate : "创建于 " + note.Created) +
                        (match.Preview.Length > 21 ? "\n" + match.Preview : "");
                    card.Content = grid;
                    var row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                    row.Children.Add(card);
                    if (!journal)
                    {
                        Button more = null;
                        more = Ui.IconButton("more", "管理便签：" + note.DisplayTitle, PanelTheme.Muted, delegate { CardMenu(captured, more); });
                        more.ToolTip = "重命名、收起或移到回收站";
                        more.Padding = new Thickness(4); more.Width = 26; more.Height = 26; more.MinHeight = 26;
                        more.VerticalAlignment = VerticalAlignment.Center;
                        card.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; CardMenu(captured, null); };
                        Grid.SetColumn(more, 1); row.Children.Add(more);
                    }
                    cards.Children.Add(row);
                }
            }
        }
    }
}
