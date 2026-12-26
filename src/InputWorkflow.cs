using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace LightNote
{
    // Reading the composer is side-effect free. Resolve names again at submission.
    internal sealed class InputWorkflow
    {
        internal ModelCommand Intent;
        internal Project Project;
        internal Project Proposed;
        internal Project Destination { get { return Project ?? Proposed; } }
        internal string Error, Body, Rule, RuleFrom, Caption, SuggestedName;
        internal bool FromModel, ProjectOverridden, UnsupportedRepeat;
        internal bool AddsTask { get { return Intent == null || Intent.Action == "add"; } }
        internal bool RoutesTask { get { return Intent != null && Intent.ProjectName != null &&
            (Intent.Action == "add" || Intent.Action == "plan"); } }
        internal bool CreatesProject { get { return !ProjectOverridden && Intent != null && Intent.CreateProject && Project == null; } }

        internal Project PendingProject(NoteStore store, TaskDraft draft)
        {
            if (!CreatesProject || Error != null) throw new ArgumentException("请核对要新建的项目");
            if (Proposed != null) return Proposed;
            return NewProject(store, draft, Intent.ProjectName);
        }

        internal static Project NewProject(NoteStore store, TaskDraft draft, string name)
        {
            var project = new Project { Name = LightNote.Project.Validate(store, null, name, 0),
                Color = store.Projects.Count % 8 };
            // A synchronized, uncommitted draft has the same identity on both
            // computers. Independent uses of the same name remain independent.
            Guid id;
            if (Guid.TryParseExact(draft.CommitId, "N", out id))
            {
                string key = "p-" + id.ToString("N");
                if (LightNote.Project.Find(store, key) == null) project.Id = key;
            }
            return project;
        }

        static string Name(string value)
        {
            return (value ?? "").Trim().Trim('「','」','“','”','"','《','》','【','】').Trim();
        }
        internal static bool Same(string a, string b)
        { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        internal static Project FindProject(NoteStore store, string name, bool exactOnly = false)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            name = name.Trim();
            var exact = store.Projects.FirstOrDefault(p => Same(p.Name, name));
            if (exact != null || exactOnly) return exact;
            string alias = name.EndsWith("项目", StringComparison.Ordinal) ?
                name.Substring(0, name.Length - 2).TrimEnd() : name + "项目";
            return store.Projects.FirstOrDefault(p => Same(p.Name, alias));
        }

        static Match Match(string text, string pattern)
        {
            return Regex.Match(text, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
        }
        static ModelCommand Operation(string text)
        {
            var request = Match(text, @"^(?:请)?(?:帮我|麻烦你|帮忙|给我)?\s*(?<body>.+?)\s*[。！!]?$");
            string line = request.Groups["body"].Value;
            Match pair = Match(line, @"^(?:把|将)\s*(.+?)\s*(?:标记为|标为|设为|改为|勾为|标记成)(?:已)?完成$");
            if (pair.Success) return new ModelCommand { Action = "complete", Target = Name(pair.Groups[1].Value) };
            pair = Match(line, @"^(?:勾选完成|完成任务(?=[「“：:\s])|标记完成|删除任务|拆分任务|拆解任务)\s*[：:]?\s*(.+)$");
            if (pair.Success) return new ModelCommand {
                Action = line.StartsWith("删除") ? "remove" : line.StartsWith("拆") ? "plan" : "complete",
                Target = Name(pair.Groups[1].Value)
            };
            pair = Match(line, @"^(?:把|将)\s*(.+?)\s*(?:拆分成|拆成|分成)(?:多个|几个)?阶段(?:性任务|任务)?$");
            if (pair.Success) return new ModelCommand { Action = "plan", Target = Name(pair.Groups[1].Value) };
            pair = Match(line, @"^(?:新建|创建|添加)?(?:一个|一条|个)?(?:分阶段任务|阶段性任务|分阶段计划)\s*[：:，,]?\s*(.+)$");
            if (pair.Success) return new ModelCommand { Action = "plan", Value = pair.Groups[1].Value };
            pair = Match(line, @"^(?:把|将)?(?:任务)?\s*(.+?)\s*(?:移到|移至|转到|转入|归到|归入|移动到|放到|划到)\s*(.+?)项目$");
            if (pair.Success) return new ModelCommand { Action = "move", Target = Name(pair.Groups[1].Value), ProjectName = Name(pair.Groups[2].Value) };
            pair = Match(line, @"^(?:把|将)?(?:任务)?\s*(.+?)\s*(?:的)?(?:截止日期|截止时间|截止日)?(?:改期到|改到|改至|延期到|延到|推迟到|提前到|顺延到|挪到|调整到|改为|改成)\s*(.+)$");
            if (pair.Success && (line.StartsWith("把") || line.StartsWith("将") || line.StartsWith("任务") ||
                line.Contains("改期到") || line.Contains("截止日") || line.Contains("延期到") || line.Contains("推迟到") || line.Contains("提前到")))
            {
                string target = Name(pair.Groups[1].Value);
                if (!target.EndsWith("便签") && !target.EndsWith("项目") && !target.Contains("名字") && !target.Contains("名称"))
                    return new ModelCommand { Action = "reschedule", Target = target, Value = pair.Groups[2].Value };
            }
            pair = Match(line, @"^(?:把|将)?\s*(.*?)\s*(?:重命名为|改名为|改名叫|改名成|改名|更名为|更名|(?:名字|名称)改为)\s*[：:]?\s*(.+)$");
            if (pair.Success)
            {
                string target = pair.Groups[1].Value.Trim(), value = Name(pair.Groups[2].Value);
                if (target == "当前便签" || target == "这张便签" || target == "便签" || target == "本页")
                    return new ModelCommand { Action = "renameNote", Value = value };
                if (target.EndsWith("项目") || target.StartsWith("项目"))
                    return new ModelCommand { Action = "renameProject", Target = Name(target.EndsWith("项目") ?
                        target.Substring(0, target.Length - 2) : target.Substring(2)), Value = value };
                if (target.Length != 0) return new ModelCommand { Action = "renameTask",
                    Target = Name(target.StartsWith("任务") ? target.Substring(2) : target), Value = value };
            }
            if (Regex.IsMatch(line, @"^(?:新建|创建)(?:一张|一个|个)?便签$"))
                return new ModelCommand { Action = "newNote" };
            pair = Match(line, @"^(新建|创建|打开|切换到)(?:一张|一个|个)?便签(?:叫做|叫|名为|[：:，,])?\s*(.+)$");
            if (pair.Success)
            {
                string name = Name(pair.Groups[2].Value);
                return line.StartsWith("打开") || line.StartsWith("切换") ?
                    new ModelCommand { Action = "openNote", Target = name } : new ModelCommand { Action = "newNote", Value = name };
            }
            pair = Match(line, @"^(?:记|记下|写|新建|添加)?(?:一条|一篇|个)?笔记\s*[：:，,]\s*(.+)$");
            return pair.Success ? new ModelCommand { Action = "note", Value = pair.Groups[1].Value } : null;
        }

        // Open-ended requests can use the configured provider. Ordinary captures
        // still save immediately and use the original background recognition path.
        internal static bool MayNeedModel(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 3000) return false;
            return Regex.IsMatch(text.Trim(),
                @"^(?:请|麻烦|能否|帮我|给我|替我|能不能|可以|我想|把|将|为我|新建|创建|建个|另建|另开|新开|另起|新设|起个|分阶段|打开|切换|改期|更名|标记|挪到|移到|调整|添加|记录|记一|在|给|往|拆分|安排|刚才|上一条)" +
                @".*(?:项目|分类|便签|笔记|待办|任务|改期|推迟|延期|提前|调整到|调到|移到|挪到|改到|改名|完成了|已完成|勾掉|打勾|划掉|分阶段|截止日|拆成|归到|归入)|^/|(?:已经做完了|已完成了|帮我打勾|帮我勾掉)[。！]?$");
        }

        internal static InputWorkflow Read(TaskDraft draft, NoteStore store, TaskInsight model, DateTime? reference = null)
        {
            string text = (draft.Text ?? "").Trim();
            var result = new InputWorkflow { Body = text };
            if (draft.SkipRecognition || text.Length == 0 || text.Length > 3000) return result;
            try
            {
                if (Regex.IsMatch(text, @"^(?:请|麻烦)?(?:帮我)?\s*(?:切换到|切换至|切至|切到|查看|显示|打开|返回)\s*(?:全部项目|所有项目|全部)\s*[。！!]?$"))
                {
                    result.Intent = new ModelCommand { Action = "all" };
                    result.Caption = "显示全部项目";
                    return result;
                }
                var phrase = ProjectPhrase.Parse(text, store);
                var c = phrase == null ? Operation(text) : null;
                if (phrase == null && c == null) phrase = ProjectPhrase.ParseTaskHeader(store, text);
                if (phrase != null)
                {
                    result.SuggestedName = phrase.SuggestedName;
                    if (!String.IsNullOrEmpty(phrase.Error)) result.Error = phrase.Error;
                    else
                    {
                        var plan = Regex.IsMatch(phrase.Body, @"^(?:新建|创建|添加)?(?:一个|一条|个)?(?:分阶段任务|阶段性任务|分阶段计划)") ?
                            Operation(phrase.Body) : null;
                        bool staged = plan != null && plan.Action == "plan" && plan.Target == null;
                        c = new ModelCommand { Action = String.IsNullOrWhiteSpace(phrase.Body) ? "project" : staged ? "plan" : "add",
                            CreateProject = phrase.Create, ProjectName = phrase.Name, Value = staged ? plan.Value : phrase.Body };
                    }
                }
                if (c == null && model != null && model.Command != null)
                {
                    c = model.Command; result.FromModel = true; result.Error = null;
                }
                result.Intent = c;
                if (c != null)
                {
                    if (result.RoutesTask || c.Action == "project" || c.Action == "move")
                    {
                        result.ProjectOverridden = result.RoutesTask && draft.ProjectChosen && Same(draft.OverrideForProject, c.ProjectName);
                        result.Project = result.ProjectOverridden ? LightNote.Project.Find(store, draft.ProjectId) :
                            FindProject(store, c.ProjectName, phrase != null && !result.FromModel);
                        if (result.ProjectOverridden)
                        {
                            if (draft.ProjectId != null && result.Project == null) result.Error = "所选项目已移除，请重新选择";
                        }
                        else if (result.Project == null && (!c.CreateProject || c.Action == "move"))
                            result.Error = "找不到项目「" + c.ProjectName + "」";
                        else if (result.Project == null)
                            Project.Validate(store, null, c.ProjectName, 0);
                    }
                    if (c.Action == "add" || (c.Action == "plan" && c.Value != null))
                    {
                        result.Body = c.Value;
                        if (String.IsNullOrWhiteSpace(c.Value)) result.Error = "请补充任务内容";
                    }
                    result.Caption = result.Describe();
                }
                if (result.AddsTask && result.Error == null && draft.DueOn == null && (!draft.NoAutoDate || draft.Repeat != null))
                {
                    string title;
                    if (LocalTaskParser.TryRepeat(result.Body, (reference ?? DateTime.Today).Date, draft.Repeat,
                        out title, out result.Rule, out result.RuleFrom, out result.UnsupportedRepeat))
                    {
                        result.Body = title;
                        result.Caption = (result.Caption == null ? "" : result.Caption + " · ") + WorkDates.RuleLabel(draft.Repeat ?? result.Rule);
                        string start = draft.ScheduleFrom ?? result.RuleFrom;
                        if (start != null) result.Caption += " · " + start + " 起";
                    }
                    if (draft.Repeat != null) result.UnsupportedRepeat = false;
                }
            }
            catch (ArgumentException e) { result.Error = e.Message; }
            catch (RegexMatchTimeoutException) { result.Error = "句子较长，请分行输入"; }
            return result;
        }
        internal string Describe()
        {
            var c = Intent;
            if (c.Action == "add" && !RoutesTask) return null;
            if (ProjectOverridden) return "已选「" + (Project == null ? "未分类" : Project.Name) + "」" +
                (c.CreateProject ? " · 不新建项目" : "");
            switch (c.Action)
            {
                case "add": case "project": return (CreatesProject ? "新建" : c.Action == "add" ? "归入" : "切换到") + "「" + (Project == null ? c.ProjectName : Project.Name) + "」";
                case "complete": return "标记完成 · " + c.Target;
                case "remove": return "删除任务 · " + c.Target;
                case "move": return c.Target + " → " + c.ProjectName;
                case "reschedule": return "改期 · " + c.Target + " → " + c.Value;
                case "renameTask": return "任务改名 · " + c.Target + " → " + c.Value;
                case "renameProject": return "项目改名 · " + c.Target + " → " + c.Value;
                case "renameNote": return "便签改名 · " + c.Value;
                case "openNote": return "打开便签 · " + c.Target;
                case "newNote": return c.Value == null ? "新建空白便签" : "新建便签 · " + c.Value;
                case "note": return "新建笔记 · " + c.Value;
                case "plan": return RoutesTask ? (CreatesProject ? "新建" : "归入") + "「" + c.ProjectName + "」 · 分阶段" :
                    "分阶段 · " + (c.Target ?? c.Value);
                default: throw new ArgumentException("暂不支持这项操作");
            }
        }

        internal TaskDraft Source(TaskDraft d)
        {
            var source = new TaskDraft {
                CommitId = d.CommitId, Text = Body, DueOn = d.DueOn, NoAutoDate = d.NoAutoDate || UnsupportedRepeat, Repeat = d.Repeat ?? Rule,
                ScheduleFrom = d.Repeat == null ? RuleFrom : d.ScheduleFrom ?? RuleFrom,
                SkipRecognition = d.SkipRecognition, ProjectId = Destination != null ? Destination.Id : RoutesTask ? null : d.ProjectId,
                ProjectChosen = d.ProjectChosen || Intent != null, Tags = MemoTag.CopyOf(d.Tags),
                OriginalText = Intent != null || Rule != null ? d.Text : null
            };
            if (source.Repeat != null && !d.SkipRecognition && AddsTask && Error == null)
                LocalTaskParser.RepeatTags(source, d.Text);
            return source;
        }
    }
}
