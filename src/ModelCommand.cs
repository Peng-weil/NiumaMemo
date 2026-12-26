using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace LightNote
{
    // A suggestion, not an executable instruction. The model never sees local IDs
    // or any stored names, and the UI resolves targets against the current state.
    internal sealed class ModelCommand
    {
        internal string Action, ProjectName, Target, Value;
        internal bool CreateProject;

        internal const string Instructions =
            "command 默认 null。仅当用户明确要求操作便签应用里的内容时填一个候选对象。普通待办、否定、举例、询问、歧义、设置、删除、文件或外部操作都填 null。" +
            "例如「另开一个名叫春展的项目，周五前核对两份清单」的 command 为" +
            "{\"action\":\"add\",\"projectName\":\"春展\",\"target\":null,\"value\":\"周五前核对两份清单\",\"createProject\":true}。" +
            "五个键均必填。projectName 是要选择、创建或移入的项目名。target 是已有任务、项目或便签的原名。value 是新内容。" +
            "三项都只能逐字截取原文连续片段，不补写，不缩短，未用填 null。createProject 仅明确要求新建项目且 action 是 add 或 project 才为 true，否则为 false。" +
            "action 限以下一种。add 在项目中添加待办，填 projectName、value（含全部期限和要求）。project 只新建或选择项目，填 projectName。" +
            "complete 标记已有任务完成，填 target。「明天完成报告」是新待办，不是完成操作。move 调整任务归属，填 target、projectName。" +
            "reschedule 改期，填 target 和新时间原话 value，timeText 和 dueOn 只按新时间提取。" +
            "renameTask、renameProject、renameNote 改名，填 target 和新名 value，当前便签的 target 填 null。" +
            "newNote 新建便签填标题 value。openNote 打开便签填 target。note 新建文字笔记填正文 value。" +
            "plan 拆阶段，已有待办填 target，新分阶段计划填含时间的完整 value，两者选一。" +
            "add 和新 plan 用 value 提取待办和时间。其它操作 title 仍须非空，保留原句。";

        static bool Separate(string text, string first, string second)
        {
            // Reject a title presented as two arguments by slicing the same occurrence twice.
            return text.IndexOf(first, StringComparison.Ordinal) + first.Length <= text.LastIndexOf(second, StringComparison.Ordinal) ||
                text.IndexOf(second, StringComparison.Ordinal) + second.Length <= text.LastIndexOf(first, StringComparison.Ordinal);
        }

        // A valid project name alone is not proof that the rest of the
        // sentence can be discarded. Refuse incomplete commands so the user
        // can keep the original input and nothing gets created by mistake.
        bool CoversProjectRequest(string text)
        {
            int start = text.IndexOf(ProjectName, StringComparison.Ordinal);
            string rest = text.Substring(start + ProjectName.Length);
            if (Action == "add" && Value != null)
            {
                int offset = rest.IndexOf(Value, StringComparison.Ordinal);
                if (offset < 0) return text.IndexOf(Value, StringComparison.Ordinal) < start;
                string gap = rest.Substring(0, offset);
                // Only the connective wording may be outside the proposed
                // task. Unknown text (not just familiar date words) stays put.
                if (!Regex.IsMatch(gap, @"^[\s」』”’》】""']*(?:的?\s*(?:项目|分类))?(?:下|里|内|中)?" +
                    @"[\s，,。：:；;]*(?:然后|并且|并|再|顺便)?(?:请)?(?:帮我|给我|替我)?\s*" +
                    @"(?:(?:添加|新增|新建|创建|记下|加|记|安排)?(?:一?[个条项])?(?:待办事项|待办|任务))?[\s，,：:]*$")) return false;
                rest = rest.Substring(offset + Value.Length);
                return Regex.IsMatch(rest, @"^[\s。.!！吧。，,；;」』”’》】]*$");
            }
            return Regex.IsMatch(rest, @"^[\s」』”’》】]*(?:的?\s*(?:项目|分类))?[\s。.!！吧，,；;]*$") &&
                !Regex.IsMatch(text.Substring(0, start), @"(?:任务|待办).+[，,；;]");
        }

        internal bool Matches(string text)
        {
            if (String.IsNullOrEmpty(text) || String.IsNullOrEmpty(Action)) return false;
            foreach (string part in new[] { ProjectName, Target, Value })
                if (part != null && (String.IsNullOrWhiteSpace(part) || !text.Contains(part))) return false;
            if (ProjectName != null && StringInfo.ParseCombiningCharacters(ProjectName).Length > 24) return false;
            if (Target != null && Value != null && !Separate(text, Target, Value)) return false;
            if (ProjectName != null && (Target ?? Value) != null && !Separate(text, ProjectName, Target ?? Value)) return false;

            // A proposed operation must also have a cue in the user's own sentence.
            // In particular, an ordinary task that mentions a project cannot create one.
            if (Regex.IsMatch(text, @"不要|不用|无需|不必|不许|暂不|并非|不想|不需要|未完成|还没|没完成|别再|别把|先别|请别|^别|取消|禁止|" +
                @"删除|移除|清空|清除|设置项|首选项|(?:清理|模型|应用|系统|更改|修改|调整|打开|进入)设置|" +
                @"联网|导入|导出|上传|下载|打开文件|执行命令|API\s*Key|密钥", RegexOptions.IgnoreCase))
                return false;
            string cue = text;
            foreach (string part in new[] { Value, Target })
                if (part != null) cue = cue.Replace(part, " ");
            if (CreateProject && ((Action != "add" && Action != "project") ||
                !Regex.IsMatch(cue, @"(?:新建|创建|新开|另开|新设|新成立|新增|建立|开个|开一|建(?!议)|设立|设个|另起|起个|加个|添加)" +
                    @"(?:(?!任务|待办|便签|笔记).){0,40}(?:项目|分类)")))
                return false;

            bool project = ProjectName != null, target = Target != null, value = Value != null;
            switch (Action)
            {
                case "add":
                    return project && !target && value && CoversProjectRequest(text) && (CreateProject ||
                        Regex.IsMatch(cue, @"项目|分类|记到|放到|归到|记在|加入|添加|待办|任务|[：:]"));
                case "project":
                    return project && !target && !value && CoversProjectRequest(text) && (CreateProject ||
                        Regex.IsMatch(cue, @"切到|切换|转到|进入|打开|查看|看看|选择|选中|使用|只看|筛选|只显示"));
                case "move":
                    return project && target && !value && Regex.IsMatch(cue, @"移[动入到至]|转[移入到至]|归[类入到给]|分[配到给]|调[整入到至]|挪|放[入到在]|换到|划[入到给]|改到");
                case "complete":
                    return !project && target && !value && Regex.IsMatch(cue, @"标[为记成].{0,6}完成|勾[选上掉]|打个?[钩勾]|已完|完[成结]了|搞定了|结清|办结|已做|已交|做完了|划掉");
                case "reschedule":
                    return !project && target && value && Regex.IsMatch(cue, @"改[期为到成]|调[整至到]|推[后迟到]|延[至后期到]|顺延|提前|挪到|移[至到]|截止|期限|定在|换到");
                case "renameTask":
                case "renameProject":
                case "renameNote":
                    return !project && value && (target || Action == "renameNote") &&
                        (Action != "renameNote" || (Value.Length <= 80 && Regex.IsMatch(text, @"便签|页面|这页|页签|标签|当前页"))) &&
                        (Action != "renameProject" || (Regex.IsMatch(text, @"项目|分类") && StringInfo.ParseCombiningCharacters(Value).Length <= 24)) &&
                        Regex.IsMatch(cue, @"改[名为成叫]|更名|重命名|更改|改一下|换成|叫作|命名");
                case "newNote":
                    return !project && !target && value && Value.Length <= 80 &&
                        Regex.IsMatch(cue, @"便签|页面|一页|页签|标签") && Regex.IsMatch(cue, @"建|新开|新增|新设|另开|加个|添加|开一|开个");
                case "openNote":
                    return !project && target && !value && Regex.IsMatch(cue, @"打开|进入|转到|切到|切换|看看|查看|显示|调出|找到");
                case "note":
                    return !project && !target && value && Regex.IsMatch(cue, @"笔记|随手记|记下|记一[笔下]|记事|记个|记录");
                case "plan":
                    return !project && target != value && Regex.IsMatch(cue, @"阶段|步骤|拆[分开成解]|分步|分解|分成");
                default:
                    return false;
            }
        }
    }
}
