using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    internal static class ActualDayTests
    {
        internal static void Run(Action<bool,string> check)
        {
            var store = new NoteStore();
            var id = store.CreateBlank().Id;
            var start = new DateTime(2027, 1, 31);
            var early = start.AddDays(-2);
            var late = start.AddDays(2);
            var tasks = new TaskService(store);
            var task = tasks.Add(new[] { new TaskDraft { Text = "办理登记" } }, start, id).Single();
            Planner.RecordActual(task, early, start);
            task.Normalize();
            check(task.Done && task.CompletedOn == Planner.DateKey(early) && Planner.DoneOn(task, early) &&
                !Planner.IsPending(task, start) && Planner.Completed(store, early, id).Single() == task &&
                task.CompletedDays == null && task.CompletedFor == null, "普通任务可补记创建前的实际完成日期");
            Planner.Complete(task, false, early);
            check(!Planner.DoneOn(task, early) && !Planner.IsPending(task, early) && Planner.IsPending(task, start),
                "撤销提前完成恢复普通任务的原创建日");
            tasks.SetRepeat(task, "monthly", start);
            Planner.RecordActual(task, early.AddHours(10), start);
            var feb = start.AddMonths(1);
            var march = start.AddMonths(2);
            check(task.CompletedDays.Single() == Planner.DateKey(early) && !task.Done &&
                task.CompletedFor[Planner.DateKey(early)] == Planner.DateKey(start) &&
                Recurrence.OccurrenceDone(task, start) && !Recurrence.OccurrenceDone(task, early) &&
                Planner.DoneOn(task, early) && !Planner.DoneOn(task, start) && !Planner.IsPending(task, start) &&
                Planner.HasDayMarker(store, early, id) && !Planner.HasDayMarker(store, start, id) &&
                Recurrence.Next(task, early) == feb && Recurrence.Next(task, start) == feb,
                "固定月计划提前完成后仅实际日标记完成，原计划日不会再提醒，下月仍按原日计算");
            Planner.RecordActual(task, feb.AddDays(1), feb);
            var copy = ArchiveJson.Copy(task);
            copy.Normalize();
            check(copy.CompletedFor.Count == 2 && Recurrence.Next(copy, early) == march &&
                !Planner.IsPending(copy, feb) && Planner.DoneOn(copy, feb.AddDays(1)) && Planner.IsPending(copy, march),
                "月末计划提前与补记的日期关系序列化后不变，三月恢复三十一日");
            Planner.Complete(task, false, early);
            check(Recurrence.Next(task, early) == start && task.CompletedFor.Count == 1 &&
                Recurrence.OccurrenceDone(task, feb) && !Recurrence.OccurrenceDone(task, start),
                "只撤销目标实际日及其对应期次");
            Planner.RecordActual(task, start, start);
            Planner.Complete(task, false, feb.AddDays(1));
            check(task.CompletedFor == null && task.CompletedDays.Single() == Planner.DateKey(start) &&
                Recurrence.Next(task, start) == feb, "正常勾选不写入多余的日期关联，最后一个例外撤销后移除字段");
            Planner.Complete(task, false, start);
            check(task.CompletedDays == null && task.CompletedFor == null && Planner.IsPending(task, start),
                "撤销全部记录恢复原始日期和空历史");

            var rule = "after:weekly:2";
            tasks.SetRepeat(task, rule, start);
            Planner.RecordActual(task, early, start);
            var next = early.AddDays(14);
            check(Recurrence.Due(task, early.AddDays(-1)) == start && Recurrence.Due(task, early) == next &&
                Recurrence.Next(task, early) == next && Recurrence.Next(task, start) == next &&
                Recurrence.Previous(task, start) == null && Recurrence.Previous(task, next) == next &&
                Planner.HasDayMarker(store, early, id) && !Planner.HasDayMarker(store, start, id) &&
                Planner.HasDayMarker(store, next, id) && !Planner.IsPending(task, start) && Planner.IsPending(task, next),
                "按完成日的首次提前勾选可以早于创建日期，十四天从实际日算起，未到的原计划取消");
            Planner.Complete(task, false, early);
            Planner.RecordActual(task, late, start);
            check(Recurrence.OccurrenceDone(task, start) && Recurrence.Previous(task, late) == start &&
                Recurrence.Next(task, start) == late.AddDays(14) && Planner.HasDayMarker(store, late, id) &&
                Planner.HasDayMarker(store, start, id) && !Planner.HasDayMarker(store, early, id),
                "实际完成改为晚两天，历史中保留真实到期日，下次重新按实际日期算");
            Planner.Complete(task, false, late);
            check(Recurrence.Next(task, early) == start && Recurrence.Previous(task, late) == start &&
                Recurrence.Due(task, late) == start && Planner.IsPending(task, late),
                "撤销完成日修改后原始待办可继续顺延");
            var past = start.AddDays(-30);
            Planner.RecordActual(task, past, start);
            check(Recurrence.Next(task, past) == past.AddDays(14) && Recurrence.Due(task, start) == past.AddDays(14) &&
                Recurrence.Previous(task, past.AddDays(14)) == past.AddDays(14),
                "提前时间超过一个周期，首次实际完成后的下一期也可以早于创建日");
            Planner.Complete(task, true, past.AddDays(14));
            check(Recurrence.Next(task, past) == past.AddDays(28) && Recurrence.Due(task, start) == past.AddDays(28),
                "连续补记早期打卡均参与下次日期计算");
            Planner.Complete(task, false, past.AddDays(14));
            Planner.Complete(task, false, past);
            task.CompletedDays = new List<string> { Planner.DateKey(early), Planner.DateKey(late) };
            task.CompletedFor = new Dictionary<string,string> { { Planner.DateKey(late), Planner.DateKey(early) } };
            check(Recurrence.Due(task, late) == start && Recurrence.Next(task, start) == start &&
                Planner.DoneOn(task, early) && Planner.DoneOn(task, late),
                "排除旧计划期次对当前周期的影响，保留原来的实际打卡日期");
        }
    }
}
