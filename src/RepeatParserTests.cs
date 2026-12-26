using System;
using System.Linq;

namespace LightNote
{
    internal static class RepeatParserTests
    {
        internal static void Run(Action<bool, string> check)
        {
            var store = new NoteStore();
            var day = new DateTime(2027, 1, 29);
            Func<TaskDraft, TaskDraft> read = d =>
                TaskRecognition.Prepare(InputWorkflow.Read(d, store, null, day).Source(d), day, null);
            Func<string, TaskDraft> parse = s => read(new TaskDraft { Text = s });
            var input = new TaskDraft { Text = "新建猫咪日常项目，明天开始，每隔一个月换一次猫砂。" };
            var flow = InputWorkflow.Read(input, store, null, day);
            var litter = flow.Source(input);
            check(flow.Error == null && flow.CreatesProject && flow.Intent.ProjectName == "猫咪日常" &&
                litter.Text == "换一次猫砂" && litter.Repeat == "monthly" && litter.ScheduleFrom == "2027-01-30" &&
                litter.OriginalText == input.Text && litter.DueOn == null && !store.Projects.Any(),
                "同一句识别新项目、明天开始和按月重复，确认前不写项目");
            input.Text = "新建猫咪日常项目，明天开始，每隔两周换一次猫砂。";
            flow = InputWorkflow.Read(input, store, null, day);
            litter = flow.Source(input);
            check(flow.Error == null && !flow.UnsupportedRepeat && flow.CreatesProject && flow.Intent.ProjectName == "猫咪日常" &&
                litter.Text == "换一次猫砂" && litter.Repeat == "weekly:2" && litter.ScheduleFrom == "2027-01-30" &&
                litter.OriginalText == input.Text && litter.DueOn == null && !store.Projects.Any(),
                "双周任务保留项目、原文、开始日和动作中的次数");
            var rolling = parse("明天开始，每两周换猫砂，从实际完成日算");
            check(rolling.Text == "换猫砂" && rolling.Repeat == "after:weekly:2" && rolling.ScheduleFrom == "2027-01-30" &&
                rolling.DueOn == null && rolling.OriginalText == "明天开始，每两周换猫砂，从实际完成日算",
                "完成日决定后续间隔，首次执行日和原文独立保留");
            check(new[] { "每隔两周换一次猫砂，按完成日算", "换完后每隔两周换一次猫砂", "每隔两周换一次猫砂（按完成日算）",
                "每隔两周换一次猫砂，下次从我实际完成的日期开始算", "每隔两周换一次猫砂，按完成日",
                "按实际完成日起算，每隔两周换一次猫砂", "换一次猫砂，每隔两周一次，按完成日期计算" }
                .All(s => parse(s).Repeat == "after:weekly:2" && parse(s).Text == "换一次猫砂" && parse(s).OriginalText == s),
                "明确的完成日起算说明可在周期前或句尾，次数属于动作");
            check(parse("每3天检查，按完成日算").Repeat == "after:daily:3" &&
                parse("每月清理，按完成日算").Repeat == "after:monthly" &&
                parse("每年复检，按完成日算").Repeat == "after:yearly" &&
                read(new TaskDraft { Text = "每两周换砂，按完成日算", Repeat = "weekly:2" }).Repeat == "weekly:2",
                "按完成日适用于单一间隔，手选固定周期优先");
            check(parse("每隔两周按完成日算工资").Text == "按完成日算工资" &&
                parse("每隔两周按完成日算工资").Repeat == "weekly:2" &&
                parse("每隔两周换完后清洗猫砂盆").Text == "换完后清洗猫砂盆" &&
                parse("每隔两周换猫砂，不按完成日算").Repeat == "weekly:2" && parse("按完成日算工资").Repeat == null,
                "没有单独的起算说明时，完成日及完成后的动作都是正文");
            check(new[] { "每周一、周五洗碗，按完成日算", "每周一洗碗，从实际完成日算", "工作日检查，按完成日算",
                "每月15日清点，按完成日算", "每年1月12日检查，按完成日算" }
                .All(s => InputWorkflow.Read(new TaskDraft { Text = s }, store, null, day).UnsupportedRepeat &&
                    parse(s).Text == s && parse(s).DueOn == null && parse(s).Repeat == null),
                "固定执行日与按完成日冲突时保留全文并提示，不能删掉星期或变成截止日");
            check(parse("每天加猫粮，洗猫碗").Text == "加猫粮，洗猫碗" && parse("每日换水").Repeat == "daily" &&
                parse("清洗猫碗，每天重复").Repeat == "daily" && parse("洗猫碗（每天）").Text == "洗猫碗",
                "每天重复保留完整动作，支持频率在前或在后");
            check(new[] { "工作日", "每工作日", "每个工作日", "周一至周五", "周一到周五", "每周一到周五" }
                .All(s => parse(s + "清理饮水机").Repeat == "weekdays" && parse(s + "清理饮水机").Text == "清理饮水机"),
                "常用工作日及星期范围写法映射为周一至周五");
            check(parse("每周日称重").ScheduleFrom == "2027-01-31" &&
                parse("从下周一开始，每星期五剪指甲").ScheduleFrom == "2027-02-05" &&
                parse("周末打扫，每周一次").Repeat == "weekly" && parse("每周一次清理").ScheduleFrom == null,
                "每周指定星期时从下一次开始，每周一次不误认为周一");
            check(new[] { "每周一三五", "每周一、三、五", "每周1、3、5", "每星期一、星期三、星期五", "每周五、周一和周三" }
                .All(s => parse(s + "洗猫碗").Repeat == "weekly:1:135" && parse(s + "洗猫碗").Text == "洗猫碗"),
                "一周多次支持连写、分隔符、数字和不同顺序");
            check(parse("每周一、周五洗猫碗").Repeat == "weekly:1:15" &&
                parse("每周一和每周五洗猫碗").Repeat == "weekly:1:15" &&
                parse("每周二和周四清理").Repeat == "weekly:1:24" &&
                parse("每周末清理").Repeat == "weekly:1:67" && parse("每周六日清理").Repeat == "weekly:1:67" &&
                parse("每周一二三四五清理").Repeat == "weekdays" && parse("每周三喂猫").Repeat == "weekly" &&
                parse("每周一、周五洗猫碗").ScheduleFrom == null, "每周多选日期跟随参考日，工作日和单周几兼容原规则");
            check(parse("每周五一次体检").ScheduleFrom == "2027-01-29" && parse("每周一次性采购").Text == "一次性采购" &&
                parse("每周12点洗猫碗").Text == "12点洗猫碗" && parse("每周7点洗猫碗").ScheduleFrom == null &&
                parse("每 3 天 1 次清理").Text == "清理", "保留动作中的次数和时刻，不把钟点当作星期");
            var biweekly = parse("明天开始，每两周的周一、周五洗一次猫碗（小组A7）");
            check(biweekly.Repeat == "weekly:2:15" && biweekly.ScheduleFrom == "2027-01-30" &&
                biweekly.Text == "洗一次猫碗" && MemoTag.Recognized(biweekly.Insight).Single().Text == "小组A7" &&
                biweekly.OriginalText == "明天开始，每两周的周一、周五洗一次猫碗（小组A7）",
                "隔周多选保留用户的实际起始日、动作次数、节点和原文");
            check(parse("每隔1周清理").Repeat == "weekly" && parse("每隔2周换两次猫砂").Text == "换两次猫砂" &&
                parse("换猫砂，每隔两周一次").Repeat == "weekly:2" && parse("每隔两个月复核").Repeat == "monthly:2" &&
                parse("每3天冲洗").Repeat == "daily:3" && parse("每隔二十一天称重").Repeat == "daily:21" &&
                parse("每隔一百零三天复核").Repeat == "daily:103" && parse("每999天复核").Repeat == "daily:999",
                "每隔若干日、周、月可用中文和数字，保留正文中的次数");
            check(parse("每年复核").Repeat == "yearly" && parse("每年1月12日检查").ScheduleFrom == "2028-01-12" &&
                parse("每年1月12日前打疫苗").Text == "打疫苗" && parse("每年一月十二日之前打疫苗").Text == "打疫苗" &&
                parse("每年2月29日复查").ScheduleFrom == "2028-02-29" &&
                parse("每两年五月二十一日复查").Repeat == "yearly:2" &&
                parse("每两年五月二十一日复查").ScheduleFrom == "2027-05-21",
                "年度任务锚定下一次有效的月日，含闰日和跨年");
            check(parse("每个月15号，检查存粮").ScheduleFrom == "2027-02-15" &&
                parse("每月 15 号清点").ScheduleFrom == "2027-02-15" &&
                parse("每隔 1 个月换砂").Repeat == "monthly" &&
                parse("每月三十一日换砂").ScheduleFrom == "2027-01-31" &&
                parse("每月月初检查").ScheduleFrom == "2027-02-01" && parse("按月换猫砂").Repeat == "monthly" &&
                parse("换猫砂，每月一次，从2月6日起").ScheduleFrom == "2027-02-06",
                "按月支持指定日、月初及后置开始日期");
            check(parse("从2027-02-08起每日添水").ScheduleFrom == "2027-02-08" &&
                parse("每一天，从明日起清洗猫碗").Text == "清洗猫碗" &&
                parse("明天每周换滤芯").ScheduleFrom == "2027-01-30",
                "明确的开始时间独立于重复方式，沿用任务日历解析");
            var once = parse("2月6日之前打疫苗");
            check(once.Repeat == null && once.ScheduleFrom == null && once.DueOn == "2027-02-06" &&
                once.Text == "打疫苗", "一次性截止日不产生重复");
            check(new[] { "整理每天的用量", "每日的流量", "工作日志", "统计工作日", "每月末清点",
                "每周三次打扫", "每天喂猫，每周洗碗", "每月32号清点", "每天", "不用每天换砂", "每个月月底清点" }
                .All(s => parse(s).Repeat == null), "不支持的频率、名词、多个周期和无动作的短语不自动套用重复");
            check(new[] { "每月月底检查", "每隔半个月清理", "明天开始，每隔1000个月换滤芯", "每零天洗澡", "每天添粮，每周清理",
                "每周三次打扫", "每周两次打扫", "每年二月三十日检查", "每年13月2日洗碗", "每年春节前寄养",
                "每月1、15号换猫砂", "每隔两个工作日复核" }
                .All(s => InputWorkflow.Read(new TaskDraft { Text = s }, store, null, day).UnsupportedRepeat &&
                    parse(s).Text == s && parse(s).DueOn == null && parse(s).Repeat == null) &&
                !InputWorkflow.Read(new TaskDraft { Text = "统计每月的用量" }, store, null, day).UnsupportedRepeat,
                "不完整支持的循环提示核对，不截取其中一个日期作为一次截止日");
            var manual = read(new TaskDraft { Text = "明天开始，每月换猫砂", Repeat = "weekly", ScheduleFrom = "2027-02-03" });
            check(manual.Text == "换猫砂" && manual.Repeat == "weekly" && manual.ScheduleFrom == "2027-02-03" &&
                read(new TaskDraft { Text = "每天洗碗", NoAutoDate = true }).Repeat == null &&
                read(new TaskDraft { Text = "每周洗碗", DueOn = "2027-01-31" }).Repeat == null,
                "手动起始日、频率、取消重复和手选截止日优先");
            var tagged = parse("每天核对清单（小组A7）");
            check(tagged.Text == "核对清单" && MemoTag.Recognized(tagged.Insight).Single().Text == "小组A7" &&
                tagged.OriginalText == "每天核对清单（小组A7）", "循环保留节点与原文");
        }
    }
}
