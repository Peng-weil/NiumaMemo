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
            Action<string> enter = delegate(string text) { input().Text = text; click("添加任务 1"); };
            Action repeat = delegate
            {
                // A disabled button and an in-flight guard are equally safe.
                if (Find<Button>(content, "添加任务 1").IsEnabled) click("添加任务 1");
            };
            Func<TextBox> review = delegate
            {
                Wait(delegate { layout(); return Find<TextBox>(content, "确认任务标题") != null; }, "打开确认任务");
                return Find<TextBox>(content, "确认任务标题");
            };
            Func<PlannerTask> confirm = delegate
            {
                review();
                int count = store.PlannerTasks.Count;
                click("确认添加"); Drain();
                if (store.PlannerTasks.Count != count + 1) throw new InvalidOperationException("确认后应只添加一条任务");
                return store.PlannerTasks.Last();
            };
            Action configure = delegate
            {
                controller.Models.Save(0, "deepseek-flash", ModelClientTests.DraftKey);
                controller.ModelsChanged();
            };
            Action<PlannerTask> finish = task => Wait(() => controller.RecognitionStatus(task) != "正在识别", task.Text);
            window.ShowTasks(Day); layout();

            enter("明天检查设备");
            check(review().Text == "检查设备" && store.PlannerTasks.Count == 0 && file.Load().PlannerTasks.Count == 0,
                "未配置 AI 时自动提取的标题和日期也先确认，不提前写入任务");
            var local = confirm();
            check(local.DueOn == "2026-01-13" && offline.Count == 0 && controller.RecognitionStatus(local) == null,
                "未配置时只按本地规则添加，任务不进入识别队列");
            configure();
            store.ManualRecognitionOnly = true; controller.ModelsChanged();
            enter("明天记录温度");
            var manual = confirm();
            check(manual.DueOn == "2026-01-13" && offline.Count == 0 && file.Load().ManualRecognitionOnly,
                "手动模式照常保存任务和本地日期，重开仍关闭自动识别");
            store.ManualRecognitionOnly = false; controller.ModelsChanged();
            click("设置重复 1"); click(WorkDates.RuleLabel("daily"));
            enter("整理笔记");
            confirm();
            var routine = store.PlannerTasks.Last();
            input().Text = "明天提交周报"; click("保留原文 1"); click("添加任务 1"); Drain();
            var ignored = store.PlannerTasks.Last();
            check(routine.Repeat == "daily" && ignored.Text == "明天提交周报" && ignored.DueOn == null && offline.Count == 0,
                "重复任务和主动保留原文的任务不向模型发送");

            string firstProject = store.Projects[0].Id, nextProject = store.Projects[1].Id;
            window.FilterProjects(firstProject);
            // Multi-line capture keeps its non-blocking enrichment pipeline.
            // Exercise it independently of the single-task confirmation form.
            const string original = When + "交付甲等样品";
            const string companion = "清点丁等样品";
            input().RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, original + "\n" + companion),
                false, DataFormats.UnicodeText));
            click("添加全部草稿任务");
            var first = store.PlannerTasks.Single(t => t.Text == original);
            var second = store.PlannerTasks.Single(t => t.Text == companion);
            var disk = file.Load();
            var saved = disk.PlannerTasks.Single(t => t.Id == first.Id);
            check(saved.Text == original && saved.ProjectId == firstProject && saved.DueOn == null &&
                disk.Notes.Single().Drafts.Single().Text == "" && input().Text == "" &&
                controller.RecognitionStatus(first) == "正在识别" && offline.Count == 0,
                "多条粘贴一起添加立即写盘并清空输入框，后台请求在保存后开始");
            window.FilterProjects(nextProject);
            const string draft = "下一条仍在编辑";
            input().Text = draft;
            offline.Request(companion).Reply("丁等"); finish(second);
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
            int beforeTasks = store.PlannerTasks.Count;
            const string preview = "校对乙等方案";
            input().Text = preview; click("AI 识别 1");
            offline.Request(preview).Reply("乙等");
            var field = review();
            check(field.Text == preview && store.PlannerTasks.Count == beforeTasks && file.Load().PlannerTasks.Count == beforeTasks,
                "手动 AI 返回直接打开确认页，未确认不写入任务");
            field.Text = "重新校对乙等方案";
            var reviewed = confirm();
            check(offline.Count == before + 1 && reviewed.Metric == "乙等" && controller.RecognitionStatus(reviewed) == null &&
                reviewed.Text == field.Text && reviewed.OriginalText == preview && file.Load().PlannerTasks.Last().Text == reviewed.Text,
                "确认只提交编辑后的标题，保留原句，保存后不再调用模型");
            const string pending = "准备丙等材料";
            input().Text = pending; click("AI 识别 1");
            var early = offline.Request(pending);
            repeat(); Drain();
            check(!early.Token.IsCancellationRequested && store.PlannerTasks.Count == beforeTasks + 1 && input().Text == pending,
                "等待手动识别时重复提交不抢先写入");
            early.Reply("丙等");
            var transferred = confirm();
            check(offline.Count == before + 2 && transferred.Metric == "丙等" && input().Text == "",
                "预览返回前点击添加只沿用一次请求和一次确认");

            const string failure = "明天核实合同";
            enter(failure);
            offline.Request(failure).Response.SetResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            check(review().Text == "核实合同" && store.PlannerTasks.Count == beforeTasks + 2,
                "模型请求失败时显示本地结果供确认，不提交原句");
            var failed = confirm();
            saved = file.Load().PlannerTasks.Single(t => t.Id == failed.Id);
            check(saved.Text == "核实合同" && saved.OriginalText == failure && saved.DueOn == "2026-01-13" &&
                controller.RecognitionStatus(failed) == null && offline.Count == before + 3, "确认本地结果后保留日期，不重新发起失败的请求");
            const string unclear = "上季度末核验乙等材料";
            enter(unclear);
            offline.Request(unclear).Reply("乙等", "上季度末", "2025-12-31");
            check(review().Text == unclear && store.PlannerTasks.Count == beforeTasks + 3,
                "模型建议不确定的过去日期时显示原句供确认");
            var uncertain = confirm();
            check(uncertain.DueOn == null && uncertain.Text == unclear && offline.Count == before + 4,
                "确认时未指定新日期，不采用模型的过期建议");

            const string slow = "明天报送样品";
            enter(slow);
            var abandoned = offline.Request(slow);
            click("AI 识别 1");
            var localOnly = review();
            localOnly.Text = "手动报送样品";
            click("确认任务截止日期"); click("清除截止日期");
            var selected = confirm();
            abandoned.Reply("样品", "明天", "2026-01-13"); Drain();
            check(abandoned.Token.IsCancellationRequested && selected.Text == "手动报送样品" &&
                selected.DueOn == null && selected.OriginalText == slow && controller.RecognitionStatus(selected) == null &&
                Find<TextBox>(content, "确认任务标题") == null, "跳过等待后直接核对本地结果，迟到的响应不会覆盖确认内容");

            // Hold each original request open until the edit has taken effect.
            var edits = new Dictionary<string, Action<PlannerTask>> {
                { "改名", t => controller.Tasks.Rename(t, "已改名") },
                { "改期", t => controller.Tasks.SetDeadline(t, Day.AddDays(3)) },
                { "完成", t => controller.Tasks.Complete(t, true, Day) },
                { "删除", t => controller.Tasks.Remove(t) },
                { "清除配置", t => { controller.Models.Clear(); controller.ModelsChanged(); } }
            };
            var stale = new Dictionary<string, PlannerTask>();
            var keys = new[] { "改名", "改期", "完成", "删除", "清除配置" };
            string batch = String.Join("\n", keys.Select(k => When + "检查甲等材料" + k));
            input().RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, batch),
                false, DataFormats.UnicodeText));
            click("添加全部草稿任务");
            foreach (string key in keys)
            {
                string text = When + "检查甲等材料" + key;
                var task = stale[key] = store.PlannerTasks.Single(t => t.Text == text);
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
            enter(natural);
            var intent = offline.Request(natural);
            repeat();
            intent.SuggestProject("春展", "明天核对两份清单");
            check(review().Text == "核对两份清单" && store.PlannerTasks.Count == oldCount && !store.Projects.Any(p => p.Name == "春展") &&
                input().Text == natural, "AI 操作识别期间重复回车不提交裸指令，候选不提前写入项目");
            var created = confirm();
            check(created.ProjectId == store.Projects.Single(p => p.Name == "春展").Id &&
                created.Text == "核对两份清单" && created.OriginalText == natural && created.DueOn == "2026-01-13" &&
                store.PlannerTasks.Count == oldCount + 1 && controller.RecognitionStatus(created) == null,
                "手选未分类后确认 AI 候选，正确新建项目、任务并按原文计算日期，不重复调用");
            const string redirected = "另开一个名为平面的项目，明天交样稿";
            enter(redirected);
            offline.Request(redirected).SuggestProject("平面", "明天交样稿");
            review();
            click("确认任务项目"); click("未分类");
            var changed = confirm();
            check(changed.ProjectId == null && changed.Text == "交样稿" && changed.DueOn == "2026-01-13" &&
                changed.OriginalText == redirected && !store.Projects.Any(p => p.Name == "平面"),
                "AI 候选出现后手选未分类，保留日期、正文和来源，不创建多余项目");
            const string later = "另开一个名为夏展的项目，校验两台设备";
            enter(later);
            var delayed = offline.Request(later);
            input().Text = "替换了输入内容";
            delayed.SuggestProject("夏展", "校验两台设备"); Drain();
            check(delayed.Token.IsCancellationRequested && input().Text == "替换了输入内容" && Find<TextBox>(content, "确认任务标题") == null &&
                !store.Projects.Any(p => p.Name == "夏展"), "更改原句会取消 AI 指令，迟到的结果不创建项目");

            const string back = "另开一个名叫秋展的项目，送交新样图";
            enter(back);
            offline.Request(back).SuggestProject("秋展", "送交新样图");
            review().Text = "尚未提交的标题";
            click("返回修改"); Drain();
            check(input().Text == back && store.PlannerTasks.Count == oldCount + 2 && !store.Projects.Any(p => p.Name == "秋展") &&
                Find<TextBox>(content, "确认任务标题") == null, "返回修改保留原输入，未提交的标题和新项目不写入数据");

            const string direct = "新建一个制作项目，下季度首个工作日交付一等样品";
            enter(direct);
            var extraction = offline.Request(When + "交付一等样品");
            extraction.Reply("一等", When, Due);
            check(review().Text == "交付一等样品" && !store.Projects.Any(p => p.Name == "制作") && store.PlannerTasks.Count == oldCount + 2,
                "明确的建项目指令只发正文，确认前项目与任务均未落盘");
            var directTask = confirm();
            var route = store.Projects.Single(p => p.Name == "制作");
            check(directTask.ProjectId == route.Id && directTask.Text == "交付一等样品" && directTask.DueOn == Due &&
                directTask.OriginalText == direct && file.Load().PlannerTasks.Last().OriginalText == direct,
                "确认后再把项目、任务和日期一并保存，完整来源仍可读");
            const string taskBody = "尽量年底前交付优等样品（试样K7）";
            const string taskRequest = "新建一个布展任务，" + taskBody;
            before = offline.Count;
            var exhibit = controller.Tasks.CreateProject("布展", 1);
            input().Text = taskRequest; click("AI 识别 1");
            offline.Request(taskBody).Reply("优等", "年底前", "2025-12-31");
            check(review().Text == "交付优等样品" && store.Projects.Count(p => p.Name == "布展") == 1 &&
                store.PlannerTasks.Count == oldCount + 3, "确认标题不含任务引导语、时间和独立节点，预览不会重复建项目");
            var shown = confirm();
            check(offline.Count == before + 1 && shown.ProjectId == exhibit.Id && shown.OriginalText == taskRequest &&
                shown.Text == "交付优等样品" && shown.DueOn == "2026-12-31" && shown.Metric == "优等" &&
                MemoTag.Read(shown).Select(t => t.Text).SequenceEqual(new[] { "年底", "试样K7" }),
                "手动 AI 只接收正文，错误年份不会覆盖本地日期，标题、节点和指标各自保留");
            const string automatic = "新建一个布展任务，" + When + "复核特等样品";
            enter(automatic);
            offline.Request(When + "复核特等样品").Reply("特等", When, Due);
            var reusedProject = confirm();
            var restored = file.Load();
            var final = restored.PlannerTasks.Single(t => t.Id == reusedProject.Id);
            check(offline.Count == before + 2 && restored.Projects.Count(p => p.Name == "布展") == 1 &&
                final.ProjectId == exhibit.Id && final.Text == "复核特等样品" && final.OriginalText == automatic &&
                final.DueOn == Due && final.Metric == "特等", "自动识别后只确认一次，重读仍保留正确项目、日期、标题和原句");
        }
    }
}
