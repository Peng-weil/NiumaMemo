using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace LightNote
{
    internal static class ModelClientTests
    {
        const string Fake = "LightNote-Offline-Test-Only";
        internal const string DraftKey = "LightNote-Draft-Only";
        internal const string TestReply = "{\"title\":\"提交周报\",\"dateLabel\":null,\"metric\":null,\"dueOn\":\"2026-01-13\",\"tentative\":false}";
        const string Original = "整理中文核心期刊目录，尽量年前。";
        const string Result = "{\"title\":\"整理中文核心期刊目录\",\"dateLabel\":\"春节前\",\"metric\":\"中文核心期刊\",\"dueOn\":\"2027-02-05\",\"tentative\":false}";
        static readonly DateTime Day = new DateTime(2026, 12, 25);

        // No sockets: even accidental changes to the tested request URL terminate
        // at this message handler. There is no real API key in any of the fixtures.
        internal sealed class Offline : HttpMessageHandler
        {
            public int Count, Status = 200;
            public string Body, Endpoint;
            public string Reply = Result;
            public bool Authenticated, Fail, UsedDraftKey, Wait;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Count++;
                Endpoint = request.RequestUri.AbsoluteUri;
                Body = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                Authenticated = request.Method == HttpMethod.Post && request.Headers.Authorization.Scheme == "Bearer" &&
                    request.Headers.Authorization.Parameter == Fake && !Body.Contains(Fake);
                UsedDraftKey = request.Headers.Authorization.Parameter == DraftKey && !Body.Contains(DraftKey);
                if (Fail) throw new HttpRequestException(Fake);
                if (Wait) await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
                string json = "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"" +
                    Reply.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}}]}";
                return new HttpResponseMessage((HttpStatusCode)Status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }
        }

        static bool Refused(Action action, string expected)
        {
            try { action(); }
            catch (Exception ex)
            {
                return (ex is InvalidOperationException || ex is ArgumentException) && ex.InnerException == null
                    && !ex.ToString().Contains(Fake) && !ex.ToString().Contains(DraftKey) && ex.Message.Contains(expected);
            }
            return false;
        }

        static TaskInsight Analyze(ModelClient client, string text)
        {
            return client.AnalyzeAsync(text, Day, CancellationToken.None).GetAwaiter().GetResult();
        }

        static TaskInsight Test(ModelClient client, int provider, string model, string key)
        {
            return client.TestAsync(provider, model, key, CancellationToken.None).GetAwaiter().GetResult();
        }

        static void CheckDrafts(string root, Action<bool, string> check)
        {
            string directory = Path.Combine(root, "model-draft-" + Guid.NewGuid().ToString("N"));
            var offline = new Offline { Reply = TestReply };
            using (var http = new HttpClient(offline))
            {
                var client = new ModelClient(directory, http);
                check(Refused(delegate { Test(client, 0, "deepseek-flash", ""); }, "API Key") &&
                    Refused(delegate { Test(client, 0, "", Fake); }, "模型名称") && offline.Count == 0,
                    "未填模型或密钥时测试不发送请求");
                TaskInsight example = Test(client, 0, "deepseek-flash", DraftKey);
                var doc = new XmlDocument { XmlResolver = null };
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(offline.Body), new XmlDictionaryReaderQuotas()))
                    doc.Load(reader);
                XmlElement messages = doc.DocumentElement["messages"];
                check(!client.Configured && !Directory.Exists(directory) && offline.Count == 1 && offline.UsedDraftKey &&
                    messages.ChildNodes.Count == 2 && messages.FirstChild["content"].InnerText.Contains("2026-01-12") &&
                    messages.LastChild["content"].InnerText == "明天提交周报" && example.Title == "提交周报" &&
                    example.DueOn == "2026-01-13", "首次测试只发固定示例并校验任务和日期，不写入配置");
                client.Save(0, "deepseek-flash", Fake);
                string path = Directory.GetFiles(directory).Single();
                byte[] saved = File.ReadAllBytes(path);
                check(Refused(delegate { Test(client, 1, "qwen-plus", ""); }, "API Key") && offline.Count == 1,
                    "测试不能借用其他服务商的密钥");
                Test(client, 1, "qwen-plus", DraftKey);
                check(offline.UsedDraftKey && offline.Endpoint.Contains("dashscope.aliyuncs.com") &&
                    client.HasKey(0) && client.Model == "deepseek-flash" && saved.SequenceEqual(File.ReadAllBytes(path)),
                    "测试新服务商仅使用输入的密钥，已保存的设置原样保留");
                Test(client, 0, "deepseek-v4-pro", "");
                check(offline.Authenticated && offline.Body.Contains("deepseek-v4-pro") && client.Model == "deepseek-flash" &&
                    saved.SequenceEqual(File.ReadAllBytes(path)), "同一服务商可沿用密钥测试不同模型，测试不会切换日常模型");
                offline.Reply = TestReply.Replace("2026-01-13", "2026-01-14");
                bool wrongDate = Refused(delegate { Test(client, 0, "deepseek-flash", Fake); }, "日期");
                offline.Reply = TestReply.Replace("提交周报", "返回别的任务");
                bool wrongTitle = Refused(delegate { Test(client, 0, "deepseek-flash", Fake); }, "任务");
                offline.Reply = DraftKey;
                bool malformed = Refused(delegate { Test(client, 0, "deepseek-flash", DraftKey); }, "格式");
                offline.Status = 401;
                bool rejected = Refused(delegate { Test(client, 0, "deepseek-flash", DraftKey); }, "验证");
                check(wrongDate && wrongTitle && malformed && rejected && saved.SequenceEqual(File.ReadAllBytes(path)),
                    "错误的任务、日期、格式和验证失败均有对应提示，不暴露输入密钥");
                offline.Status = 200;
                offline.Wait = true;
                bool cancelled = false;
                using (var source = new CancellationTokenSource())
                {
                    var pending = client.TestAsync(1, "qwen-plus", DraftKey, source.Token);
                    source.Cancel();
                    try { pending.GetAwaiter().GetResult(); }
                    catch (OperationCanceledException) { cancelled = true; }
                }
                offline.Wait = false;
                offline.Reply = Result;
                Analyze(client, Original);
                check(cancelled && offline.Authenticated && offline.Endpoint.Contains("api.deepseek.com") &&
                    offline.Body.Contains("deepseek-flash") && saved.SequenceEqual(File.ReadAllBytes(path)),
                    "取消测试后仍用原配置分析任务，不覆盖密钥文件");
                client.Clear();
            }
        }

        static void CheckMilestones(ModelClient client, Offline offline, Action<bool, string> check)
        {
            const string body = "整理上周的现场勘察记录和本周的反馈，补齐全部附件";
            const string shortTitle = "整理勘察记录和反馈";
            offline.Reply = "{\"title\":\"" + body + "\",\"headline\":\"" + shortTitle +
                "\",\"dateLabel\":null,\"metric\":null,\"dueOn\":null,\"tentative\":false,\"timeKind\":\"none\",\"timeText\":null}";
            var reviewed = Analyze(client, body);
            var copy = TaskCaption.Read(reviewed.Title, reviewed.Headline);
            check(copy.Suggested && copy.Title == shortTitle && copy.Detail == body && offline.Body.Contains("headline"),
                "可选短标题通过原有识别请求返回，原正文仍完整保留");
            offline.Reply = offline.Reply.Replace(shortTitle, new string('字', 42));
            reviewed = Analyze(client, body);
            check(reviewed.Headline == null && reviewed.Title == body, "超长标题建议不妨碍原有字段解析");
            const string original = "里程碑7（六月份）前，更新展区布置示意图";
            // The model shortened the task, invented a tag, echoed the node
            // number as a quantity, and picked a June date already in the past.
            offline.Reply = "{\"title\":\"展区布置\",\"dateLabel\":\"里程碑4\",\"metric\":\"7\",\"dueOn\":\"2026-06-01\",\"tentative\":false}";
            TaskInsight result = Analyze(client, original);
            check(result.Title == original && result.DateLabel == "里程碑7" && result.Metric == null &&
                result.MonthOnly && result.Tentative && result.DueOn == "2027-06-30",
                "编号以原文为准，保留完整任务内容，无年份的六月计划不会被模型误判为逾期");
            result = client.AnalyzeAsync(original, new DateTime(2026, 6, 19), CancellationToken.None).GetAwaiter().GetResult();
            check(result.MonthOnly && result.Tentative && result.DueOn == "2026-06-30",
                "当月未结束时保留当月计划，不因模型给出月初而顺延一年");
            offline.Reply = "{\"title\":\"提交材料\",\"dateLabel\":\"里程碑7\",\"metric\":null,\"dueOn\":\"2027-06-12\",\"tentative\":false}";
            result = Analyze(client, "六月份提交材料");
            check(result.MonthOnly && result.Tentative && result.DateLabel == null && result.DueOn == "2027-06-30",
                "纯月份按月末登记，模型不能擅自补充特殊节点或具体日期");
            result = Analyze(client, "里程碑7前提交材料");
            check(result.DateLabel == "里程碑7" && result.DueOn == null && result.Title == "里程碑7前提交材料",
                "没有时间的里程碑只保留其编号，不采纳猜测日期");
            offline.Reply = "{\"title\":\"提交材料\",\"dateLabel\":null,\"metric\":null,\"dueOn\":\"2026-06-15\",\"tentative\":false}";
            result = Analyze(client, "6月15日前提交材料");
            bool refusedPast = result.DueOn == null;
            result = Analyze(client, "2026年6月15日前提交材料");
            check(refusedPast && result.DueOn == "2026-06-15",
                "拒绝没有年份依据的过期日期，原文明示的过去日期仍可保留");
            offline.Reply = offline.Reply.Replace("2026-06-15", "2027-06-15");
            result = Analyze(client, "6月15日前不得提交材料");
            check(result.Title == "6月15日前不得提交材料" && result.DueOn == null,
                "禁止提前提交的要求保留在正文，不把开始条件误设为截止");
            result = Analyze(client, "6月15日前提交材料，不得漏签");
            check(result.Title == "6月15日前提交材料，不得漏签" && result.DueOn == "2027-06-15",
                "明确的截止日期有效，模型不能删除否定要求");
        }

        public static void Run(string root, Action<bool, string> check)
        {
            CheckDrafts(root, check);
            string directory = Path.Combine(root, "model-" + Guid.NewGuid().ToString("N"));
            var offline = new Offline();
            using (var http = new HttpClient(offline))
            {
                var client = new ModelClient(directory, http);
                check(!client.Configured && !Directory.Exists(directory) &&
                    Refused(delegate { Analyze(client, Original); }, "配置") && offline.Count == 0,
                    "未配置模型不创建文件、不发送请求");
                check(Refused(delegate { client.Save(-1, "test", Fake); }, "服务商") &&
                    Refused(delegate { client.Save(0, "https://invalid", Fake); }, "模型名称") &&
                    Refused(delegate { client.Save(0, "test", Fake + "\nheader"); }, "格式") &&
                    Refused(delegate { client.Save(0, "test", ""); }, "API Key"),
                    "拒绝非法服务商、模型地址、无效密钥及空密钥");
                client.Save(0, ModelClient.DefaultModels[0], Fake);
                client.Save(0, "deepseek-flash", "");
                string file = Directory.GetFiles(directory).Single();
                client = new ModelClient(directory, http);
                check(client.Configured && client.Model == "deepseek-flash" && client.HasKey(0) && !client.HasKey(1) &&
                    !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(Fake) && Path.GetFileName(file) != "notes.json" &&
                    Refused(delegate { client.Save(1, "qwen-plus", ""); }, "API Key") && client.Provider == 0 && offline.Count == 0,
                    "独立加密设置可重新读取，密钥不可跨服务商复用，保存不触发联网");
                check(Refused(delegate { Analyze(client, "一\n二"); }, "一条") &&
                    Refused(delegate { Analyze(client, Fake); }, "密钥") && offline.Count == 0,
                    "多行内容及包含已保存密钥的输入在发送前被拒绝");
                bool cancelled = false;
                try { client.AnalyzeAsync(Original, Day, new CancellationToken(true)).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { cancelled = true; }
                check(cancelled && offline.Count == 0, "取消分析不发送请求");
                TaskInsight result = Analyze(client, Original);
                check(result.Tentative && result.Title == "整理中文核心期刊目录" && result.Metric == "中文核心期刊" &&
                    result.DateLabel == "春节前" && result.DueOn == "2027-02-05" && offline.Authenticated &&
                    offline.Endpoint == "https://api.deepseek.com/chat/completions", "保留原文指标、节日角标和意向截止");
                string sample = "写入 \"测试\" 和反斜线 \\，检查本条内容";
                Analyze(client, sample);
                var document = new XmlDocument { XmlResolver = null };
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(offline.Body), new XmlDictionaryReaderQuotas()))
                    document.Load(reader);
                var messages = document.DocumentElement["messages"];
                check(messages.ChildNodes.Count == 2 && messages.FirstChild["role"].InnerText == "system" &&
                    messages.FirstChild["content"].InnerText.Contains("2026-12-25") &&
                    messages.LastChild["role"].InnerText == "user" && messages.LastChild["content"].InnerText == sample &&
                    document.DocumentElement["stream"].InnerText == "false" && !offline.Body.Contains(Original),
                    "请求只含单条原文、当前参考日期和固定提取说明，特殊字符不改变消息结构");
                offline.Reply = "{\"title\":\"汇总数据\",\"dateLabel\":\"端午节\",\"metric\":\"100份\",\"dueOn\":\"2027-06-15\",\"tentative\":false}";
                result = Analyze(client, "六月中旬尽量汇总数据");
                bool plain = result.DateLabel == null && result.DueOn == "2027-06-15" && result.Tentative && result.Metric == null;
                offline.Reply = offline.Reply.Replace("端午节", "六月中旬");
                result = Analyze(client, "六月中旬汇总数据");
                check(plain && result.DateLabel == null && result.DueOn == "2027-06-15",
                    "普通日期保留公历日，忽略臆造的节日与数量");
                result = Analyze(client, "汇总数据，写周报和年度报告");
                check(result.DueOn == null && result.DateLabel == null && result.Metric == null, "原文未提到时间时不凭空设置截止");
                CheckMilestones(client, offline, check);
                offline.Reply = Result.Replace("2027-02-05", "2027-02-30");
                check(Refused(delegate { Analyze(client, Original); }, "格式"), "不接受模型返回的无效日期");
                offline.Reply = Result.Replace("false", "\"false\"");
                check(Refused(delegate { Analyze(client, Original); }, "格式"), "模型字段必须符合 JSON 类型要求");
                offline.Reply = Fake;
                bool invalid = Refused(delegate { Analyze(client, Original); }, "格式");
                offline.Status = 401;
                bool auth = Refused(delegate { Analyze(client, Original); }, "验证");
                offline.Status = 302;
                bool redirect = Refused(delegate { Analyze(client, Original); }, "跳转");
                offline.Fail = true;
                bool failure = Refused(delegate { Analyze(client, Original); }, "连接");
                check(invalid && auth && redirect && failure, "解析失败、身份验证错误、跳转和网络异常不会泄露密钥或响应内容");
                offline.Status = 200;
                offline.Fail = false;
                offline.Reply = Result;
                client.Save(1, "qwen-plus", Fake);
                Analyze(client, Original);
                bool qwen = !client.HasKey(0) && offline.Endpoint == "https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions"
                    && offline.Body.Contains("\"enable_thinking\":false");
                client.Save(2, "glm-4.7-flash", Fake);
                Analyze(client, Original);
                check(qwen && !client.HasKey(1) && offline.Endpoint == "https://open.bigmodel.cn/api/paas/v4/chat/completions"
                    && offline.Authenticated, "切换通义和智谱仅使用对应的国内固定地址和当前密钥");
                File.WriteAllText(file, "not a valid encrypted file");
                client = new ModelClient(directory, http);
                check(!client.Configured && File.Exists(file), "损坏的密钥文件不会启用联网或被自动覆盖");
                client.Save(0, "deepseek-flash", Fake);
                client.Clear();
                check(!client.Configured && !new ModelClient(directory, http).Configured && !Directory.GetFiles(directory).Any(),
                    "清除后本机没有保留密钥文件或可复用的配置");
            }
        }
    }
}
