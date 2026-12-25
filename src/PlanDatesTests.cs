using System;
using System.Linq;

namespace LightNote
{
    internal static class PlanDatesTests
    {
        static readonly DateTime Friday = new DateTime(2026, 12, 25, 21, 30, 0);

        static bool Extracts(string raw, string expected, string key)
        {
            string title;
            DateTime due;
            return PlanDates.TryExtract(raw, Friday, out title, out due) &&
                title == expected && Planner.DateKey(due) == key;
        }

        static bool Preserved(string raw)
        {
            string title, badge;
            DateTime due;
            return !PlanDates.TryExtract(raw, Friday, out title, out due, out badge) &&
                title == raw && badge == null && due == default(DateTime);
        }

        static bool Labeled(string raw, string expected, string key, string expectedBadge, DateTime? reference = null)
        {
            string title, badge;
            DateTime due;
            return PlanDates.TryExtract(raw, reference ?? Friday, out title, out due, out badge) &&
                title == expected && Planner.DateKey(due) == key && badge == expectedBadge;
        }

        public static void Run(Action<bool, string> check)
        {
            check(Extracts("1.10号前写完活动方案", "写完活动方案", "2027-01-10") &&
                  Extracts("我计划1.10号前写完活动方案", "写完活动方案", "2027-01-10") &&
                  Extracts("计划1.10号前写完活动方案", "写完活动方案", "2027-01-10") &&
                  Extracts("工作计划，1.10号前", "工作计划", "2027-01-10") &&
                  Extracts("写完活动方案，1.10号前", "写完活动方案", "2027-01-10") &&
                  Extracts("1月10号之前写完活动方案", "写完活动方案", "2027-01-10"),
                  "分阶段任务的总截止支持前置和后置日期，自动跨年");
            check(Extracts("这周日之前完成构思", "完成构思", "2026-12-27") &&
                  Extracts("下周日之前完成初稿", "完成初稿", "2027-01-03") &&
                  Extracts("下下周日之前定稿", "定稿", "2027-01-10") &&
                  Extracts("下下周之前修改", "修改", "2027-01-03") &&
                  Extracts("修改，下周之前", "修改", "2026-12-27"),
                  "阶段日期区分本周日、下周日、下下周日和下一周开始之前");
            check(Extracts("这周日之前写完 2.5 万字，核查 v1.10", "写完 2.5 万字，核查 v1.10", "2026-12-27") &&
                  Extracts("1.10号前核查 2 篇中文核心期刊", "核查 2 篇中文核心期刊", "2027-01-10") &&
                  new[] { "修复 v1.10", "v1.10号前确认", "版本号 1.10 前测试", "目标不低于 1.10", "完成2.5万字" }.All(Preserved),
                  "阶段标题保留版本、指标和数量，不把小数当日期");
            check(Extracts("六月中旬，里程碑7验收", "里程碑7验收", "2027-06-15") &&
                Extracts("四月前，里程碑7的手册", "里程碑7的手册", "2027-03-31") &&
                Extracts("里程碑7的手册，4月份之前", "里程碑7的手册", "2027-03-31") &&
                Extracts("下月上旬完成复核", "完成复核", "2027-01-05") &&
                Extracts("完成审查，6月份下旬", "完成审查", "2027-06-25") &&
                Extracts("六月中旬完成", "完成", "2027-06-15"),
                "阶段和总任务共用上中下旬日期，月份前取上个月末，并保留里程碑文字");
            check(Labeled("明年中秋之前核对物料表", "核对物料表", "2027-09-14", "中秋前") &&
                  Labeled("明年中秋节之前，交付材料", "交付材料", "2027-09-14", "中秋节前") &&
                  Labeled("下一个中秋当天核对进度", "核对进度", "2027-09-15", "中秋") &&
                  Labeled("下个中秋前提交", "提交", "2027-09-14", "中秋前") &&
                  Labeled("下一个中秋开会", "开会", "2027-09-15", "中秋", new DateTime(2026, 9, 25)) &&
                  Labeled("明年中秋前往会场", "前往会场", "2027-09-15", "中秋"),
                  "分阶段任务识别中秋当天和节前的不同日期，保留节日角标和前往等动词");
            check(new[] { "儿童节", "六一", "六一节", "六一儿童节", "国际儿童节", "六一国际儿童节" }.All(name =>
                      Labeled(name + "前给各组发通知", "给各组发通知", "2027-05-31", "儿童节前", new DateTime(2026, 12, 26)) &&
                      Labeled("明年" + name + "当天，组织活动", "组织活动", "2027-06-01", "儿童节") &&
                      Labeled("交稿，" + name + "之前", "交稿", "2027-05-31", "儿童节前")),
                  "儿童节、六一及完整名称识别为同一个节日，日期前置后置均保留任务正文");
            check(Labeled("儿童节前提交", "提交", "2027-05-31", "儿童节前", new DateTime(2027, 5, 31)) &&
                  Labeled("儿童节前提交", "提交", "2028-05-31", "儿童节前", new DateTime(2027, 6, 1)) &&
                  Labeled("下个六一开会", "开会", "2028-06-01", "儿童节", new DateTime(2027, 6, 1)) &&
                  Labeled("儿童节当天发布", "发布", "2027-06-01", "儿童节", new DateTime(2027, 6, 1)) &&
                  Labeled("儿童节前往展厅", "前往展厅", "2027-06-01", "儿童节") &&
                  Labeled("2028年儿童节 以前整理资料", "整理资料", "2028-05-31", "儿童节前"),
                  "分清儿童节前、当天、下一个节日和指定年份，跨年不生成逾期日");
            check(new[] { "儿童节之后提交", "儿童节前后提交", "去年六一的记录", "今年儿童节开会", "每年儿童节前准备",
                          "儿童节或教师节交稿", "六一班报名", "整理第六十一条", "儿童节前" }.All(Preserved),
                  "范围、过去、重复、多个日期、班级、序号和只有节日的输入不误填");
            check(Labeled("春节前整理材料", "整理材料", "2027-02-05", "春节前") &&
                  Labeled("准备材料，尽量年前", "准备材料", "2027-02-05", "春节前") &&
                  Labeled("明年劳动节前提交", "提交", "2027-04-30", "劳动节前") &&
                  Labeled("国庆前更新材料", "更新材料", "2027-09-30", "国庆前") &&
                  Labeled("元旦前交稿", "交稿", "2026-12-31", "元旦前") &&
                  Labeled("明年年末验收", "验收", "2027-12-31", "年末"),
                  "农历、公历、年末节点均可用于总任务和阶段的日期与角标");
            check(Labeled("里程碑7（1月10日）前，完成展区布置", "里程碑7前，完成展区布置", "2027-01-10", null) &&
                  Labeled("中秋之前，里程碑7验收", "里程碑7验收", "2027-09-14", "中秋前") &&
                  Labeled("明年中秋前，里程碑7，完成展区布置", "里程碑7，完成展区布置", "2027-09-14", "中秋前"),
                  "节日与项目节点同句时，节日进入日期角标而里程碑仍在正文");
            check(new[] { "今年中秋前提交", "去年中秋节验收", "明年中秋后提交", "中秋前后整理", "中秋节左右提交",
                          "明年中秋之前", "明年中秋或国庆前交稿", "下个中秋和元旦提交", "中秋前复核，1月5日提交",
                          "上一个中秋的记录", "中秋后或元旦前提交" }.All(Preserved),
                  "过期、时间范围、多个日期或没有正文的节日表达不得自动填入日期");
            check(new[] { "  完成构思  ", "1.10号前", "这周日", "1.10号前完成，1.12号前汇报", "六月中旬或下旬完成", "四月前后的安排", "四月前的记录", "三个月前完成",
                          "周六或周日汇报", "2.30号前修改", "这周一前完成", "2026年1月10日提交", "明天起草\n后天校对",
                          "明晚开会", "1.10号前后碰面", "1.10号前往会场" }.All(Preserved),
                  "不把过去、无效或含糊的日期写入阶段，不丢失任务节点和原文");
        }
    }
}
