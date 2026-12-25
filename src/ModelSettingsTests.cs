using System;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    internal static class ModelSettingsTests
    {
        static T Find<T>(DependencyObject node, string name) where T : FrameworkElement
        {
            T current = node as T;
            if (current != null && AutomationProperties.GetName(current) == name) return current;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                T child = Find<T>(VisualTreeHelper.GetChild(node, i), name);
                if (child != null) return child;
            }
            return null;
        }

        static void Click(ModelSettings panel, string label)
        {
            var button = Find<Button>(panel, label);
            if (button == null || !button.IsEnabled) throw new InvalidOperationException("按钮不可用 " + label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void AwaitResult(ModelSettings panel)
        {
            if (Find<Button>(panel, "取消测试") == null) return;
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow.AddSeconds(3);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += delegate
            {
                if (Find<Button>(panel, "取消测试") == null || DateTime.UtcNow >= deadline) frame.Continue = false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
        }

        public static void Run(string root, Action<bool, string> check)
        {
            // Self-test runs before Application.Run, without the UI context that
            // normally dispatches the async button's continuation on the STA.
            var previous = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try { Exercise(root, check); }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(previous); }
        }

        static void Exercise(string root, Action<bool, string> check)
        {
            string directory = Path.Combine(root, "model-ui-" + Guid.NewGuid().ToString("N"));
            var offline = new ModelClientTests.Offline { Reply = ModelClientTests.TestReply };
            using (var http = new HttpClient(offline))
            {
                var client = new ModelClient(directory, http);
                int saved = 0;
                bool savedAutomatic = true;
                ModelSettings panel = null;
                panel = new ModelSettings(client, Palette.Get("slate"), delegate { saved++; savedAutomatic = panel.Automatic; }, delegate { });
                Action layout = delegate
                {
                    panel.Measure(new Size(308, Double.PositiveInfinity));
                    panel.Arrange(new Rect(0, 0, 308, panel.DesiredSize.Height));
                    panel.UpdateLayout();
                };
                layout();
                var test = Find<Button>(panel, "测试连接");
                var key = Find<PasswordBox>(panel, "API Key");
                var provider = Find<ComboBox>(panel, "服务商");
                var model = Find<TextBox>(panel, "模型名称");
                var status = Find<TextBlock>(panel, "连接状态");
                var automatic = Find<CheckBox>(panel, "添加任务后自动识别");
                var caption = automatic == null ? null : automatic.Content as TextBlock;
                check(panel.Automatic && caption != null && caption.ActualWidth > 0 && automatic.IsHitTestVisible &&
                    caption.Text == "添加任务后自动识别", "自动识别默认勾选，文字与勾选框共用可点击区域");
                automatic.IsChecked = false;
                layout();
                check(!panel.Automatic && offline.Count == 0 && saved == 0 && !Directory.Exists(directory) &&
                    panel.DesiredSize.Height <= 282, "切换到手动识别不保存、不发请求，说明仍适配小窗口");
                check(!test.IsEnabled && model.Text == "deepseek-flash" && offline.Count == 0 && panel.DesiredSize.Height <= 282,
                    "未输入密钥时禁用测试，默认模型和按钮适配小窗口");
                key.Password = ModelClientTests.DraftKey;
                check(test.IsEnabled && offline.Count == 0 && !client.Configured, "粘贴密钥即可测试，不会自动保存或请求");
                Click(panel, "测试连接"); AwaitResult(panel); layout();
                check(offline.Count == 1 && offline.UsedDraftKey && status.Text.Contains("成功") &&
                    !Directory.Exists(directory) && saved == 0 && test.IsEnabled, "单击即验证固定示例，成功后不写盘");
                provider.SelectedIndex = 1;
                check(!test.IsEnabled && key.Password.Length == 0 && model.Text == "qwen-plus",
                    "切换服务商清空临时密钥并停用测试");
                key.Password = ModelClientTests.DraftKey;
                offline.Status = 401;
                Click(panel, "测试连接"); AwaitResult(panel); layout();
                check(offline.Count == 2 && status.Text.Contains("验证") && !Directory.Exists(directory) &&
                    !status.Text.Contains(ModelClientTests.DraftKey) && test.IsEnabled && panel.DesiredSize.Height <= 282,
                    "验证失败有具体提示，密钥不显示、不保存");
                offline.Status = 200; offline.Wait = true;
                Click(panel, "测试连接");
                Click(panel, "取消测试"); AwaitResult(panel);
                check(status.Text.Contains("取消") && test.IsEnabled && !client.Configured && !Directory.Exists(directory),
                    "取消正在进行的测试后可继续编辑");
                offline.Wait = false;
                Click(panel, "保存");
                check(saved == 1 && !savedAutomatic && client.HasKey(1) && key.Password.Length == 0 && test.IsEnabled &&
                    offline.Count == 3, "保存是独立动作，不会重复测试");
                model.Text = "qwen-plus-latest";
                check(test.IsEnabled, "已有密钥时编辑同服务商模型可直接测试");
                provider.SelectedIndex = 0;
                check(!test.IsEnabled, "切换到其他服务商时不借用已保存的密钥");
                var reopened = new ModelSettings(client, Palette.Get("dark"), delegate { }, delegate { }, savedAutomatic);
                var restored = Find<CheckBox>(reopened, "添加任务后自动识别");
                check(!reopened.Automatic && restored != null && restored.IsChecked == false,
                    "重新打开设置时沿用手动识别选择");
                restored.IsChecked = true;
                check(reopened.Automatic && offline.Count == 3, "恢复自动识别不会立即发送已有任务");
                client.Clear();
            }
        }
    }
}
