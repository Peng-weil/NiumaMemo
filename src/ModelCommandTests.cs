using System;
using System.IO;
using System.Net.Http;
using System.Threading;

namespace LightNote
{
    internal static class ModelCommandTests
    {
        const string Empty = "{\"title\":\"记录\",\"dateLabel\":null,\"metric\":null,\"dueOn\":null," +
            "\"tentative\":false,\"timeText\":null,\"timeKind\":\"none\",\"command\":";
        const string Add = "{\"action\":\"add\",\"projectName\":\"春展\",\"target\":null," +
            "\"value\":\"周五前核对两份清单\",\"createProject\":true}";
        const string Timed = "{\"title\":\"核对两份清单\",\"dateLabel\":null,\"metric\":\"两份\",\"dueOn\":\"2026-01-16\"," +
            "\"tentative\":false,\"timeText\":\"周五前\",\"timeKind\":\"relative\",\"command\":";
        const string Request = "另开一个名叫春展的项目，周五前核对两份清单";

        static bool Accepts(string text, string action, string target = null, string value = null,
            string project = null, bool create = false)
        {
            return new ModelCommand { Action = action, Target = target, Value = value, ProjectName = project,
                CreateProject = create }.Matches(text);
        }

        internal static void Run(string directory, Action<bool,string> check)
        {
            var offline = new ModelClientTests.Offline();
            using (var http = new HttpClient(offline))
            {
                var client = new ModelClient(Path.Combine(directory, "commands"), http);
                client.Save(0, ModelClient.DefaultModels[0], ModelClientTests.DraftKey);
                Func<string, string, TaskInsight> parse = (request, response) => {
                    offline.Reply = response;
                    return client.AnalyzeAsync(request, ModelClient.TestDay, CancellationToken.None).GetAwaiter().GetResult();
                };
                Func<string,bool> malformed = response => {
                    try { parse(Request, response); }
                    catch (InvalidOperationException e) { return e.Message.Contains("格式"); }
                    return false;
                };
                var recognized = parse(Request, Timed + Add + "}");
                var cmd = recognized.Command;
                check(cmd != null && cmd.Action == "add" && cmd.ProjectName == "春展" && cmd.CreateProject &&
                    cmd.Value == "周五前核对两份清单" && recognized.VerifiedTitle && recognized.Title == "核对两份清单" &&
                    recognized.DueOn == "2026-01-16" && recognized.Metric == "两份" &&
                    offline.Count == 1 && offline.UsedDraftKey && offline.Body.Contains("createProject"),
                    "一次模型请求同时提取新项目、任务原文、指标和截止日，不向模型提供本机对象列表");
                var change = parse("把「周三彩排」的日期改到周五前", Timed +
                    "{\"action\":\"reschedule\",\"projectName\":null,\"target\":\"周三彩排\",\"value\":\"周五前\",\"createProject\":false}}");
                check(change.Command != null && change.Command.Action == "reschedule" &&
                    change.Command.Target == "周三彩排" && change.DueOn == "2026-01-16" &&
                    parse("把周五前的彩排改到周三", Timed +
                    "{\"action\":\"reschedule\",\"projectName\":null,\"target\":\"彩排\",\"value\":\"周三\",\"createProject\":false}}").Command == null,
                    "改期使用新时间短语，不把旧标题中的日期识别为新截止日");
                check(parse(Request, Timed + "null}").Command == null &&
                    parse(Request, Timed + Add.Replace("春展", "秋展") + "}").Command == null &&
                    parse(Request, Timed + Add.Replace("两份", "三份") + "}").Command == null &&
                    parse(Request, Timed + Add.Replace("周五前", "") + "}").Command == null &&
                    parse(Request, Timed + Add.Replace("add", "settings") + "}").Command == null,
                    "无操作、模型编造名称或数量、遗漏期限及越权操作均不产生候选");
                check(malformed(Empty + Add.Replace("true", "\"true\"") + "}") &&
                    malformed(Empty + Add.Replace("true", "true,\"extra\":0") + "}") &&
                    malformed(Empty + Add.Replace("target", "value") + "}") &&
                    malformed(Empty + "[]}") && malformed((Empty + "null}").Replace("command", "commands")),
                    "拒绝操作字段类型错误、多余键、重复键、数组和未约定的返回结构");
                client.Clear();
            }
            check(!Accepts(Request, "project", project: "春展", create: true) &&
                !Accepts(Request, "add", value: "周五前核对", project: "春展", create: true) &&
                !Accepts(Request, "add", value: "核对两份清单", project: "春展", create: true) &&
                !Accepts("另开一个名叫春展的项目，核对两份清单", "add", value: "清单", project: "春展", create: true) &&
                Accepts(Request, "add", value: "周五前核对两份清单", project: "春展", create: true),
                "模型只识别到建项目、遗漏后半句或期限时不能把完整输入当作已处理");
            check(Accepts("创建一个春展项目", "project", project: "春展", create: true) &&
                Accepts("切到春展项目", "project", project: "春展") &&
                Accepts("把布展移到春展项目", "move", "布展", project: "春展") &&
                Accepts("把布展标记为已完成", "complete", "布展") &&
                Accepts("把布展改名为布置会场", "renameTask", "布展", "布置会场") &&
                Accepts("把春展项目更名为秋展", "renameProject", "春展", "秋展"),
                "允许明确指定的项目创建、切换、任务移动、完成与改名候选");
            check(Accepts("新建名为培训的便签", "newNote", value: "培训") &&
                Accepts("本页便签改名为培训", "renameNote", value: "培训") &&
                Accepts("打开培训便签", "openNote", "培训") &&
                Accepts("记一笔，展区位于二楼", "note", value: "展区位于二楼") &&
                Accepts("把布展拆成三个阶段", "plan", "布展") &&
                Accepts("创建分阶段任务，周五完成布展", "plan", value: "周五完成布展"),
                "允许新建、改名、打开便签、写笔记和分阶段计划候选");
            check(!Accepts("明天完成布展", "complete", "布展") &&
                !Accepts("明天做完布展", "complete", "布展") &&
                !Accepts("把布展标记为未完成", "complete", "布展") &&
                !Accepts("整理「已完成任务」", "complete", "已完成任务") &&
                !Accepts("不要把布展勾掉", "complete", "布展") &&
                !Accepts("布展项目的会议纪要", "project", project: "布展", create: true) &&
                !Accepts("在春展项目里添加布展", "add", value: "布展", project: "春展", create: true) &&
                !Accepts("新建任务布展，归入春展项目", "add", value: "布展", project: "春展", create: true) &&
                !Accepts("删除展厅便签", "openNote", "展厅") &&
                !Accepts("打开设置", "openNote", "设置") &&
                !Accepts("新建春展项目", "add", value: "春展项目", project: "春展", create: true) &&
                !Accepts("把布展移动到春展项目", "move", "布展", project: "春展", create: true),
                "不把普通工作、否定、拼凑参数、删除或越权建项目解释成可执行操作");
        }
    }
}
