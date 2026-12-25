using System;
using System.Collections.Generic;

namespace LightNote
{
    internal static class NoteLookupTests
    {
        static bool NoJump(NoteLookup hit)
        {
            return hit != null && !hit.InNote && hit.DraftIndex == -1 && hit.Task == null && hit.StageId == null;
        }

        internal static void Run(Action<bool, string> check)
        {
            var day = new DateTime(2027, 5, 1);
            var note = new Note { Title = "筹备组", Created = "2026-12-26", Markdown = "现场记录" };
            note.Drafts.Add(new TaskDraft());
            note.Drafts.Add(new TaskDraft { Text = "确认场地", DueOn = "2027-05-12" });
            var stage = new PlanStage { Text = "准备活动材料", DateLabel = "儿童节前", DueOn = "2027-05-31" };
            var plan = new PlannerTask { Text = "夏季活动", CreatedOn = "2027-01-01", DueOn = "2027-07-31",
                DateLabel = "里程碑7", Stages = new List<PlanStage> { stage } };
            var done = new PlannerTask { Text = "初稿", CreatedOn = "2027-01-01", Done = true, CompletedOn = "2027-04-30" };
            var future = new PlannerTask { Text = "秋季调研", CreatedOn = "2027-10-01" };
            var tasks = new[] { done, future, plan };
            Func<string, NoteLookup> find = term => NoteLookup.Find(note, tasks, term, day);
            var first = find("");
            check(NoJump(first) && first.Pending == 1 && first.Preview.Contains(plan.Text) &&
                  NoJump(find("筹备组")) && NoJump(find("2026-12-26")) && find("另一张便签") == null,
                  "列表按便签预览当天待办，普通打开或仅命中名称及创建日保留视图");
            note.View = "note";
            check(NoJump(find("  ")) && find(null).Preview.Contains(note.Markdown) && find("现场").InNote &&
                  find("场地").DraftIndex == 1 && find("2027-05-12").DraftIndex == 1 && find("草稿") == null,
                  "笔记视图优先预览正文，草稿搜索保留原行号且不匹配装饰文字");
            check(find("活动材料").StageId == stage.Id && find("儿童节").Task == plan &&
                  find("儿童节").StageId == stage.Id && find("儿童节").Preview.Contains("儿童节前") &&
                  find("5.31").StageId == stage.Id && find("2027-05-31").Preview.Contains(stage.Text) &&
                  find("5月31日").StageId == stage.Id && find("里程碑7").Task == plan &&
                  find("2027.7.31").StageId == null && find("2027.7.31").Task == plan &&
                  find("2027/5/31").StageId == stage.Id && find("1") == null,
                  "命中任务、阶段、角标和日期时，预览与要打开的任务及阶段一致");
            var blank = new Note();
            var past = NoteLookup.Find(blank, new[] { done }, "", day);
            var later = NoteLookup.Find(blank, new[] { future }, "", day);
            check(NoJump(past) && past.Pending == 0 && past.Preview.Contains(done.Text) &&
                  NoJump(later) && later.Pending == 0 && later.Preview.Contains(future.Text) &&
                  find("初稿").Task == done && find("调研").Task == future &&
                  NoteLookup.Find(blank, null, "调研", day) == null,
                  "没有当天待办时仍显示已完成或未来任务，不匹配其他便签的条目");
            var old = new Note { Body = new string('甲', 255) + "ABC旧正文" };
            old.Tasks.Add(new TaskItem { Text = "旧清单" });
            check(NoteLookup.Find(old, null, "abc", day).Preview.Contains("ABC") &&
                  NoteLookup.Find(old, null, "清单", day).InNote && old.Markdown == null,
                  "旧版正文和清单可查找长文本片段，预览不修改数据");
        }
    }
}
