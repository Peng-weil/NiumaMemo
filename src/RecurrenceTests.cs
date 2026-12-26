using System;
using System.IO;
using System.Linq;

namespace LightNote
{
    internal static class RecurrenceTests
    {
        internal static void Run(Action<bool,string> check)
        {
            CustomRules(check);
            AfterCompletion(check);
            var day = new DateTime(2027, 1, 30);
            var first = day.AddDays(1);
            var feb = new DateTime(2027, 2, 28);
            var march = new DateTime(2027, 3, 31);
            var store = new NoteStore();
            var id = store.CreateBlank().Id;
            var service = new TaskService(store);
            var tasks = service.Add(new[] {
                new TaskDraft { Text = "更换滤芯", Repeat = "monthly", ScheduleFrom = Planner.DateKey(first) },
                new TaskDraft { Text = "清洗容器", Repeat = "weekly", ScheduleFrom = Planner.DateKey(first) },
                new TaskDraft { Text = "准备食物", Repeat = "daily" },
                new TaskDraft { Text = "填写记录", Repeat = "weekdays" },
                new TaskDraft { Text = "一次性预约", DueOn = Planner.DateKey(march) }
            }, day, id);
            var monthly = tasks[0];
            var weekly = tasks[1];
            check(Planner.Daily(store, day).SequenceEqual(new[] { tasks[2] }) &&
                Planner.Daily(store, first).SequenceEqual(tasks.Take(3)) &&
                Planner.LongTerm(store, day).Single() == tasks[4] && Planner.Daily(store, first.AddDays(1)).Count == 2,
                "未来开始的重复任务按首日生效，工作日跳过周末，单次截止日期独立显示");
            check(Recurrence.Next("weekdays", day, day) == first.AddDays(1) &&
                Recurrence.Previous(tasks[3], first) == null && Recurrence.Previous(tasks[3], first.AddDays(7)) == first.AddDays(5) &&
                Recurrence.Next("weekly", first, first.AddDays(1)) == first.AddDays(7) &&
                Recurrence.Previous(weekly, first.AddDays(6)) == first && Recurrence.Next(monthly, day) == first,
                "周末设置工作日先跳到周一，每周固定在首次执行的星期几");
            check(Planner.HasDayMarker(store, first, id) && Planner.HasDayMarker(store, first.AddDays(7), id) &&
                !Planner.HasDayMarker(store, first.AddDays(1), id) && !Planner.HasDayMarker(store, first, "other"),
                "周、月计划标记在对应便签的日历上，每天和工作日不会铺满日历");
            service.Complete(monthly, true, day);
            service.Complete(monthly, true, first.AddDays(1));
            check(monthly.CompletedDays == null && !service.CanUndoFor(id), "首次执行前和非执行日都不能误打卡");
            service.Complete(monthly, true, first); service.Complete(monthly, true, first);
            check(!monthly.Done && monthly.CompletedDays.Single() == Planner.DateKey(first) &&
                Recurrence.Next(monthly, first) == feb && Recurrence.Previous(monthly, first) == first &&
                !Planner.IsPending(monthly, feb.AddDays(-1)) && Planner.IsPending(monthly, feb),
                "31 日的计划二月落在月底，同日重复点击只记一次，仍可查询已完成那一期");
            service.Complete(monthly, true, feb);
            check(Recurrence.Next(monthly, day) == march && !Planner.IsPending(monthly, march.AddDays(-3)) &&
                Recurrence.Previous(monthly, march.AddDays(-1)) == feb && Recurrence.Next(monthly, march.AddDays(1)) == new DateTime(2027, 4, 30) &&
                Recurrence.Next(monthly, new DateTime(2028, 2, 1)) == new DateTime(2028, 2, 29),
                "短月顺延后恢复锚定日，保留闰日，不受漏打卡或跨年影响");
            check(service.UndoCompletion(id) && Planner.DoneOn(monthly, first) && Planner.IsPending(monthly, feb) &&
                Recurrence.Next(monthly, first) == feb, "撤销仅重开最后勾选的一期");
            service.SetRepeat(monthly, "monthly", feb, march.AddDays(-1));
            check(Planner.DoneOn(monthly, first) && !Planner.IsPending(monthly, feb) &&
                Recurrence.Next(monthly, day) == march.AddDays(-1), "同一频率修改首次日期，历史打卡不变");
            service.SetRepeat(monthly, "weekly", march, march.AddDays(3));
            check(Planner.DoneOn(monthly, first) && !Planner.IsPending(monthly, march) &&
                Planner.IsPending(monthly, march.AddDays(10)), "月改周后切换到新安排并保留打卡历史");
            bool refused = false;
            try { service.SetRepeat(monthly, "daily", first, day.AddDays(-1)); }
            catch (ArgumentException) { refused = true; }
            check(refused && monthly.Repeat == "weekly" && monthly.ScheduleStart == march.AddDays(3), "无效开始日不能改动现有重复安排");
            refused = false;
            try
            {
                service.Add(new[] { new TaskDraft { Text = "有效项" },
                    new TaskDraft { Text = "时间无效", Repeat = "monthly", ScheduleFrom = Planner.DateKey(day.AddDays(-1)) } }, day, id);
            }
            catch (ArgumentException) { refused = true; }
            check(refused && store.PlannerTasks.Count == tasks.Count, "无效开始日会阻止整组保存，不留部分结果");
            check(Recurrence.Next("monthly", day, DateTime.MaxValue) == null &&
                Recurrence.Next("weekly", DateTime.MaxValue.Date.AddDays(-1), DateTime.MaxValue) == null &&
                Recurrence.Next("weekly", DateTime.MinValue, DateTime.MinValue) == DateTime.MinValue &&
                Recurrence.Previous(weekly, DateTime.MinValue) == null,
                "日期到达系统上下界时不溢出");
        }

        static void CustomRules(Action<bool,string> check)
        {
            var workdays = RepeatRule.Parse("weekdays");
            check(workdays.Unit == "weekly" && workdays.Interval == 1 && workdays.Days == "12345" &&
                RepeatRule.Make("weekly", 1, "52134") == "weekdays" &&
                RepeatRule.Make("weekly", 2, "515") == "weekly:2:15" &&
                RepeatRule.Make("daily", 1) == "daily" && RepeatRule.Make("monthly", 2) == "monthly:2" &&
                RepeatRule.Make("yearly", 1) == "yearly", "保留四种原始快捷频率，星期按周一至周日排序去重");
            check(new[] { null, "", "hourly", "weekly:0", "daily:-1", "monthly:01", "yearly:1.5", "weekly:1:0",
                    "daily:2:1", "weekly:2:51", "weekly:2:55", "weekly:2:8", "weekly:1000", "weekly:2:" }
                    .All(value => !Planner.IsRepeat(value)) &&
                RepeatRule.Make("daily", 1, "1") == null && RepeatRule.Make("yearly", 1000) == null &&
                RepeatRule.Make("weekly", 1, "17X") == null && RepeatRule.Make("daily", 0) == null,
                "无效频率、天数和星期不作为可保存的重复规则");
            check(WorkDates.RuleLabel("weekly:2:15") == "每2周 · 周一、周五" && WorkDates.RuleLabel("monthly:2") == "每2个月" &&
                WorkDates.RuleLabel("weekly:1:15") == "每周一、周五" && WorkDates.RuleLabel("weekdays") == "周一至周五" &&
                WorkDates.ShortRule("weekly:1:15") == "每周一、五" && WorkDates.ShortRule("weekly:2:15") == "每2周一五" &&
                WorkDates.RuleLabel("yearly:4") == "每4年" && WorkDates.ShortRule("weekdays") == "工作日" &&
                new[] { "weekly:999:1234567", "weekly:3:135", "weekly:2:14567", "monthly:999", "daily:999" }
                    .All(rule => WorkDates.ShortRule(rule).Length <= 6), "循环全称显示间隔与星期，列表短标签控制在六字以内");

            var wed = new DateTime(2027, 1, 6);
            var store = new NoteStore();
            var id = store.CreateBlank().Id;
            var service = new TaskService(store);
            var multi = service.Add(new[] { new TaskDraft { Text = "清洗", Repeat = "weekly:2:15" } }, wed, id).Single();
            var fri = wed.AddDays(2);
            var nextMonday = wed.AddDays(12);
            check(Recurrence.Previous(multi, wed) == null && Recurrence.Next(multi, wed) == fri &&
                Recurrence.Next(multi, fri.AddDays(1)) == nextMonday && Recurrence.Previous(multi, nextMonday.AddDays(-1)) == fri &&
                !Planner.HasDayMarker(store, wed.AddDays(5), id) && Planner.HasDayMarker(store, nextMonday, id),
                "每两周一、五，周三起先执行本周五；跳过下一周，日历标记下下周一");
            var sat = fri.AddDays(1);
            service.SetRepeat(multi, multi.Repeat, wed, sat);
            var mon = sat.AddDays(2);
            check(Recurrence.Next(multi, sat) == mon && Recurrence.Next(multi, mon.AddDays(1)) == mon.AddDays(4) &&
                Recurrence.Next(multi, mon.AddDays(5)) == mon.AddDays(14) && Recurrence.Previous(multi, mon.AddDays(13)) == mon.AddDays(4),
                "周六开始且本周没有可选星期时，首个执行周是下周，不跳过首周");
            service.Complete(multi, true, mon); service.Complete(multi, true, mon.AddDays(4));
            check(Recurrence.Next(multi, wed) == mon.AddDays(14) && !multi.Done && service.UndoCompletion(id) &&
                Recurrence.Next(multi, wed) == mon.AddDays(4), "查看后续安排时跳过已勾选的多个星期，撤销只重开对应日期");
            var leap = new DateTime(2028, 2, 29);
            var annual = service.Add(new[] { new TaskDraft { Text = "年度检查", Repeat = "yearly" } }, leap, id).Single();
            check(Recurrence.Next(annual, leap.AddDays(1)) == new DateTime(2029, 2, 28) &&
                Recurrence.Previous(annual, new DateTime(2032, 2, 28)) == new DateTime(2031, 2, 28) &&
                Recurrence.Next(annual, new DateTime(2032, 2, 28)) == new DateTime(2032, 2, 29) &&
                Recurrence.Next("yearly:4", leap, leap.AddDays(1)) == leap.AddYears(4),
                "闰日年度计划在平年落到二月底，回到闰年恢复二月二十九日");
            var yearEnd = new DateTime(2027, 12, 31);
            check(Recurrence.Next("daily:2", yearEnd, yearEnd.AddDays(1)) == new DateTime(2028, 1, 2) &&
                Recurrence.Next("weekly:3", yearEnd, yearEnd.AddDays(8)) == yearEnd.AddDays(21) &&
                Recurrence.Next("monthly:2", yearEnd, yearEnd.AddDays(1)) == leap &&
                Recurrence.Next("monthly:2", yearEnd, leap.AddDays(1)) == new DateTime(2028, 4, 30) &&
                Recurrence.Next("monthly:2", yearEnd, new DateTime(2028, 7, 1)) == new DateTime(2028, 8, 31),
                "间隔天数、周数和月数跨年计算，跨多个短月后仍按原始日执行");
            check(Recurrence.Next("yearly:999", DateTime.MaxValue.Date.AddDays(-1), DateTime.MaxValue) == null &&
                Recurrence.Next("monthly:999", yearEnd, DateTime.MaxValue) == null &&
                Recurrence.Next("weekly:999:67", DateTime.MaxValue.Date, DateTime.MaxValue) == null,
                "最大间隔到日历上限后返回无下次日期");
        }

        static void AfterCompletion(Action<bool,string> check)
        {
            string rule = RepeatRule.Make("weekly", 2, afterCompletion: true);
            var parsed = RepeatRule.Parse(rule);
            check(rule == "after:weekly:2" && parsed.AfterCompletion && parsed.Days == "" && parsed.Interval == 2 &&
                parsed.Unit == "weekly" && RepeatRule.Make("monthly", 1, "", true) == "after:monthly" &&
                !RepeatRule.Parse("monthly").AfterCompletion && RepeatRule.Make("weekly", 2, "15", true) == null &&
                new[] { "after:", "after:weekdays", "after:weekly:1:1", "after:daily:0", "after:after:monthly" }
                    .All(value => !Planner.IsRepeat(value)), "完成后再重复仅适用于无固定星期的天、周、月和年");
            var start = new DateTime(2026, 12, 27);
            var late = start.AddDays(2);
            var next = late.AddDays(14);
            var store = new NoteStore();
            var id = store.CreateBlank().Id;
            var service = new TaskService(store);
            var task = service.Add(new[] { new TaskDraft { Text = "更换垫料", Repeat = rule,
                ScheduleFrom = Planner.DateKey(start) } }, start.AddDays(-1), id).Single();
            check(Recurrence.Next(rule, start, start) == start && Recurrence.Next(rule, start, late) == null &&
                Recurrence.Previous(task, start.AddDays(-1)) == null && Recurrence.Next(task, start.AddDays(-1)) == start &&
                !Planner.IsPending(task, start.AddDays(-1)) && Planner.IsPending(task, start) && Planner.IsPending(task, late) &&
                Recurrence.Due(task, late) == start && Recurrence.Next(task, late) == late &&
                Recurrence.Previous(task, next) == start && Planner.HasDayMarker(store, start, id) &&
                !Planner.HasDayMarker(store, late, id) && !Planner.HasDayMarker(store, start.AddDays(14), id),
                "到期后只顺延同一件待办，未勾选前无虚构的下次日期或日历标记");
            service.Complete(task, true, late);
            service.Complete(task, true, start);
            check(task.CompletedDays.Single() == Planner.DateKey(late) && Recurrence.Due(task, start) == start &&
                Recurrence.Due(task, late) == next && Recurrence.Next(task, late) == next && Recurrence.Next(task, start) == next &&
                !Planner.IsPending(task, start) && !Planner.IsPending(task, late.AddDays(-1)) &&
                !Planner.IsPending(task, start.AddDays(14)) && Planner.IsPending(task, next) &&
                Planner.Completed(store, late, id).Single() == task && !task.Done && store.PlannerTasks.Count == 1,
                "晚两天完成后再等十四天，回看原到期日不能补勾同一期");
            check(Planner.HasDayMarker(store, start, id) && Planner.HasDayMarker(store, late, id) &&
                !Planner.HasDayMarker(store, start.AddDays(14), id) && Planner.HasDayMarker(store, next, id) &&
                !Planner.HasDayMarker(store, next.AddDays(14), id) && Recurrence.Previous(task, next.AddDays(-1)) == start &&
                Recurrence.Previous(task, next) == next, "完成后模式只标出真实到期日和实际完成日");
            service.Complete(task, true, next.AddDays(3));
            check(Recurrence.Due(task, next) == next && Recurrence.Next(task, next) == next.AddDays(17) &&
                service.UndoCompletion(id) && Recurrence.Due(task, next.AddDays(3)) == next &&
                Planner.IsPending(task, next.AddDays(3)) && !Planner.IsPending(task, start),
                "撤销第二次打卡重开第二期，不影响第一期");
            service.SetRepeat(task, rule, next, next.AddDays(4));
            check(Planner.DoneOn(task, late) && Recurrence.Due(task, next) == next.AddDays(4) &&
                !Planner.IsPending(task, next) && Planner.IsPending(task, next.AddDays(4)) &&
                Recurrence.Previous(task, next) == null, "重新设置开始日后早期打卡留在历史，不参与下一期计算");
            service.SetRepeat(task, "weekly:2", next, start);
            check(Recurrence.Due(task, late) == null && Recurrence.After("weekly:2", late) == null &&
                Planner.IsPending(task, start.AddDays(14)) && !Planner.IsPending(task, next),
                "切回固定计划时仍按原开始日计算，不受晚完成影响");
            var jan = new DateTime(2028, 1, 31);
            var leap = new DateTime(2028, 2, 29);
            check(Recurrence.After("after:monthly", jan) == leap && Recurrence.After("after:monthly", leap) == leap.AddMonths(1) &&
                Recurrence.After("after:yearly", leap) == leap.AddYears(1) &&
                Recurrence.After("after:daily:2", jan.AddHours(23)) == jan.AddDays(2) &&
                Recurrence.After("after:yearly:999", DateTime.MaxValue.Date.AddDays(-1)) == null &&
                Recurrence.After(rule, DateTime.MaxValue) == null, "完成日按天、月和年跨月计算，到日历边界不溢出");
        }

        static void Sync(Persistence db, string path)
        {
            new ArchiveExchange(db, db.Load()).Sync(path, ArchiveFile.Read(path), "",
                delegate { throw new Exception("重复任务不应产生额外冲突"); }, prompt => true);
        }

        internal static void Archive(string root, Action<bool,string> check)
        {
            string folder = Path.Combine(root, "recurrence");
            var left = new Persistence(Path.Combine(folder, "a"));
            var right = new Persistence(Path.Combine(folder, "b"));
            var store = new NoteStore { Version = 12 };
            var note = store.CreateBlank();
            var day = new DateTime(2027, 1, 30);
            var old = new TaskService(store).Add(new[] { new TaskDraft { Text = "历史项目", Repeat = "daily" } }, day, note.Id).Single();
            Planner.Complete(old, true, day);
            left.Save(store);
            byte[] original = File.ReadAllBytes(left.FilePath);
            store = left.Load();
            var before = Path.Combine(folder, "a", "notes.before-recurrence.json");
            check(store.Version == NoteStore.CurrentVersion && Planner.DoneOn(store.PlannerTasks.Single(), day) &&
                File.ReadAllBytes(before).SequenceEqual(original), "v1.2 数据升级前备份原文件，保留每天的打卡记录");

            var draft = store.Notes.Single().Drafts.Single();
            draft.Text = "整理物品"; draft.Repeat = "weekdays"; draft.ScheduleFrom = "2027-02-04";
            left.Save(store);
            string path = Path.Combine(folder, "monthly.niuma");
            new ArchiveExchange(left, left.Load()).Create(path, "");
            check(ArchiveDocument.Load(ArchiveFile.Read(path), "").Format == 3, "只在草稿设置重复开始日也能防止旧版同步丢失设置");
            store = left.Load();
            store.Notes.Single().Drafts[0] = new TaskDraft();
            new TaskService(store).Add(new[] { new TaskDraft { Text = "补充物品", Repeat = "monthly", ScheduleFrom = "2027-01-31" } }, day, note.Id);
            left.Save(store);
            Sync(right, path);
            draft = right.Load().Notes.Single().Drafts.Single();
            check(draft.ScheduleFrom == "2027-02-04" && draft.Repeat == "weekdays" && draft.Text == "整理物品",
                "重启并同步到另一台电脑，草稿频率和开始日不变");
            Sync(left, path); Sync(right, path);
            var a = left.Load(); var b = right.Load();
            var first = day.AddDays(1);
            var feb = first.AddMonths(1);
            new TaskService(a).Complete(a.PlannerTasks.Single(t => t.Repeat == "monthly"), true, first);
            new TaskService(b).Complete(b.PlannerTasks.Single(t => t.Repeat == "monthly"), true, feb);
            left.Save(a); right.Save(b);
            Sync(left, path); Sync(right, path); Sync(left, path);
            var bytes = ArchiveFile.Read(path);
            Sync(right, path);
            var m = left.Load().PlannerTasks.Single(t => t.Repeat == "monthly");
            check(m.ScheduleFrom == "2027-01-31" && !m.Done && m.CompletedDays.Count == 2 &&
                Planner.DoneOn(m, first) && Planner.DoneOn(m, feb) && Recurrence.Next(m, first) == first.AddMonths(2) &&
                ArchiveJson.Same(m, right.Load().PlannerTasks.Single(t => t.Repeat == "monthly")) &&
                ArchiveFile.Read(path).SequenceEqual(bytes) && File.ReadAllBytes(before).SequenceEqual(original),
                "不同设备勾选不同月份，合并后规则不漂移、任务不重复、迁移备份保留原样");
            string backup = Path.Combine(folder, "backup.niuma");
            new ArchiveExchange(left, left.Load()).Export(backup, "");
            var restore = new Persistence(Path.Combine(folder, "restore"));
            var raw = ArchiveFile.Read(backup);
            new ArchiveExchange(restore, restore.Load()).Restore(backup, raw, "", prompt => true);
            check(ArchiveDocument.Load(raw, "").Format == 3 &&
                ArchiveJson.Same(m, restore.Load().PlannerTasks.Single(t => t.Repeat == "monthly")),
                "仅含月度计划的备份也使用新版格式，还原保留锚定日和历史打卡");
            CustomArchive(folder, check);
            CompletionArchive(folder, check);
        }

        static void CompletionArchive(string folder, Action<bool,string> check)
        {
            var left = new Persistence(Path.Combine(folder, "afterA"));
            var right = new Persistence(Path.Combine(folder, "afterB"));
            var seed = new NoteStore { Version = 14 };
            var note = seed.CreateBlank();
            var start = new DateTime(2026, 12, 27);
            new TaskService(seed).Add(new[] { new TaskDraft { Text = "整理", Repeat = "weekly:2" } }, start, note.Id);
            left.Save(seed);
            var original = File.ReadAllBytes(left.FilePath);
            var a = left.Load();
            var path = Path.Combine(folder, "after.niuma");
            var before = Path.Combine(folder, "afterA", "notes.before-completion-repeat.json");
            check(a.Version == NoteStore.CurrentVersion && File.ReadAllBytes(before).SequenceEqual(original) &&
                a.PlannerTasks.Single().Repeat == "weekly:2", "升级前备份旧版自定义循环，默认仍按固定计划执行");
            new TaskService(a).SetRepeat(a.PlannerTasks.Single(), "after:weekly:2", start, start);
            new ArchiveExchange(left, a).Create(path, "");
            Sync(right, path);
            a = left.Load(); var b = right.Load();
            new TaskService(a).Complete(a.PlannerTasks.Single(), true, start);
            new TaskService(b).Complete(b.PlannerTasks.Single(), true, start.AddDays(2));
            left.Save(a); right.Save(b);
            Sync(left, path); Sync(right, path); Sync(left, path);
            a = left.Load(); b = right.Load();
            var task = a.PlannerTasks.Single();
            var bytes = ArchiveFile.Read(path);
            Sync(right, path);
            check(ArchiveDocument.Load(bytes, "").Format == 5 && task.Repeat == "after:weekly:2" &&
                task.CompletedDays.Count == 2 && Recurrence.Next(task, start) == start.AddDays(16) &&
                Recurrence.Previous(task, start.AddDays(15)) == start && !Planner.HasDayMarker(a, start.AddDays(14), note.Id) &&
                ArchiveJson.Same(task, b.PlannerTasks.Single()) && ArchiveFile.Read(path).SequenceEqual(bytes) &&
                File.ReadAllBytes(before).SequenceEqual(original), "两机离线分别勾选按较晚的日期计算，反复同步不产生额外待办");
            var draft = new NoteStore();
            var blank = draft.CreateBlank();
            draft.Normalize();
            blank.Drafts[0] = new TaskDraft { Text = "更换滤芯", Repeat = "after:monthly" };
            left.Save(draft);
            var backup = Path.Combine(folder, "afterDraft.niuma");
            new ArchiveExchange(left, left.Load()).Export(backup, "");
            var doc = ArchiveDocument.Load(ArchiveFile.Read(backup), "");
            check(doc.Format == 5 && doc.Data.Notes.Single().Drafts.Single().Repeat == "after:monthly",
                "仅有按完成日计算的草稿也使用保护该规则的存档版本");
        }

        static void CustomArchive(string folder, Action<bool,string> check)
        {
            var left = new Persistence(Path.Combine(folder, "customA"));
            var right = new Persistence(Path.Combine(folder, "customB"));
            var seed = new NoteStore { Version = 13 };
            var note = seed.CreateBlank();
            var start = new DateTime(2027, 1, 4);
            new TaskService(seed).Add(new[] { new TaskDraft { Text = "清洁用品", Repeat = "weekly" } }, start, note.Id);
            left.Save(seed);
            var original = File.ReadAllBytes(left.FilePath);
            var a = left.Load();
            var path = Path.Combine(folder, "custom.niuma");
            var before = Path.Combine(folder, "customA", "notes.before-custom-repeat.json");
            check(a.Version == NoteStore.CurrentVersion && File.ReadAllBytes(before).SequenceEqual(original) &&
                a.PlannerTasks.Single().Repeat == "weekly", "载入上一版周计划保留规则并单独备份原数据");
            new ArchiveExchange(left, a).Create(path, "");
            Sync(right, path);
            a = left.Load(); var b = right.Load();
            new TaskService(a).SetRepeat(a.PlannerTasks.Single(), "weekly:2:15", start, start);
            new TaskService(b).Complete(b.PlannerTasks.Single(), true, start);
            left.Save(a); right.Save(b);
            Sync(left, path); Sync(right, path); Sync(left, path);
            var task = left.Load().PlannerTasks.Single();
            var week = ArchiveDocument.Load(ArchiveFile.Read(path), "");
            check(week.Format == 4 && task.Repeat == "weekly:2:15" && Planner.DoneOn(task, start) &&
                Recurrence.Next(task, start) == start.AddDays(4) && ArchiveJson.Same(task, right.Load().PlannerTasks.Single()) &&
                File.ReadAllBytes(before).SequenceEqual(original), "旧周计划跨设备修改为每两周一、五，另一边打卡可同时合并，新存档保护自定义规则");
            b = right.Load();
            new TaskService(b).SetRepeat(b.PlannerTasks.Single(), "daily", start);
            right.Save(b);
            Sync(right, path); Sync(left, path);
            check(ArchiveDocument.Load(ArchiveFile.Read(path), "").Format == 4 &&
                left.Load().PlannerTasks.Single().Repeat == "daily", "改单日循环后保留原存档版本，旧客户端不会重新加入同步");
            var draft = new NoteStore();
            var blank = draft.CreateBlank();
            draft.Normalize();
            blank.Drafts[0] = new TaskDraft { Text = "隔日整理", Repeat = "daily:2" };
            left.Save(draft);
            var backup = Path.Combine(folder, "customDraft.niuma");
            new ArchiveExchange(left, left.Load()).Export(backup, "");
            var doc = ArchiveDocument.Load(ArchiveFile.Read(backup), "");
            check(doc.Format == 4 && doc.Data.Notes.Single().Drafts.Single().Repeat == "daily:2",
                "仅包含自定义循环草稿的备份同样阻止旧客户端读取");
        }
    }
}
