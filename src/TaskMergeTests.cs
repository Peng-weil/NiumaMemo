using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    internal static class TaskMergeTests
    {
        static bool NoQuestion(string field, string here, string there)
        {
            throw new InvalidOperationException("独立改动不应要求选择：" + field + " / " + here + " / " + there);
        }

        internal static void Run(Action<bool, string> check)
        {
            var plan = new PlannerTask {
                NoteId = "desk", Text = "提交报告", DueOn = "2027-01-10", CreatedOn = "2027-01-01",
                OriginalText = "一月十日前提交报告", Order = 1,
                Stages = new List<PlanStage> {
                    new PlanStage { Text = "构思", DueOn = "2027-01-03" },
                    new PlanStage { Text = "初稿", DueOn = "2027-01-07" }
                }
            };
            var a = ArchiveJson.Copy(plan);
            var b = ArchiveJson.Copy(plan);
            a.DueOn = "2027-01-12"; a.Stages[0].Text = "提纲"; a.ProjectId = "writing";
            b.Stages[0].CompletedOn = "2027-01-02"; b.Text = "提交报告正文";
            var m = TaskMerge.Combine(plan, a, b, NoQuestion);
            check(m.Id == plan.Id && m.NoteId == plan.NoteId && m.ProjectId == a.ProjectId &&
                m.DueOn == a.DueOn && m.OriginalText == plan.OriginalText && m.Text == b.Text &&
                m.Stages[0].Text == "提纲" && m.Stages[0].CompletedOn == "2027-01-02" && !m.Done &&
                ArchiveJson.Same(m, TaskMerge.Combine(plan, b, a, NoQuestion)),
                "独立修改总截止、阶段、名称与项目，交换同步方向后结果相同");
            m.Stages[0].Text = "独立副本";
            check(a.Stages[0].Text == "提纲" && !a.Stages[0].Done && b.Stages[0].Text == "构思" &&
                !plan.Stages[0].Done && plan.Stages[0].Text == "构思", "同步预览和冲突选择不会改动输入记录");

            int asked = 0;
            Func<string, string, string, bool> accept = delegate { asked++; return true; };
            b.DueOn = "2027-01-14"; b.DateLabel = "评审前"; b.ProjectEvent = true;
            m = TaskMerge.Combine(plan, a, b, accept);
            check(asked == 1 && m.DueOn == b.DueOn && m.DateLabel == b.DateLabel && m.ProjectEvent &&
                m.ProjectId == a.ProjectId && m.Stages[0].Done, "截止日冲突只选一次，角标与所选日期一致，保留其他改动");

            a = ArchiveJson.Copy(plan); b = ArchiveJson.Copy(plan);
            a.Stages.Insert(1, new PlanStage { Text = "复核", DueOn = "2027-01-07" });
            b.Stages.Insert(1, new PlanStage { Text = "查阅", DueOn = "2027-01-04" });
            b.Stages[0].CompletedOn = "2027-01-01";
            m = TaskMerge.Combine(plan, a, b, NoQuestion);
            check(m.Stages.Select(s => s.Text).SequenceEqual(new[] { "构思", "查阅", "复核", "初稿" }) &&
                m.Stages[0].Done && m.Stages.Select(s => s.Id).Distinct().Count() == 4 &&
                ArchiveJson.Same(m, TaskMerge.Combine(a, a, m, NoQuestion)),
                "两边独立插入阶段时按日期合并，同日插入位置与所有阶段身份保留，再次合并不重复");
            a = ArchiveJson.Copy(plan); b = ArchiveJson.Copy(plan);
            a.Stages.RemoveAt(0); b.Stages[1].CompletedOn = "2027-01-04";
            m = TaskMerge.Combine(plan, a, b, NoQuestion);
            check(m.Stages.Single().Id == plan.Stages[1].Id && m.Stages.Single().Done && m.Done && m.CompletedOn == "2027-01-04",
                "一边删除阶段另一边勾选其余阶段，已删阶段不复活，总任务按剩余进度自动完成");
            b.Stages[0].Text = "新构思";
            asked = 0;
            m = TaskMerge.Combine(plan, a, b, accept);
            var without = TaskMerge.Combine(plan, a, b, delegate { return false; });
            check(asked == 1 && m.Stages.Count == 2 && m.Stages[0].Text == "新构思" && without.Stages.Single().Done,
                "同一阶段一删一改可明确选择删除或保留");

            a = ArchiveJson.Copy(plan); b = ArchiveJson.Copy(plan);
            a.Stages[0].CompletedOn = "2027-01-06";
            b.Stages[1].CompletedOn = "2027-01-04";
            m = TaskMerge.Combine(plan, a, b, NoQuestion);
            check(m.Done && m.CompletedOn == "2027-01-06" && m.CompletedDays == null &&
                ArchiveJson.Same(m, TaskMerge.Combine(plan, b, a, NoQuestion)),
                "两台电脑各完成不同阶段，合并后按实际最晚完成日结清，顺序不影响结果");
            var legacy = ArchiveJson.Copy(m);
            legacy.Done = false; legacy.CompletedOn = null;
            var oldArchive = new ArchiveContents { Tasks = new List<PlannerTask> { legacy } };
            var comparable = oldArchive.ForMerge();
            check(!legacy.Done && legacy.CompletedOn == null && ArchiveJson.Same(m, comparable.Tasks.Single()) &&
                comparable.ForMerge() == comparable, "旧版存档在比较前统一完成状态，不回写原始存档或重复迁移");
            b = ArchiveJson.Copy(a);
            b.Stages.Add(new PlanStage { Text = "校对", DueOn = "2027-01-08" });
            var extended = TaskMerge.Combine(a, m, b, NoQuestion);
            check(!extended.Done && extended.CompletedOn == null && extended.CompletedDays == null &&
                extended.NextStage.Text == "校对" && extended.Stages.Count(s => s.Done) == 2,
                "一边完成已有阶段、另一边补充新阶段时计划继续待办，不留下虚假完成日");
            b = ArchiveJson.Copy(m);
            b.Stages[1].CompletedOn = "2027-01-07"; b.RefreshStageCompletion();
            asked = 0;
            var picked = TaskMerge.Combine(a, m, b, accept);
            check(asked == 1 && picked.Done && picked.CompletedOn == "2027-01-07" && picked.CompletedDays == null,
                "同一末阶段在两端勾选日期不同，只询问一次并同步总完成日");
            a = ArchiveJson.Copy(m); b = ArchiveJson.Copy(m);
            a.Stages[0].CompletedOn = null; a.RefreshStageCompletion();
            b.Text = "修改报告";
            var active = TaskMerge.Combine(m, a, b, NoQuestion);
            check(!active.Done && active.CompletedOn == null && active.CompletedDays == null &&
                active.Text == b.Text && !active.Stages[0].Done && active.Stages[1].Done,
                "一端取消已完成计划的一步、另一端改名，合并后计划重开且保留其他进度");

            a = ArchiveJson.Copy(plan); b = ArchiveJson.Copy(plan);
            a.DueOn = "2027-01-08"; b.Stages[1].DueOn = "2027-01-09";
            a.Stages[0].CompletedOn = "2027-01-02";
            asked = 0;
            m = TaskMerge.Combine(plan, a, b, accept);
            check(asked == 1 && m.DueOn == plan.DueOn && m.Stages[1].DueOn == b.Stages[1].DueOn && m.Stages[0].Done,
                "各自合法但合并后超出总截止的两个计划要求选择，独立进度仍在");
            a = ArchiveJson.Copy(plan); b = ArchiveJson.Copy(plan);
            a.Stages[0].DueOn = "2027-01-06"; b.Stages[1].DueOn = "2027-01-05";
            asked = 0;
            m = TaskMerge.Combine(plan, a, b, accept);
            check(asked == 1 && m.Stages.First().Id == plan.Stages.First().Id && m.Stages[1].DueOn == b.Stages[1].DueOn,
                "两个阶段的改期合并后会颠倒步骤时先询问");
            a = ArchiveJson.Copy(plan); b = ArchiveJson.Copy(plan);
            a.Done = true; a.CompletedOn = "2027-01-09";
            b.Stages[0].CompletedOn = "2027-01-02";
            m = TaskMerge.Combine(plan, a, b, NoQuestion);
            check(m.Done && m.CompletedOn == a.CompletedOn && m.Stages[0].Done && !m.Stages[1].Done,
                "提前完成总任务与另一台的阶段进度分别保留，不代勾剩余阶段");
            b.Done = true; b.CompletedOn = "2027-01-10";
            asked = 0;
            m = TaskMerge.Combine(plan, a, b, accept);
            check(asked == 1 && m.CompletedOn == b.CompletedOn && m.CompletedDays == null,
                "一次性任务的两个完成日期选择其一，不生成额外打卡");

            var routine = new PlannerTask { Text = "检查进度", CreatedOn = "2027-01-01", Repeat = "daily",
                CompletedDays = new List<string> { "2027-01-01", "2027-01-02" } };
            a = ArchiveJson.Copy(routine); b = ArchiveJson.Copy(routine);
            a.CompletedDays.Remove("2027-01-01"); a.CompletedDays.Add("2027-01-03");
            b.CompletedDays.Add("2027-01-03"); b.CompletedDays.Add("2027-01-04");
            m = TaskMerge.Combine(routine, a, b, NoQuestion);
            check(!m.Done && m.Repeat == "daily" &&
                m.CompletedDays.SequenceEqual(new[] { "2027-01-02", "2027-01-03", "2027-01-04" }) &&
                ArchiveJson.Same(m, TaskMerge.Combine(routine, m, b, NoQuestion)),
                "重复任务按天合并，同日打卡不重复，撤销的打卡不再出现");
            a = ArchiveJson.Copy(routine); b = ArchiveJson.Copy(routine);
            new TaskService(new NoteStore { PlannerTasks = new List<PlannerTask> { a } })
                .SetRepeat(a, null, new DateTime(2027, 1, 2));
            Planner.Complete(b, false, new DateTime(2027, 1, 2));
            m = TaskMerge.Combine(routine, a, b, NoQuestion);
            check(m.Repeat == null && !m.Done && m.CompletedDays.Single() == "2027-01-01",
                "取消重复与另一端取消同一天打卡可同时生效");
        }
    }
}
