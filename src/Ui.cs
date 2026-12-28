using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;

namespace LightNote
{
    public sealed class Palette
    {
        public string Key, Name, Paper, Ink, Muted, Accent, Line, Dot;
        public Palette(string key, string name, string paper, string ink, string muted, string accent, string line, string dot)
        { Key = key; Name = name; Paper = paper; Ink = ink; Muted = muted; Accent = accent; Line = line; Dot = dot; }
        public static readonly Palette[] All = {
            new Palette("slate", "瓷白", "#FCFCFB", "#202020", "#686967", "#1C1C1B", "#E6E6E3", "#F0F0EB"),
            new Palette("cream", "燕麦白", "#FFFCF4", "#2C3934", "#71786C", "#416D56", "#E8E7DA", "#F2E7C5"),
            new Palette("sage", "鼠尾草", "#EFF5EC", "#35473A", "#7D8E7A", "#507358", "#DCE7D7", "#BDCEB3"),
            new Palette("rose", "浅杏粉", "#FCF0EB", "#59413D", "#A0887E", "#A16E60", "#EFDCD4", "#E4B7A8"),
            new Palette("sky", "雾蓝色", "#EEF4F8", "#354958", "#7D91A0", "#567D99", "#DCE6ED", "#B3CBDD"),
            new Palette("lilac", "淡紫色", "#F4EFF9", "#4E435C", "#9686A4", "#806492", "#E6DDED", "#CBB8DC"),
            new Palette("dark", "夜色", "#1D1D1F", "#F4F4F2", "#ADADAE", "#F1F1EF", "#343436", "#29292B")
        };
        public static Palette Get(string key) { return All.FirstOrDefault(p => p.Key == key) ?? All[0]; }
    }

    public static class Ui
    {
        internal const double MenuRadius = 4;
        internal static StackPanel MenuRows()
        {
            var items = new StackPanel { Margin = new Thickness(3) };
            items.Resources["ButtonRadius"] = new CornerRadius(2);
            return items;
        }
        public static Brush Brush(string color) { return (SolidColorBrush)new BrushConverter().ConvertFromString(color); }
        public static readonly FontFamily InterfaceFont = new FontFamily("Microsoft YaHei UI, Segoe UI");
        // Windows' regular UI faces for mixed Latin and Chinese. A chosen typeface always takes priority.
        static readonly FontFamily TaskDefault = new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
        internal static FontFamily TaskFont(Note note)
        {
            return note.Font == "Microsoft YaHei UI" ? TaskDefault : new FontFamily(note.Font + ", Microsoft YaHei UI, Segoe UI");
        }
        public static ImageSource AppImage;
        public static readonly FontFamily Figures = new FontFamily("Consolas, Microsoft YaHei UI");
        static readonly string[] light = { "#437DC0", "#D09141", "#2D998B", "#8A9298", "#936DA9", "#BB577C", "#398745", "#2583BB" };
        static readonly string[] dark = { "#91A5FF", "#F1AC71", "#57CDC5", "#ACB3C4", "#BB99F0", "#EC8FAF", "#86C98C", "#79BEE9" };
        public static string ProjectColor(int index, Palette p)
        {
            string[] colors = p.Key == "dark" ? dark : light;
            return index >= 0 && index < colors.Length ? colors[index] : p.Muted;
        }
        public static FrameworkElement ProjectDot(int index, Palette p)
        {
            return new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(5),
                VerticalAlignment = VerticalAlignment.Center, Background = Brush(ProjectColor(index, p)) };
        }
        internal const string UnclassifiedName = "未分类";
        internal static FrameworkElement UnclassifiedDot(Palette p)
        {
            var ring = new System.Windows.Shapes.Ellipse {
                Width = 8, Height = 8, StrokeThickness = 1.25,
                Stroke = Brush(p.Key == "dark" ? "#CBCBCB" : "#555555"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = false, IsHitTestVisible = false
            };
            AutomationProperties.SetAutomationId(ring, "UnclassifiedProjectIcon");
            return ring;
        }
        public static FrameworkElement ProjectLabel(Project project, Palette p, double maxWidth, string fallback, bool active)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // Null also represents the all-projects filter and the project button placeholder.
            if (project != null || fallback == UnclassifiedName)
            {
                var dot = project == null ? UnclassifiedDot(p) : ProjectDot(project.Color, p);
                dot.Width = dot.Height = 7;
                dot.Margin = new Thickness(0, 0, 5, 0); row.Children.Add(dot);
            }
            var label = Text(project == null ? fallback : project.Name, 11.5, active ? p.Accent : p.Muted);
            label.MaxWidth = maxWidth; label.TextTrimming = TextTrimming.CharacterEllipsis;
            if (active) label.FontWeight = FontWeights.SemiBold;
            row.Children.Add(label); return row;
        }
        public static void Milestone(Border badge, string label, Palette palette, string kind = null)
        {
            badge.Visibility = String.IsNullOrEmpty(label) ? Visibility.Collapsed : Visibility.Visible;
            if (String.IsNullOrEmpty(label)) { badge.Child = null; return; }
            bool holiday = kind == null ? HolidayCalendar.IsLabel(label) : kind == "time";
            string ink = holiday ? (palette.Key == "dark" ? "#FFAC94" : "#AE4436") : palette.Ink;
            badge.Background = Brush(holiday ? (palette.Key == "dark" ? "#393037" : "#FCEBE6") : palette.Line);
            badge.Padding = new Thickness(4, 0.5, 4, 0.5);
            badge.CornerRadius = new CornerRadius(3); badge.VerticalAlignment = VerticalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (holiday && label.StartsWith("春节"))
            {
                var icon = Glyph("lantern", ink, 11);
                icon.Margin = new Thickness(0, 0, 2, 0); row.Children.Add(icon);
            }
            var name = Text(label, 10.5, ink);
            name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxWidth = 60;
            row.Children.Add(name); badge.Child = row; badge.ToolTip = label;
            AutomationProperties.SetName(badge, "重要节点 " + label);
        }
        public static FrameworkElement Glyph(string kind, string color, double size)
        {
            FrameworkElement icon = Icon(kind, color);
            icon.Width = icon.Height = size; return icon;
        }
        public static void Initialize(Application app)
        {
            string xaml = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='ToolTip'>
    <Setter Property='Foreground' Value='#FAFAFA'/><Setter Property='Background' Value='#FA242424'/>
    <Setter Property='FontFamily' Value='Microsoft YaHei UI, Segoe UI'/><Setter Property='FontSize' Value='11.5'/>
    <Setter Property='Padding' Value='9,5'/><Setter Property='HasDropShadow' Value='False'/>
    <Setter Property='MaxWidth' Value='322'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
      <Border CornerRadius='5' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
        <ContentPresenter>
          <ContentPresenter.Resources>
            <DataTemplate DataType='{x:Type sys:String}' xmlns:sys='clr-namespace:System;assembly=mscorlib'>
              <TextBlock Text='{Binding}' TextWrapping='Wrap'/>
            </DataTemplate>
          </ContentPresenter.Resources>
        </ContentPresenter>
      </Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <CornerRadius x:Key='ButtonRadius'>5</CornerRadius>
  <Style TargetType='Button'>
    <Setter Property='ToolTipService.InitialShowDelay' Value='480'/>
    <Setter Property='ToolTipService.BetweenShowDelay' Value='100'/>
    <Setter Property='ToolTipService.ShowDuration' Value='5500'/>
    <Setter Property='Background' Value='Transparent'/><Setter Property='BorderBrush' Value='Transparent'/>
    <Setter Property='Foreground' Value='#242424'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Padding' Value='10,6'/>
    <Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='HorizontalContentAlignment' Value='Center'/><Setter Property='VerticalContentAlignment' Value='Center'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Grid x:Name='Plate' Background='Transparent'>
        <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='{DynamicResource ButtonRadius}'/>
        <Border x:Name='Hover' CornerRadius='{DynamicResource ButtonRadius}' IsHitTestVisible='False'/>
        <Border Padding='{TemplateBinding Padding}' BorderThickness='{TemplateBinding BorderThickness}'>
          <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
        </Border>
      </Grid><ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Hover' Property='Background' Value='#1C828282'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='Hover' Property='Background' Value='#38828282'/></Trigger>
        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Hover' Property='Background' Value='#20828282'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Plate' Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Background' Value='Transparent'/><Setter Property='BorderThickness' Value='0'/><Setter Property='Padding' Value='0'/>
    <Setter Property='SelectionBrush' Value='#ACB5C6'/><Setter Property='SelectionOpacity' Value='0.5'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='CaretBrush' Value='{Binding Foreground, RelativeSource={RelativeSource Self}}'/>
    <Setter Property='VerticalContentAlignment' Value='Center'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><ScrollViewer x:Name='PART_ContentHost'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='CheckBox'>
    <Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <Grid Width='21' Height='21' Background='Transparent'>
        <Border x:Name='Box' Margin='4' CornerRadius='2' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1.1'/>
        <Path x:Name='Tick' Data='M 7,10.5 L 9.5,13 L 14,8' StrokeThickness='1.5' Stroke='{TemplateBinding Background}' StrokeStartLineCap='Round' StrokeEndLineCap='Round' Visibility='Collapsed'/>
      </Grid><ControlTemplate.Triggers>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='Box' Property='Background' Value='{Binding Foreground, RelativeSource={RelativeSource TemplatedParent}}'/><Setter TargetName='Box' Property='BorderBrush' Value='{Binding Foreground, RelativeSource={RelativeSource TemplatedParent}}'/><Setter TargetName='Tick' Property='Visibility' Value='Visible'/></Trigger>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='Opacity' Value='0.65'/></Trigger>
        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Box' Property='BorderThickness' Value='2'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='7'/><Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='True'>
        <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>
        <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='#50717A90' CornerRadius='3' Margin='1,0' Width='5' HorizontalAlignment='Center'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
      </Track></Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
            app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(xaml));
        }
        public static TextBlock Text(string value, double size, string color)
        { return new TextBlock { Text = value, FontSize = size, Foreground = Brush(color), FontFamily = InterfaceFont, VerticalAlignment = VerticalAlignment.Center }; }
        public static Button Button(string text, string name, Action action)
        {
            Button button = new Button { Content = text, FontFamily = InterfaceFont, FontSize = 13, ToolTip = text == name ? null : name, MinHeight = 30 };
            AutomationProperties.SetName(button, name);
            button.Click += delegate { action(); }; return button;
        }
        public static Button IconButton(string kind, string name, string color, Action action)
        {
            Button button = Button("", name, action); button.Width = 26; button.Height = 26; button.MinHeight = 26; button.Padding = new Thickness(4);
            button.Content = Icon(kind, color); return button;
        }
        public static FrameworkElement Icon(string kind, string color)
        {
            string data;
            switch (kind)
            {
                case "lantern": data = "M 8,0.8 L 8,2 M 5.5,2 L 10.5,2 M 5.5,3.5 C 0.5,4 0.5,10 5.5,10.5 L 10.5,10.5 C 15.5,10 15.5,4 10.5,3.5 Z M 6.6,3.5 Q 4.5,7 6.6,10.5 M 9.4,3.5 Q 11.5,7 9.4,10.5 M 5.5,12 L 10.5,12 M 8,12 L 8,15"; break;
                case "projects": data = "M 2,3 L 6,3 L 8,5 L 14,5 L 14,13 L 2,13 Z M 2,7 L 14,7"; break;
                case "filter": data = "M 2,5 L 5,5 M 8,5 L 14,5 M 6.5,3.5 A 1.5,1.5 0 1 1 6.49,3.5 M 2,11 L 8,11 M 11,11 L 14,11 M 9.5,9.5 A 1.5,1.5 0 1 1 9.49,9.5"; break;
                case "stack": data = "M 1,5 L 8,1.5 L 15,5 L 8,8.5 Z M 1,8.5 L 8,12 L 15,8.5 M 1,12 L 8,15.5 L 15,12"; break;
                case "sync": data = "M 2,7 A 6,6 0 0 1 13.5,5.5 M 13.5,2 L 13.5,5.5 L 10,5.5 M 14,9 A 6,6 0 0 1 2.5,10.5 M 2.5,14 L 2.5,10.5 L 6,10.5"; break;
                case "repeat": data = "M 2,8 L 2,6 Q 2,4 4,4 L 13,4 M 10,1 L 13,4 L 10,7 M 14,8 L 14,10 Q 14,12 12,12 L 3,12 M 6,9 L 3,12 L 6,15"; break;
                case "down": data = "M 4,6 L 8,10 L 12,6"; break;
                case "right": data = "M 6,4 L 10,8 L 6,12"; break;
                case "help": data = "M 15,8 A 7,7 0 1 1 1,8 A 7,7 0 1 1 15,8 M 5.8,6 A 2.2,2.1 0 1 1 9,7.8 Q 8,8.3 8,9.4 M 8,11.8 L 8,12"; break;
                case "fill": data = "M 3,9 L 3,3 L 9,3 M 3,3 L 12.5,12.5"; break;
                case "check": data = "M 2.5,8 L 6,11.5 L 13.5,4"; break;
                case "plus": data = "M 8,2 L 8,14 M 2,8 L 14,8"; break;
                case "pin": data = "M 5,2 L 11,2 M 6,2 L 6,7 L 3.5,10 L 12.5,10 L 10,7 L 10,2 M 8,10 L 8,15"; break;
                case "hide": data = "M 3,8 L 13,8"; break;
                case "close": data = "M 4,4 L 12,12 M 12,4 L 4,12"; break;
                case "list": data = "M 1.5,3 L 4,3 L 4,5.5 L 1.5,5.5 Z M 7,4.2 L 14.5,4.2 M 1.5,10 L 4,10 L 4,12.5 L 1.5,12.5 Z M 7,11.2 L 14.5,11.2"; break;
                case "note": data = "M 3,1.5 L 10,1.5 L 14,5.5 L 14,14.5 L 3,14.5 Z M 10,1.5 L 10,5.5 L 14,5.5 M 6,9 L 11,9 M 6,12 L 10,12"; break;
                case "more": data = "M 2,8 L 2.3,8 M 7.8,8 L 8.1,8 M 13.5,8 L 13.8,8"; break;
                case "palette": data = "M 8,1.5 C 1,1.5 0,11 5,13.5 C 9,15.5 8,10.5 11,11 C 17,12 16,2 8,1.5 Z M 5,5 L 5.1,5 M 10,4.5 L 10.1,4.5 M 3.5,9 L 3.6,9"; break;
                case "trash": data = "M 2.5,4.5 L 13.5,4.5 M 6,2 L 10,2 M 4,4.5 L 5,14 L 11,14 L 12,4.5 M 7,7 L 7,11 M 9,7 L 9,11"; break;
                case "exit": data = "M 7,2 L 3,2 L 3,14 L 7,14 M 7,8 L 15,8 M 12,5 L 15,8 L 12,11"; break;
                case "show": data = "M 1,8 Q 8,-1 15,8 Q 8,17 1,8 Z M 10,8 A 2,2 0 1 1 6,8 A 2,2 0 1 1 10,8"; break;
                case "bold": data = "M 4,2 L 4,14 L 8.5,14 C 14,14 14,8 8.5,8 L 4,8 M 4,2 L 8,2 C 13,2 13,8 8,8"; break;
                case "italic": data = "M 7,2 L 13,2 M 3,14 L 9,14 M 10,2 L 6,14"; break;
                case "copy": data = "M 6,5 L 14,5 L 14,14 L 6,14 Z M 10,5 L 10,2 L 2,2 L 2,11 L 6,11"; break;
                case "paste": data = "M 5,3 L 3,3 L 3,14 L 13,14 L 13,3 M 5,1.5 L 11,1.5 L 11,4.5 L 5,4.5 Z M 6,8 L 10,8 M 6,11 L 10,11"; break;
                case "magic": data = "M 8,1 L 9.6,6.4 L 15,8 L 9.6,9.6 L 8,15 L 6.4,9.6 L 1,8 L 6.4,6.4 Z"; break;
                case "calendar": data = "M 2,4 L 14,4 L 14,14 L 2,14 Z M 5,1.5 L 5,6 M 11,1.5 L 11,6 M 2,8 L 14,8 M 5,10 L 6,10 M 9,10 L 10,10"; break;
                case "corner": data = "M 3,13 L 13,3 M 8,13 L 13,8 M 13,13 L 13.1,12.9"; break;
                case "tag": data = "M 2,2 L 8,2 L 14,8 L 8,14 L 2,8 Z M 5,4.5 A .6,.6 0 1 1 4.99,4.5"; break;
                case "drag": data = "M 3,6 L 13,6 M 3,10 L 13,10"; break;
                case "pencil": data = "M 2,14 L 3,10 L 11,2 Q 12,1 13,2 L 14,3 Q 15,4 14,5 L 6,13 Z M 9.5,3.5 L 12.5,6.5"; break;
                case "undo": data = "M 6,3 L 2,7 L 6,11 M 2,7 L 10,7 Q 14,7 14,11 L 14,13"; break;
                case "stages": data = "M 2,2 L 2,12 Q 2,13 3,13 L 6,13 M 2,7 L 6,7 M 5,2 L 14,2 M 9,7 L 14,7 M 9,13 L 14,13"; break;
                case "sparkles": data = "M 6.5,2 L 8,6.5 L 12.5,8 L 8,9.5 L 6.5,14 L 5,9.5 L 0.5,8 L 5,6.5 Z M 12.5,1 L 12.5,5 M 10.5,3 L 14.5,3"; break;
                default: data = "M 2,8 L 14,8"; break;
            }
            return new Viewbox { Width = 16, Height = 16, Child = new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Stroke = Brush(color), StrokeThickness = 1.45, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16, Stretch = Stretch.None } };
        }
        public static void DragHeader(Window window, FrameworkElement header)
        {
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                DependencyObject value = e.OriginalSource as DependencyObject;
                while (value != null)
                {
                    if (value is ButtonBase || value is TextBoxBase) return;
                    value = value is Visual ? VisualTreeHelper.GetParent(value) : LogicalTreeHelper.GetParent(value);
                }
                if (!e.Handled && e.LeftButton == MouseButtonState.Pressed) { try { window.DragMove(); } catch (InvalidOperationException) { } }
            };
        }
        public static TextBox Input(string name, string text, double size, string color)
        {
            TextBox box = new TextBox { Text = text, FontSize = size, Foreground = Brush(color), FontFamily = InterfaceFont };
            AutomationProperties.SetName(box, name); return box;
        }
    }

    public class SoftWindow : Window
    {
        protected Border Shell;
        protected Grid Layout;
        public SoftWindow() : this(false) { }
        protected SoftWindow(bool flush, bool menu = false)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            FontFamily = Ui.InterfaceFont; FontSize = 13; ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true; SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            if (Ui.AppImage != null) Icon = Ui.AppImage;
            Grid root = new Grid();
            var radius = new CornerRadius(menu ? Ui.MenuRadius : 10);
            Shell = new Border { Margin = new Thickness(flush ? 0 : 13), CornerRadius = radius, Background = Ui.Brush("#FCFCFB"), BorderBrush = Ui.Brush("#28263146"), BorderThickness = new Thickness(1) };
            // Keep the live text layer out of the bitmap generated by the shadow effect.
            if (!flush)
            {
                Border shadow = new Border { Margin = new Thickness(14), CornerRadius = radius, Background = Ui.Brush("#F0F0F0"), Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = menu ? 12 : 22, Opacity = 0.16, ShadowDepth = menu ? 2 : 4 }, IsHitTestVisible = false };
                root.Children.Add(shadow);
            }
            Layout = new Grid(); Shell.Child = Layout; root.Children.Add(Shell); Content = root;
        }
        protected Grid MakeHeader(string title, Action close)
        {
            Grid header = new Grid { Height = 44, Margin = new Thickness(16, 0, 11, 0), Background = Brushes.Transparent };
            header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock text = Ui.Text(title, 14, "#202020"); text.FontWeight = FontWeights.SemiBold; header.Children.Add(text);
            Button button = Ui.IconButton("close", "关闭", "#686967", close); Grid.SetColumn(button, 1); header.Children.Add(button);
            Ui.DragHeader(this, header); return header;
        }
        public void PositionNear(Window owner)
        {
            Rect work = SystemParameters.WorkArea;
            Left = Math.Max(work.Left, Math.Min(work.Right - Width, owner.Left + owner.Width - 16));
            Top = Math.Max(work.Top, Math.Min(work.Bottom - Height, owner.Top + 18));
        }
    }
}
