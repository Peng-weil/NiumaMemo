using System;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    internal sealed class ModelSettings : Grid
    {
        readonly ModelClient client;
        readonly Palette palette;
        readonly Action saved;
        readonly ComboBox provider;
        readonly TextBox model;
        readonly PasswordBox secret;
        readonly CheckBox autoRecognition;
        internal bool Automatic { get { return autoRecognition.IsChecked == true; } }
        readonly TextBlock hint, status;
        readonly StackPanel fields;
        readonly Grid footer;
        readonly Button clear, test, save;
        CancellationTokenSource testing;
        bool enteredKey;
        string Danger { get { return palette.Key == "dark" ? "#FFAEA6" : "#AF403F"; } }

        public ModelSettings(ModelClient client, Palette palette, Action saved, Action close, bool automatic = true)
        {
            this.client = client; this.palette = palette; this.saved = saved;
            MaxWidth = 310; MaxHeight = 342;
            var page = new StackPanel { Margin = new Thickness(13, 7, 13, 9) };
            Children.Add(page);
            var head = new Grid { Margin = new Thickness(0, 0, -5, 3) };
            TextBlock title = Ui.Text("智能识别", 14, palette.Ink);
            title.FontWeight = FontWeights.SemiBold; head.Children.Add(title);
            Button dismiss = Ui.IconButton("close", "关闭智能识别设置", palette.Muted, delegate { Stop(); close(); });
            dismiss.HorizontalAlignment = HorizontalAlignment.Right; head.Children.Add(dismiss); page.Children.Add(head);
            TextBlock privacy = Ui.Text("输入时本地识别，点输入框里的 AI 可手动预览。", 11.5, palette.Ink);
            privacy.TextWrapping = TextWrapping.Wrap; privacy.LineHeight = 16;
            privacy.Margin = new Thickness(0, 0, 0, 6); page.Children.Add(privacy);

            fields = new StackPanel(); page.Children.Add(fields);
            provider = new ComboBox {
                ItemsSource = ModelClient.Providers, FontFamily = Ui.InterfaceFont, FontSize = 12.5,
                Background = Ui.Brush(palette.Paper), Foreground = Ui.Brush(palette.Ink),
                BorderBrush = Ui.Brush(palette.Line), MaxDropDownHeight = 160,
                Template = (ControlTemplate)XamlReader.Parse(ProviderTemplate)
            };
            AutomationProperties.SetName(provider, "服务商");
            Field("服务商", provider);
            model = Ui.Input("模型名称", "", 12.5, palette.Ink);
            Field("模型", model);
            secret = new PasswordBox {
                FontSize = 13, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                Background = Brushes.Transparent, Foreground = Ui.Brush(palette.Ink),
                CaretBrush = Ui.Brush(palette.Ink), VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(secret, "API Key");
            hint = Ui.Text("", 11.5, palette.Muted); hint.IsHitTestVisible = false;
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            Field("API Key", secret, hint);
            const string option = "自动识别任务和指令";
            autoRecognition = new CheckBox {
                IsChecked = automatic, Height = 22, Cursor = Cursors.Hand, Margin = new Thickness(0, -2, 0, 2),
                Foreground = Ui.Brush(palette.Accent), Background = Ui.Brush(palette.Paper),
                BorderBrush = Ui.Brush(palette.Muted), Content = Ui.Text(option, 12, palette.Ink),
                Template = (ControlTemplate)XamlReader.Parse(AutomaticTemplate)
            };
            AutomationProperties.SetName(autoRecognition, option);
            fields.Children.Add(autoRecognition);
            var notice = Ui.Text("", 11.5, palette.Muted);
            notice.TextWrapping = TextWrapping.Wrap; notice.LineHeight = 16;
            Action describe = delegate {
                notice.Text = (Automatic ? "提交时可发送本条任务或指令和日期。" : "仅点 AI 时发送本条和日期。") +
                    "识别和测试可能计费。\n测试只发「" + ModelClient.TestText + "」和 " +
                    ModelClient.TestDay.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "。";
            };
            describe();
            autoRecognition.Checked += delegate { describe(); };
            autoRecognition.Unchecked += delegate { describe(); };
            page.Children.Add(notice);
            status = Ui.Text("", 11.5, palette.Muted); status.LineHeight = 16;
            AutomationProperties.SetName(status, "连接状态");
            status.TextWrapping = TextWrapping.Wrap; status.Margin = new Thickness(0, 4, 0, 6);
            page.Children.Add(status);
            footer = new Grid(); page.Children.Add(footer);
            clear = ActionButton("清除配置", ConfirmClear, false);
            clear.HorizontalAlignment = HorizontalAlignment.Left;
            clear.Foreground = Ui.Brush(Danger); clear.Padding = new Thickness(3, 3, 3, 3);
            test = ActionButton("测试连接", TestConnection, false);
            test.BorderBrush = Ui.Brush(palette.Line);
            ToolTipService.SetShowOnDisabled(test, true);
            save = ActionButton("保存", Save, true);
            provider.SelectionChanged += delegate { SelectProvider(); };
            model.TextChanged += delegate { Refresh(); };
            secret.PasswordChanged += delegate {
                // Do not read an unmasked string just to enable the test button.
                using (var value = secret.SecurePassword) enteredKey = value.Length > 0;
                hint.Visibility = enteredKey ? Visibility.Collapsed : Visibility.Visible;
                Refresh();
            };
            secret.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter && !e.IsRepeat && CanTest()) { e.Handled = true; test.Focus(); }
            };
            provider.SelectedIndex = client.Provider >= 0 && client.Provider < ModelClient.Providers.Length ? client.Provider : 0;
            MainActions();
            Loaded += delegate { FocusLater(provider); };
            Unloaded += delegate { Stop(); };
        }

        void Field(string label, Control input, TextBlock placeholder = null)
        {
            var row = new Grid { Height = 28, Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(57) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Ui.Text(label, 12, palette.Ink));
            Grid content = new Grid(); content.Children.Add(input);
            if (placeholder != null) content.Children.Add(placeholder);
            Border border = new Border {
                CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                BorderBrush = Ui.Brush(palette.Line), Background = Ui.Brush(palette.Key == "slate" ? "#FFFFFF" : palette.Paper),
                Padding = input is ComboBox ? new Thickness(0) : new Thickness(8, 0, 8, 0), Child = content
            };
            input.GotKeyboardFocus += delegate { border.BorderBrush = Ui.Brush(palette.Accent); };
            input.LostKeyboardFocus += delegate { border.BorderBrush = Ui.Brush(palette.Line); };
            Grid.SetColumn(border, 1); row.Children.Add(border); fields.Children.Add(row);
        }

        Button ActionButton(string text, Action action, bool primary)
        {
            Button button = Ui.Button(text, text, action);
            button.MinHeight = 28; button.FontSize = 12;
            button.Padding = new Thickness(primary ? 14 : 9, 3, primary ? 14 : 9, 3);
            button.Foreground = Ui.Brush(primary ? palette.Paper : palette.Ink);
            if (primary) { button.Background = Ui.Brush(palette.Accent); button.Margin = new Thickness(5, 0, 0, 0); }
            return button;
        }

        void FocusLater(Control element)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                if (element.IsVisible && element.IsEnabled) element.Focus();
            }));
        }

        void SelectProvider()
        {
            // A pasted key, even when masked, must never follow a switch to another provider.
            secret.Clear();
            int index = provider.SelectedIndex;
            if (index < 0) return;
            model.IsUndoEnabled = false;
            model.Text = index == client.Provider && client.Configured ? client.Model : ModelClient.DefaultModels[index];
            model.IsUndoEnabled = true;
            hint.Text = client.HasKey(index) ? "留空沿用已保存的密钥" : "粘贴该服务商的密钥";
            Refresh();
        }

        bool CanTest()
        {
            int index = provider.SelectedIndex;
            return index >= 0 && !String.IsNullOrWhiteSpace(model.Text) && (enteredKey || client.HasKey(index));
        }

        void Refresh()
        {
            test.IsEnabled = CanTest();
            test.ToolTip = test.IsEnabled ? "用当前输入测试，不保存设置" : "请填写模型名称和 API Key";
            clear.Visibility = client.Configured ? Visibility.Visible : Visibility.Collapsed;
            Message(client.Configured && provider.SelectedIndex != client.Provider
                ? "保存将替换原服务商的本机密钥。" : "点「保存」后生效，密钥在本机加密。", false);
        }

        void Message(string value, bool error)
        {
            status.Foreground = Ui.Brush(error ? Danger : palette.Muted); status.Text = value;
        }

        void RightButtons(params Button[] buttons)
        {
            footer.Children.Clear();
            // Reuse the original action buttons when returning from a confirmation.
            var group = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (Button b in buttons)
            {
                var previous = b.Parent as Panel;
                if (previous != null) previous.Children.Remove(b);
                group.Children.Add(b);
            }
            footer.Children.Add(group);
        }

        void MainActions()
        {
            fields.IsEnabled = true; fields.Opacity = 1;
            RightButtons(test, save); footer.Children.Add(clear);
            Refresh();
        }

        void Save()
        {
            if (!fields.IsEnabled) return;
            int index = provider.SelectedIndex;
            if (index < 0) { Message("请选择服务商。", true); provider.Focus(); return; }
            if (String.IsNullOrWhiteSpace(model.Text)) { Message("请填写模型名称。", true); model.Focus(); return; }
            if (!enteredKey && !client.HasKey(index)) { Message("请填写该服务商的 API Key。", true); secret.Focus(); return; }
            try
            {
                string key = enteredKey ? secret.Password.Trim() : "";
                if (enteredKey && key.Length == 0) { Message("密钥不能为空。", true); secret.Focus(); return; }
                client.Save(index, model.Text.Trim(), key);
            }
            catch (ArgumentException error) { Message(error.Message, true); return; }
            catch (Exception) { Message("未能保存，请检查本机存储权限。", true); return; }
            secret.Clear(); saved();
        }

        void ConfirmClear()
        {
            fields.IsEnabled = false; fields.Opacity = 0.7;
            Message("清除本机密钥和模型设置？任务和笔记会保留。", true);
            var cancel = ActionButton("取消", delegate { MainActions(); FocusLater(clear); }, false);
            var confirm = ActionButton("确认清除", ClearConfiguration, true);
            confirm.Background = Ui.Brush(Danger);
            RightButtons(cancel, confirm); FocusLater(cancel);
        }

        void ClearConfiguration()
        {
            try { client.Clear(); }
            catch (Exception) { MainActions(); Message("未能清除，请检查本机存储权限。", true); return; }
            secret.Clear(); saved();
        }

        async void TestConnection()
        {
            if (testing != null || !fields.IsEnabled) return;
            if (!CanTest()) { Refresh(); Message("请填写模型名称和 API Key。", true); return; }
            if (enteredKey && String.IsNullOrWhiteSpace(secret.Password))
            { Message("密钥不能为空。", true); secret.Focus(); return; }
            // Leave timeouts to HttpClient so user cancellation remains distinguishable.
            var request = new CancellationTokenSource();
            testing = request;
            fields.IsEnabled = false; fields.Opacity = 0.7;
            var cancel = ActionButton("取消测试", delegate { if (testing == request) request.Cancel(); }, false);
            RightButtons(cancel); FocusLater(cancel); Message("正在连接并验证任务日期…", false);
            string result; bool success = false, cancelled = false;
            try
            {
                await client.TestAsync(provider.SelectedIndex, model.Text, enteredKey ? secret.Password : "", request.Token);
                request.Token.ThrowIfCancellationRequested();
                success = true;
                result = enteredKey || client.Model != model.Text.Trim()
                    ? "连接成功，识别为 1 月 13 日。请保存生效。"
                    : "连接成功，已识别「提交周报」为 1 月 13 日。";
            }
            catch (OperationCanceledException) { result = "已取消测试，设置未变。"; cancelled = true; }
            catch (ArgumentException error) { result = error.Message; }
            catch (InvalidOperationException error) { result = error.Message; }
            catch (Exception) { result = "测试失败，请稍后再试。"; }
            finally { request.Dispose(); }
            if (testing != request) return;
            testing = null; MainActions(); Message(result, !success && !cancelled);
            if (success) status.Foreground = Ui.Brush(palette.Accent);
            FocusLater(success ? save : test);
        }

        void Stop()
        {
            CancellationTokenSource request = testing; testing = null;
            if (request != null) request.Cancel();
            secret.Clear();
        }

        // The task-list template intentionally omits content. Here the caption and
        // box belong to a single keyboard-accessible toggle with a full-row hit area.
        const string AutomaticTemplate = @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
            xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>
          <Grid Background='Transparent'>
            <Border x:Name='Box' HorizontalAlignment='Left' Width='15' Height='15' CornerRadius='3'
                BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1'/>
            <Path x:Name='Tick' HorizontalAlignment='Left' VerticalAlignment='Center' Width='15' Height='15'
                Data='M 3.5,7.5 L 6.5,10.5 L 11.5,4.8' Stroke='{TemplateBinding Background}'
                StrokeThickness='1.8' StrokeStartLineCap='Round' StrokeEndLineCap='Round' Visibility='Collapsed'/>
            <ContentPresenter HorizontalAlignment='Left' VerticalAlignment='Center' Margin='22,0,0,0'/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='Box' Property='Background' Value='{Binding Foreground, RelativeSource={RelativeSource TemplatedParent}}'/>
              <Setter TargetName='Box' Property='BorderBrush' Value='{Binding Foreground, RelativeSource={RelativeSource TemplatedParent}}'/>
              <Setter TargetName='Tick' Property='Visibility' Value='Visible'/>
            </Trigger>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='Opacity' Value='0.8'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Box' Property='BorderThickness' Value='2'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>";

        const string ProviderTemplate = @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
            xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
          <Grid>
            <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
              <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'/></ControlTemplate></ToggleButton.Template>
            </ToggleButton>
            <TextBlock IsHitTestVisible='False' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' Margin='8,0,23,0'
                Text='{Binding SelectedItem, RelativeSource={RelativeSource TemplatedParent}}'/>
            <Path IsHitTestVisible='False' Data='M0,0 L4,4 8,0' StrokeThickness='1.3' Stroke='{TemplateBinding Foreground}'
                HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,9,0'/>
            <Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False'>
              <Border Background='{TemplateBinding Background}' CornerRadius='4' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' Padding='3'
                MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>
                <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' CanContentScroll='True'>
                  <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
        </ControlTemplate>";
    }
}
