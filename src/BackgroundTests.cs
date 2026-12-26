using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;

namespace LightNote
{
    internal static class BackgroundTests
    {
        static readonly DateTime Day = new DateTime(2026, 1, 12);
        const string When = "下季度首个工作日";
        const string Due = "2026-04-01";

        sealed class Call
        {
            internal string Text;
            internal CancellationToken Token;
            internal readonly TaskCompletionSource<HttpResponseMessage> Response = new TaskCompletionSource<HttpResponseMessage>();

            internal void SuggestProject(string name, string body)
            {
                string value = "{\"title\":\"" + body + "\",\"dateLabel\":null,\"metric\":null,\"dueOn\":null," +
                    "\"tentative\":false,\"timeText\":null,\"timeKind\":\"none\",\"command\":{\"action\":\"add\"," +
                    "\"projectName\":\"" + name + "\",\"target\":null,\"value\":\"" + body + "\",\"createProject\":true}}";
                string json = "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"" +
                    value.Replace("\"", "\\\"") + "\"}}]}";
                Response.SetResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            // All fields are fixed test strings. Deliver even after cancellation to
            // simulate a provider that returned while the user was editing.
            internal void Reply(string metric, string time = null, string due = null)
            {
                string title = time == null ? Text : Text.Replace(time, "");
                string value = "{\"title\":\"" + title + "\",\"dateLabel\":null,\"metric\":\"" + metric +
                    "\",\"dueOn\":" + (due == null ? "null" : "\"" + due + "\"") +
                    ",\"tentative\":false,\"timeText\":" + (time == null ? "null" : "\"" + time + "\"") +
                    ",\"timeKind\":\"" + (time == null ? "none" : "relative") + "\"}";
                string json = "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"" +
                    value.Replace("\"", "\\\"") + "\"}}]}";
                Response.SetResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }
        }

        // No network transport. Identify requests by their exact user text, never
        // by the order that the dispatcher or the HTTP client schedules them.
        sealed class Offline : HttpMessageHandler
        {
            readonly List<Call> calls = new List<Call>();
            internal int Count { get { lock (calls) return calls.Count; } }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                byte[] body = await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                var doc = new XmlDocument { XmlResolver = null };
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(body, new XmlDictionaryReaderQuotas()))
                    doc.Load(reader);
                var messages = doc.DocumentElement["messages"];
                var call = new Call { Text = messages.LastChild["content"].InnerText, Token = token };
                lock (calls) calls.Add(call);
                return await call.Response.Task.ConfigureAwait(false);
            }
            internal Call Request(string text)
            {
                Wait(delegate { lock (calls) return calls.Any(c => c.Text == text); }, text);
                lock (calls) return calls.Single(c => c.Text == text);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    lock (calls) foreach (var c in calls) c.Response.TrySetCanceled();
                base.Dispose(disposing);
            }
        }

        static void Wait(Func<bool> ready, string label)
        {
            if (ready()) return;
            var elapsed = Stopwatch.StartNew();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(8) };
            var frame = new DispatcherFrame();
            timer.Tick += delegate { if (ready() || elapsed.Elapsed.TotalSeconds >= 4) frame.Continue = false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            if (!ready()) throw new TimeoutException("后台识别测试超时 " + label);
        }

        static void Drain()
        {
            bool idle = false;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { idle = true; }));
            Wait(() => idle, "等待已提交的操作");
        }

        static T Find<T>(DependencyObject node, string label) where T : FrameworkElement
        {
            var element = node as T;
            if (element != null && AutomationProperties.GetName(element) == label) return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = Find<T>(VisualTreeHelper.GetChild(node, i), label);
                if (child != null) return child;
            }
            return null;
        }

        public static void Run(string root, Action<bool, string> check)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try
            {
                string dir = Path.Combine(root, "background-" + Guid.NewGuid().ToString("N"));
                var file = new Persistence(dir);
                var store = new NoteStore { Projects = Project.Samples() };
                var note = new Note { View = "tasks" };
                store.Notes.Add(note); store.Normalize(); file.Save(store);
                var offline = new Offline();
                using (var http = new HttpClient(offline))
                using (var controller = new Controller(Application.Current, store, file, null, false, Day, new ModelClient(dir, http)))
                {
                    var window = controller.GetWindow(note);
                    try { Exercise(window, controller, file, offline, check); }
                    finally
                    {
                        controller.Exiting = true;
                        window.Close();
                        controller.Models.Clear();
                    }
                }
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        static void Exercise(NoteWindow window, Controller controller, Persistence file, Offline offline, Action<bool, string> check)
        {
            var store = controller.Store;
            var note = window.Note;
            var content = (FrameworkElement)window.Content;
            Action layout = delegate
            {
                content.Measure(new Size(442, 560)); content.Arrange(new Rect(0, 0, 442, 560)); content.UpdateLayout();
            };
            Action<string> click = delegate(string label)
            {
                layout();
                var button = Find<Button>(content, label);
                if (button == null || !button.IsEnabled || button.Visibility != Visibility.Visible)
                    throw new InvalidOperationException("按钮不可用 " + label);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
            };
            Func<TextBox> input = () => Find<TextBox>(content, "新增任务 1");
            Func<string, PlannerTask> add = delegate(string text)
            {
                input().Text = text; click("添加任务 1");
                return store.PlannerTasks.Last();
            };
            Action configure = delegate
            {
                controller.Models.Save(0, "deepseek-flash", ModelClientTests.DraftKey);
                controller.ModelsChanged();
            };
            Action<PlannerTask> finish = task => Wait(() => controller.RecognitionStatus(task) != "正在识别", task.Text);
            window.ShowTasks(Day); layout();

            var local = add("明天检查设备"); Drain();
            check(local.DueOn == "2026-01-13" && offline.Count == 0 && controller.RecognitionStatus(local) == null,
                "未配置时只按本地规则添加，任务不进入识别队列");
            configure();
            store.ManualRecognitionOnly = true; controller.ModelsChanged();
            var manual = add("明天记录温度"); Drain();
            check(manual.DueOn == "2026-01-13" && offline.Count == 0 && file.Load().ManualRecognitionOnly,
                "手动模式照常保存任务和本地日期，重开仍关闭自动识别");
            store.ManualRecognitionOnly = false; controller.ModelsChanged();
            click("设置重复 1"); click(WorkDates.RuleLabel("daily"));
            var routine = add("整理笔记");
            input().Text = "明天提交周报"; click("保留原文 1"); click("添加任务 1"); Drain();
            var ignored = store.PlannerTasks.Last();
            check(routine.Repeat == "daily" && ignored.Text == "明天提交周报" && ignored.DueOn == null && offline.Count == 0,
                "重复任务和主动保留原文的任务不向模型发送");

            string firstProject = store.Projects[0].Id, nextProject = store.Projects[1].Id;
            window.FilterProjects(firstProject);
            const string original = When + "交付甲等样品";
            var first = add(original);
            var disk = file.Load();
            var saved = disk.PlannerTasks.Single(t => t.Id == first.Id);
            check(saved.Text == original && saved.ProjectId == firstProject && saved.DueOn == null &&
                disk.Notes.Single().Drafts.Single().Text == "" && input().Text == "" &&
                controller.RecognitionStatus(first) == "正在识别" && offline.Count == 0,
                "单条添加立即写盘并清空输入框，后台请求在保存后开始");
            window.FilterProjects(nextProject);
            const string draft = "下一条仍在编辑";
            input().Text = draft;
            offline.Request(original).Reply("甲等", When, Due); finish(first);
            disk = file.Load();
            saved = disk.PlannerTasks.Single(t => t.Id == first.Id);
            check(first.Text == "交付甲等样品" && saved.Text == first.Text && saved.OriginalText == original &&
                saved.Metric == "甲等" && saved.DueOn == Due && saved.ProjectId == firstProject && saved.NoteId == note.Id &&
                input().Text == draft && disk.Notes.Single().Drafts.Single().Text == draft &&
                note.Drafts.Single().ProjectId == nextProject && controller.RecognitionStatus(first) == null,
                "切换项目后结果回写原任务和原项目，保留新草稿的内容和分类");
            input().Clear();

            int before = offline.Count;
            const string preview = "校对乙等方案";
            input().Text = preview; click("AI 识别 1");
            offline.Request(preview).Reply("乙等");
            Wait(() => (string)Find<Button>(content, "AI 识别 1").Content == "AI ✓", "手动预览");
            click("添加任务 1"); Drain();
            var reviewed = store.PlannerTasks.Last();
            check(offline.Count == before + 1 && reviewed.Metric == "乙等" && controller.RecognitionStatus(reviewed) == null,
                "已完成的手动预览直接用于添加，只发送一次");
            const string pending = "准备丙等材料";
            input().Text = pending; click("AI 识别 1");
            var early = offline.Request(pending);
            click("添加任务 1"); Drain();
            var transferred = store.PlannerTasks.Last();
            bool reused = !early.Token.IsCancellationRequested && controller.RecognitionStatus(transferred) == "正在识别";
            early.Reply("丙等"); finish(transferred);
            check(reused && offline.Count == before + 2 && transferred.Metric == "丙等" && input().Text == "",
                "预览返回前添加，沿用原请求，结果只回填已提交的任务");

            const string failure = "明天核实合同";
            var failed = add(failure);
            offline.Request(failure).Response.SetResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            finish(failed);
            saved = file.Load().PlannerTasks.Single(t => t.Id == failed.Id);
            check(saved.Text == "核实合同" && saved.OriginalText == failure && saved.DueOn == "2026-01-13" &&
                controller.RecognitionStatus(failed) == "识别失败，已保留本地结果", "识别失败仍可看到本地结果和已保存的截止日");
            const string unclear = "上季度末核验乙等材料";
            var uncertain = add(unclear);
            offline.Request(unclear).Reply("乙等", "上季度末", "2025-12-31"); finish(uncertain);
            check(controller.RecognitionStatus(uncertain) == "请确认日期" && uncertain.DueOn == null && uncertain.Text == unclear,
                "模型建议不确定的过去日期时保留原句并提示确认");

            // Hold each original request open until the edit has taken effect.
            var edits = new Dictionary<string, Action<PlannerTask>> {
                { "改名", t => controller.Tasks.Rename(t, "已改名") },
                { "改期", t => controller.Tasks.SetDeadline(t, Day.AddDays(3)) },
                { "完成", t => controller.Tasks.Complete(t, true, Day) },
                { "删除", t => controller.Tasks.Remove(t) },
                { "清除配置", t => { controller.Models.Clear(); controller.ModelsChanged(); } }
            };
            var stale = new Dictionary<string, PlannerTask>();
            foreach (string key in new[] { "改名", "改期", "完成", "删除", "清除配置" })
            {
                string text = When + "检查甲等材料" + key;
                var task = stale[key] = add(text);
                var request = offline.Request(text);
                edits[key](task);
                check(request.Token.IsCancellationRequested && controller.RecognitionStatus(task) == null,
                    key + "立即取消对应的后台识别");
                request.Reply("甲等", When, Due);
            }
            configure();

            // Acquiring both slots also ensures that all cancelled requests above
            // have exited their finally blocks before checking the persisted edits.
            before = offline.Count;
            const string a = "核对优等方案", b = "复查良等材料";
            input().RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, a + "\n" + b),
                false, DataFormats.UnicodeText));
            click("添加全部草稿任务");
            var left = store.PlannerTasks.Single(t => t.Text == a);
            var right = store.PlannerTasks.Single(t => t.Text == b);
            var leftCall = offline.Request(a);
            var rightCall = offline.Request(b);
            rightCall.Reply("良等"); finish(right);
            bool reversed = right.Metric == "良等" && left.Metric == null && controller.RecognitionStatus(left) == "正在识别";
            leftCall.Reply("优等"); finish(left); Drain();
            var persisted = file.Load().PlannerTasks;
            check(reversed && offline.Count == before + 2 && persisted.Single(t => t.Id == left.Id).Metric == "优等" &&
                persisted.Single(t => t.Id == right.Id).Metric == "良等" && left.ProjectId == nextProject && right.ProjectId == nextProject,
                "批量添加按条请求，第二条先返回也不会串任务、串项目或重复发送");
            check(stale.Values.All(t => t.Metric == null && controller.RecognitionStatus(t) == null) &&
                persisted.Single(t => t.Id == stale["改名"].Id).Text == "已改名" &&
                persisted.Single(t => t.Id == stale["改期"].Id).DueOn == "2026-01-15" &&
                persisted.Single(t => t.Id == stale["完成"].Id).Done &&
                persisted.All(t => t.Id != stale["删除"].Id) &&
                persisted.Single(t => t.Id == stale["清除配置"].Id).DueOn == null,
                "迟到的结果不覆盖改名、改期和完成状态，不恢复已删任务，清除配置后不回写");

            int oldCount = store.PlannerTasks.Count;
            const string natural = "另开一个名叫春展的项目，明天核对两份清单";
            click("设置项目 1"); click("未分类");
            input().Text = natural; click("添加任务 1");
            var intent = offline.Request(natural);
            click("添加任务 1");
            intent.SuggestProject("春展", "明天核对两份清单");
            Wait(() => (string)Find<Button>(content, "AI 识别 1").Content == "AI ✓", "操作预览");
            check(store.PlannerTasks.Count == oldCount && !store.Projects.Any(p => p.Name == "春展") &&
                input().Text == natural, "AI 操作识别期间重复回车不提交裸指令，候选不提前写入项目");
            click("添加任务 1"); Drain();
            var created = store.PlannerTasks.Last();
            check(created.ProjectId == store.Projects.Single(p => p.Name == "春展").Id &&
                created.Text == "核对两份清单" && created.OriginalText == natural && created.DueOn == "2026-01-13" &&
                store.PlannerTasks.Count == oldCount + 1 && controller.RecognitionStatus(created) == null,
                "手选未分类后确认 AI 候选，正确新建项目、任务并按原文计算日期，不重复调用");
            const string redirected = "另开一个名为平面的项目，明天交样稿";
            input().Text = redirected; click("添加任务 1");
            offline.Request(redirected).SuggestProject("平面", "明天交样稿");
            Wait(() => (string)Find<Button>(content, "AI 识别 1").Content == "AI ✓", "AI 项目改选预览");
            click("设置项目 1"); click("未分类"); click("添加任务 1"); Drain();
            var changed = store.PlannerTasks.Last();
            check(changed.ProjectId == null && changed.Text == "交样稿" && changed.DueOn == "2026-01-13" &&
                changed.OriginalText == redirected && !store.Projects.Any(p => p.Name == "平面"),
                "AI 候选出现后手选未分类，保留日期、正文和来源，不创建多余项目");
            const string later = "另开一个名为夏展的项目，校验两台设备";
            input().Text = later; click("添加任务 1");
            var delayed = offline.Request(later);
            input().Text = "替换了输入内容";
            delayed.SuggestProject("夏展", "校验两台设备"); Drain();
            check(delayed.Token.IsCancellationRequested && input().Text == "替换了输入内容" &&
                !store.Projects.Any(p => p.Name == "夏展"), "更改原句会取消 AI 指令，迟到的结果不创建项目");

            const string direct = "新建一个制作项目，下季度首个工作日交付一等样品";
            var directTask = add(direct);
            var route = store.Projects.Single(p => p.Name == "制作");
            var extraction = offline.Request(When + "交付一等样品");
            extraction.Reply("一等", When, Due); finish(directTask);
            check(directTask.ProjectId == route.Id && directTask.Text == "交付一等样品" && directTask.DueOn == Due &&
                directTask.OriginalText == direct && file.Load().PlannerTasks.Last().OriginalText == direct,
                "明确的建项目指令先落盘，只发任务正文补充日期，完整来源仍可读");
        }
    }
}
