using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    internal static partial class ExperienceTests
    {
        internal static void PlanFlow(string root, Action<bool, string> check)
        {
            var day = new DateTime(2026, 12, 25);
            var file = new Persistence(Path.Combine(root, "stage-ui"));
            var store = new NoteStore { Projects = Project.Samples() };
            var note = new Note { Width = 344, Height = 300, Markdown = "保留笔记" };
            store.Notes.Add(note);
            var controller = new Controller(Application.Current, store, file, null, false, day);
            var window = controller.GetWindow(note);
            try
            {
                var view = (FrameworkElement)window.Content;
                var bounds = new Rect(0, 0, 344, 300);
                Action layout = delegate { view.Measure(bounds.Size); view.Arrange(bounds); view.UpdateLayout(); };
                Func<string, TextBox> field = name => Named<TextBox>(view, name);
                Func<string, Button> button = name => Named<Button>(view, name);
                Action<string> click = delegate(string name)
                {
                    layout(); var b = button(name);
                    if (!b.IsEnabled) throw new InvalidOperationException(name);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                };
                Func<FrameworkElement, Rect> rect = el => el.TransformToAncestor(view).TransformBounds(new Rect(el.RenderSize));
                Action<string> tick = delegate(string name)
                {
                    var box = Named<CheckBox>(view, name);
                    if (!box.IsEnabled) throw new InvalidOperationException(name);
                    box.IsChecked = box.IsChecked != true; layout();
                };
                window.ShowTasks(day); layout();
                check(!Visible<Button>(view).Any(b => new[] { "随手记", "日志", "批量添加", "再加一行" }.Contains(AutomationProperties.GetName(b))) &&
                    button("笔记").IsEnabled && button("分阶段任务").IsEnabled, "首页只展示任务和笔记，以分阶段任务替代批量入口");
                window.SetSaveStatus(false, false); layout();
                var pending = Visible<TextBlock>(view).Single(t => t.Text == "保存中…");
                var gray = ((SolidColorBrush)pending.Foreground).Color;
                window.SetSaveStatus(true, false); layout();
                var icon = Named<Border>(view, "已保存");
                var mark = ((SolidColorBrush)Visible<System.Windows.Shapes.Path>(icon).Single().Stroke).Color;
                check(Math.Abs(gray.R - gray.G) < 12 && mark.G > mark.R && mark.G > mark.B && bounds.Contains(rect(icon)),
                    "窄窗口下保存中显示灰色，写盘成功显示绿色对勾");
                click("笔记"); window.ShowTasks(day.AddDays(2)); click("任务"); window.ShowTasks(day); click("笔记");
                check(note.Markdown == "保留笔记" && store.Notes.Count == 1 && window.OpenArchive == null,
                    "跨天打开同一笔记，不创建额外的日志页");
                click("任务");
                field("新增任务 1").Text = "1.10号前写完活动方案"; click("分阶段任务");
                check(field("总任务").Text == "写完活动方案" && button("总截止日").Content.ToString().Contains("1.10") &&
                    bounds.Contains(rect(button("保存分阶段任务"))) && bounds.Contains(rect(button("添加阶段"))),
                    "最小便签可带入未提交的任务和跨年截止日期，保存与加阶段均可见");
                click("计划所属项目"); click("调研");
                field("阶段名称 1").Text = "这周日之前完成构思";
                field("阶段名称 2").Text = "下周日之前完成初稿";
                click("添加阶段");
                field("阶段名称 3").Text = "1.11号前定稿"; click("保存分阶段任务");
                check(store.PlannerTasks.Count == 0 && Visible<TextBlock>(view).Any(t => t.Text.Contains("晚于总截止")) &&
                    note.Drafts.Single().Text == "1.10号前写完活动方案", "阶段超出总截止时提示行号，并保留原草稿");
                click("阶段截止日 3"); click("关闭日期选择");
                check(field("阶段名称 2").Text == "完成初稿" && field("阶段名称 3").Text == "定稿", "关闭日历后保留阶段编辑内容和日期");
                click("阶段截止日 3"); field("输入日期").Text = "2027-01-10"; click("确认输入的日期"); click("保存分阶段任务");
                var task = store.PlannerTasks.Single();
                var board = Visible<PlannerBoard>(view).Single();
                check(task.DueOn == "2027-01-10" && task.ProjectId == store.Projects.Single(p => p.Name == "调研").Id &&
                    task.Stages.Select(s => s.DueOn).SequenceEqual(new[] { "2026-12-27","2027-01-03","2027-01-10" }) &&
                    board.EarliestLabel == "最早 12.27" && board.PendingCount == 1 && note.Drafts.Single().Text == "" &&
                    file.Load().PlannerTasks.Single().Stages.Count == 3, "计划只算一条待办，按第一阶段定位，三个阶段与总任务一次保存");
                var toggle = button("收起阶段：写完活动方案");
                var stage = Named<CheckBox>(view, "完成阶段：完成构思");
                var stageDate = rect(button("修改阶段日期：完成构思"));
                var totalDate = rect(button("总截止日 2027-01-10 · 编辑阶段：写完活动方案"));
                check(stageDate.Right <= rect(stage).Left && totalDate.Right <= rect(toggle).Left &&
                    Math.Abs(rect(stage).Left - rect(toggle).Left) < 1 && Math.Abs(totalDate.Right - stageDate.Right) < 1 &&
                    bounds.Contains(rect(toggle)), "阶段的完成框与总任务的折叠按钮同列，两级日期右对齐");
                Func<int> countSteps = () => Visible<CheckBox>(view).Count(c => AutomationProperties.GetAutomationId(c) == "StageCompletion");
                check(countSteps() == 3 && !Visible<CheckBox>(view).Any(c => AutomationProperties.GetAutomationId(c) == "TaskCompletion"),
                    "新建计划默认展示全部阶段，不显示总任务完成框");
                click("收起阶段：写完活动方案");
                check(countSteps() == 0 && Visible<TextBlock>(view).Any(t => t.Text == "0/3"), "收起后仍能看到阶段进度");
                click("展开阶段：写完活动方案");
                tick("完成阶段：完成构思");
                check(board.EarliestLabel == "最早 1.3" && task.NextStage.Text == "完成初稿" && !task.Done, "勾选当前阶段即切换到初稿并更新待办日期");
                check(countSteps() == 3 && Visible<TextBlock>(view).Any(t => t.Text == "1/3"), "切换阶段后继续展开并更新进度");
                check(Visible<TextBlock>(view).Any(t => t.Text == "完成构思" && IsStruck(t)) &&
                    Visible<TextBlock>(view).Any(t => t.Text == "完成初稿" && !IsStruck(t)),
                    "只划掉已勾选的阶段，后续阶段保持正常");
                click("修改阶段日期：完成初稿"); click("关闭日期选择");
                field("阶段名称 2").Text = "不保存的修改"; click("关闭分阶段任务"); click("放弃计划更改");
                check(task.Stages[1].Text == "完成初稿" && task.Stages[0].Done, "编辑阶段后放弃修改，原内容和完成状态保持不变");
                tick("完成阶段：完成初稿"); tick("完成阶段：定稿");
                check(task.NextStage == null && task.Done && board.PendingCount == 0 &&
                    controller.Tasks.CompletionMessageFor(note.Id).Contains("已完成全部阶段"), "勾选最后阶段自动完成计划");
                click("撤销上次完成或删除");
                check(!task.Done && task.NextStage.Text == "定稿" &&
                    task.Stages.Count(s => s.Done) == 2 && board.PendingCount == 1, "撤销仅恢复最后一次勾选及总任务状态");
                tick("完成阶段：定稿");
                board.Reveal(task); layout(); tick("取消完成阶段：完成构思");
                check(!task.Done && !task.Stages[0].Done && task.Stages[2].Done && board.EarliestLabel == "最早 12.27",
                    "已完成中取消任一阶段后，恢复对应日期和进度");
                check(Visible<TextBlock>(view).Any(t => t.Text == "完成构思" && !IsStruck(t)) &&
                    Visible<TextBlock>(view).Any(t => t.Text == "定稿" && IsStruck(t)), "取消单个阶段的勾选仅移除对应删除线");
                click("分阶段任务");
                var data = new DataObject(DataFormats.UnicodeText, "1.10号前上交材料\r\n这周日之前整理清单\n下周日之前复核内容");
                field("总任务").RaiseEvent(new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText)); layout();
                check(field("总任务").Text == "上交材料" && field("阶段名称 1").Text == "整理清单" &&
                    field("阶段名称 2").Text == "复核内容", "粘贴整段计划，首行作为总任务，后续各行拆成阶段");
                window.ShowNotes(); layout();
                check(note.View == "tasks" && button("继续编辑计划").IsEnabled && field("总任务").Text == "上交材料",
                    "从托盘切换笔记也不会静默丢掉未保存的阶段");
                click("继续编辑计划"); click("保存分阶段任务");
                var ordinary = controller.Tasks.Add(new[] { new TaskDraft { Text = "准备材料" } }, day, note.Id).Single();
                layout();
                window.TaskMenu(ordinary, Named<CheckBox>(view, "完成：准备材料"), new Point(48, 36)); layout();
                Rect split = rect(button("拆为分阶段任务"));
                check(bounds.Contains(split) && split.Left >= 44 && split.Left < 70,
                    "从任务标题右击时菜单跟随鼠标，完成框右移不改变弹出位置");
                click("拆为分阶段任务");
                check((string)button("保存分阶段任务").Content == "保存阶段" &&
                    Visible<TextBlock>(view).Any(t => t.Text == "拆分任务"), "拆分原任务时清楚标明原位保存");
                field("阶段名称 1").Text = "下周日之前准备附件"; field("总任务").Text = "1.10号前准备材料";
                click("保存分阶段任务");
                check(store.PlannerTasks.Count == 3 && ordinary.HasStages && ordinary.DueOn == "2027-01-10" &&
                    ordinary.NextStage.Text == "准备附件", "已有任务可原位拆分成阶段，空白行自动忽略，不生成重复任务");

                // Exercise the same mix of typed and hand-picked dates as the reported
                // failure. Do not open either inferred date before pressing Create.
                const string review = "六月中旬，里程碑7验收";
                const string docs = "四月前，里程碑7的手册";
                string prototype = store.Projects.Single(p => p.Name == "原型").Id;
                click("分阶段任务"); click("计划所属项目"); click("原型");
                field("总任务").Text = review;
                field("阶段名称 1").Text = "里程碑7的样件";
                click("阶段截止日 1"); field("输入日期").Text = "2027-02-05"; click("确认输入的日期");
                field("阶段名称 2").Text = docs; layout();
                check(button("总截止日").Content.ToString().Contains("6.15") &&
                    button("阶段截止日 2").Content.ToString().Contains("3.31"),
                    "总任务六月中旬、阶段四月前，创建前分别预览下一年的 6.15 和 3.31");
                click("保存分阶段任务");
                var plan = store.PlannerTasks.SingleOrDefault(t => t.ProjectId == prototype);
                check(plan != null && plan.Text == "里程碑7验收" && plan.DueOn == "2027-06-15" &&
                    plan.Stages.Select(s => s.Text).SequenceEqual(new[] { "里程碑7的样件", "里程碑7的手册" }) &&
                    plan.Stages.Select(s => s.DueOn).SequenceEqual(new[] { "2027-02-05", "2027-03-31" }) &&
                    !Visible<PlanEditor>(view).Any(), "直接创建原型计划，保留手选的样件截止日和三个名称中的里程碑编号");
                window.FilterProjects(prototype); layout();
                tick("完成阶段：里程碑7的样件");
                controller.Flush();
                var reloaded = file.Load().PlannerTasks.Single(t => t.Id == plan.Id);
                check(reloaded.ProjectId == prototype && reloaded.Text == plan.Text && reloaded.DueOn == "2027-06-15" &&
                    reloaded.Stages[0].Done && reloaded.Stages[0].Text == "里程碑7的样件" &&
                    reloaded.Stages[0].DueOn == "2027-02-05" && reloaded.NextStage.Text == "里程碑7的手册" &&
                    reloaded.NextStage.DueOn == "2027-03-31" && board.EarliestLabel == "最早 3.31",
                    "重读文件保留原型项目、总截止日和各阶段进度，下一步定位到 3.31");

                window.EditPlan(plan); layout();
                field("总任务").Text = review; field("阶段名称 2").Text = docs;
                click("总截止日"); bool matched = field("输入日期").Text == "2027-06-15"; click("关闭日期选择");
                click("阶段截止日 2"); matched &= field("输入日期").Text == "2027-03-31"; click("关闭日期选择");
                check(matched && button("总截止日").Content.ToString().Contains("6.15") &&
                    button("阶段截止日 2").Content.ToString().Contains("3.31"),
                    "编辑计划时日历定位到识别结果，关闭日历不会清空总截止日和阶段日期");
                click("总截止日"); field("输入日期").Text = "2027-06-18"; click("确认输入的日期");
                click("阶段截止日 2"); field("输入日期").Text = "2027-03-29"; click("确认输入的日期");
                click("保存分阶段任务");
                reloaded = file.Load().PlannerTasks.Single(t => t.ProjectId == prototype);
                check(reloaded.Id == plan.Id && reloaded.DueOn == "2027-06-18" && reloaded.NextStage.DueOn == "2027-03-29" &&
                    reloaded.NextStage.Text == "里程碑7的手册" && reloaded.Stages[0].Done && reloaded.Stages[0].DueOn == "2027-02-05",
                    "手动改期覆盖自动识别日期，原任务、名称和已完成的样件阶段保持不变");
                check(reloaded.OriginalText == review && reloaded.NextStage.OriginalText == docs,
                    "去掉日期前缀后仍能查阅总任务和阶段的原始输入");
                window.EditPlan(plan); layout(); click("移除阶段 2"); click("保存分阶段任务");
                check(plan.Done && plan.Stages.Count == 1 && board.PendingCount == 0 &&
                    Visible<TextBlock>(view).Any(t => t.Text.StartsWith("全部阶段已完成")) &&
                    !Visible<TextBlock>(view).Any(t => t.Text.Contains("周一显示")),
                    "移除唯一未完成阶段后，编辑页确认计划已完成，不会提示周一重复");
                var old = controller.Tasks.SavePlan(null, review, new DateTime(2027, 6, 15), prototype,
                    new System.Collections.Generic.List<PlanStage> { new PlanStage { Text = docs, DueOn = "2027-03-31" } }, day, note.Id);
                window.EditPlan(old); layout();
                check(field("总任务").Text == "里程碑7验收" && field("阶段名称 1").Text == "里程碑7的手册" &&
                    old.Text == review && old.NextStage.Text == docs, "旧版已手动补齐日期的计划仅在确认保存后去除重复的日期前缀");
                click("保存分阶段任务");
                check(old.OriginalText == review && old.NextStage.OriginalText == docs && old.DueOn == "2027-06-15" &&
                    old.NextStage.DueOn == "2027-03-31", "更新旧计划保留原始表述和日期");
                window.EditPlan(old); layout();
                click("阶段截止日 1"); field("输入日期").Text = "2027-03-20"; click("确认输入的日期");
                field("阶段名称 1").Text = docs;
                click("保存分阶段任务");
                check(old.NextStage.DueOn == "2027-03-20" && old.NextStage.Text == docs,
                    "手选日期后再次输入含其他日期的内容，不悄悄替换已选日期");

                // Reproduce the date conflict in the smallest supported window. The
                // holiday is typed last, with no focus change to trigger validation.
                window.FilterProjects(Project.Unclassified); layout();
                var beforeHoliday = store.PlannerTasks.Count;
                const string holidayText = "明年中秋之前提交材料";
                Action<string, string> pickDay = delegate(string name, string value)
                {
                    click(name); field("输入日期").Text = value; click("确认输入的日期");
                };
                Func<TextBlock> conflict = () => Visible<TextBlock>(view)
                    .FirstOrDefault(t => AutomationProperties.GetAutomationId(t) == "PlanConflict" && t.Text.Contains("晚于总截止"));
                click("分阶段任务");
                field("总任务").Text = "准备评审"; pickDay("总截止日", "2027-07-31");
                field("阶段名称 1").Text = "整理资料"; pickDay("阶段截止日 1", "2027-02-28");
                field("阶段名称 2").Text = "完成初稿"; pickDay("阶段截止日 2", "2027-04-30");
                click("添加阶段"); field("阶段名称 3").Text = holidayText; layout();
                var warning = conflict();
                check(button("阶段截止日 3").Content.ToString().Contains("9.14") &&
                    warning != null && warning.ActualHeight > 0 && bounds.Contains(rect(warning)) &&
                    bounds.Contains(rect(button("延后总截止日"))) && bounds.Contains(rect(button("保存分阶段任务"))),
                    "输入明年中秋之前即预览 9.14，最小窗口中冲突提示、延后和保存按钮均可见");
                if (button("保存分阶段任务").IsEnabled) click("保存分阶段任务");
                check(store.PlannerTasks.Count == beforeHoliday && file.Load().PlannerTasks.Count == beforeHoliday &&
                    conflict() != null && button("总截止日").Content.ToString().Contains("7.31") &&
                    field("阶段名称 3").Text.Contains("提交材料"),
                    "冲突时保留 7.31 总截止日和待编辑的阶段，不生成错误计划");
                click("延后总截止日");
                check(conflict() == null && button("总截止日").Content.ToString().Contains("9.14") &&
                    store.PlannerTasks.Count == beforeHoliday && file.Load().PlannerTasks.Count == beforeHoliday,
                    "主动延后总截止日到最后阶段，冲突消失且仍待用户确认保存");
                click("保存分阶段任务");
                var holiday = store.PlannerTasks.Single(t => t.Text == "准备评审");
                var savedHoliday = file.Load().PlannerTasks.Single(t => t.Id == holiday.Id);
                check(savedHoliday.ProjectId == null && savedHoliday.DueOn == "2027-09-14" &&
                    savedHoliday.Stages.Select(s => s.DueOn).SequenceEqual(new[] { "2027-02-28", "2027-04-30", "2027-09-14" }) &&
                    savedHoliday.Stages[2].Text == "提交材料" && savedHoliday.Stages[2].DateLabel == "中秋前" &&
                    savedHoliday.Stages[2].OriginalText == holidayText,
                    "保存重读后保留未分类项目、三个阶段日期、中秋前角标和原句");
                window.EditPlan(holiday); layout();
                pickDay("总截止日", "2027-07-31");
                bool hadConflict = conflict() != null;
                pickDay("阶段截止日 3", "2027-07-15");
                check(hadConflict && conflict() == null && button("总截止日").Content.ToString().Contains("7.31") &&
                    button("阶段截止日 3").Content.ToString().Contains("7.15") && holiday.DueOn == "2027-09-14",
                    "也可只提前阶段日期解决冲突，确认前不覆盖已保存的任务");
                click("保存分阶段任务");
                var revisedHoliday = file.Load().PlannerTasks.Single(t => t.Id == holiday.Id);
                check(revisedHoliday.DueOn == "2027-07-31" && revisedHoliday.Stages[2].DueOn == "2027-07-15" &&
                    String.IsNullOrEmpty(revisedHoliday.Stages[2].DateLabel) &&
                    revisedHoliday.Stages[2].OriginalText == holidayText && revisedHoliday.Stages[2].Text == "提交材料",
                    "手选其他日期后清除不再对应的中秋前角标，保留阶段名及原始输入");
                click("分阶段任务");
                field("总任务").Text = "明年中秋之前，里程碑7验收";
                field("阶段名称 1").Text = "春节前准备材料"; layout();
                check(Visible<Border>(view).Any(b => AutomationProperties.GetName(b) == "重要节点 中秋前") &&
                    Visible<Border>(view).Any(b => AutomationProperties.GetName(b) == "重要节点 春节前") &&
                    button("总截止日").Content.ToString().Contains("9.14") && button("阶段截止日 1").Content.ToString().Contains("2.5"),
                    "总任务和阶段识别不同节日，编辑时同步显示两个角标与实际日期");
                click("保存分阶段任务");
                var festival = store.PlannerTasks.Single(t => t.ProjectId == null && t.Text == "里程碑7验收");
                var persisted = file.Load().PlannerTasks.Single(t => t.Id == festival.Id);
                check(persisted.DateLabel == "中秋前" && persisted.DueOn == "2027-09-14" &&
                    persisted.NextStage.DateLabel == "春节前" && persisted.NextStage.DueOn == "2027-02-05" &&
                    persisted.OriginalText == "明年中秋之前，里程碑7验收",
                    "总任务与阶段角标可重读，里程碑编号留在标题中，原句仍保留");
                window.EditPlan(festival); layout();
                pickDay("总截止日", "2027-06-30"); click("保存分阶段任务");
                check(festival.DateLabel == null && festival.NextStage.DateLabel == "春节前" &&
                    festival.DueOn == "2027-06-30" && festival.NextStage.DueOn == "2027-02-05",
                    "只修改总截止日时移除失效总角标，不改变阶段节日或日期");

                // Capture all four dates from the names without touching the individual calendars.
                window.ShowTasks(new DateTime(2026, 12, 26)); layout();
                var activityInput = new[] { "春节前拟定方案", "二月底完成初稿", "五一前确定场地", "儿童节前准备活动材料" };
                var activityDates = new[] { "2027-02-05", "2027-02-28", "2027-04-30", "2027-05-31" };
                var activityNames = new[] { "拟定方案", "完成初稿", "确定场地", "准备活动材料" };
                int plansBefore = store.PlannerTasks.Count;
                click("分阶段任务");
                field("总任务").Text = "筹备夏季活动"; pickDay("总截止日", "2027-07-31");
                for (int i = 0; i < activityInput.Length; i++)
                {
                    if (i >= 2) click("添加阶段");
                    field("阶段名称 " + (i + 1)).Text = activityInput[i];
                }
                layout();
                Func<string, bool> hasBadge = label => Visible<Border>(Visible<PlanEditor>(view).Single())
                    .Any(b => AutomationProperties.GetName(b) == "重要节点 " + label);
                check(field("阶段名称 4").ToolTip == null && field("总任务").ToolTip == null &&
                    AutomationProperties.GetHelpText(field("阶段名称 4")).Contains("Enter") &&
                    bounds.Contains(rect(button("保存分阶段任务"))),
                    "已填写的总任务和阶段不再弹出遮挡按钮的键盘提示，仍保留辅助说明");
                check(button("阶段截止日 4").Content.ToString().Contains("5.31") && hasBadge("儿童节前") &&
                    conflict() == null && button("保存分阶段任务").IsEnabled && store.PlannerTasks.Count == plansBefore,
                    "第四阶段输入儿童节前即时预览 5.31 和角标，与 7.31 总截止日不冲突");
                click("保存分阶段任务");
                var activity = store.PlannerTasks.Single(t => t.Text == "筹备夏季活动");
                var storedActivity = file.Load().PlannerTasks.Single(t => t.Id == activity.Id);
                check(storedActivity.DueOn == "2027-07-31" && storedActivity.Stages.Select(s => s.DueOn).SequenceEqual(activityDates) &&
                    storedActivity.Stages.Select(s => s.Text).SequenceEqual(activityNames) &&
                    storedActivity.Stages.Select(s => s.OriginalText).SequenceEqual(activityInput) &&
                    storedActivity.Stages[3].DateLabel == "儿童节前", "保存重开后四个阶段的标题、原句、日期和儿童节前角标均保留");
                window.EditPlan(activity); layout();
                const string onChildrenDay = "六一儿童节当天准备活动材料";
                field("阶段名称 4").Text = onChildrenDay; layout();
                check(button("阶段截止日 4").Content.ToString().Contains("6.1") && hasBadge("儿童节") &&
                    !hasBadge("儿童节前") && conflict() == null && activity.Stages[3].DueOn == "2027-05-31",
                    "改成六一儿童节当天时预览 6.1，替换旧角标，保存前保留原计划");
                click("保存分阶段任务");
                var updatedActivity = file.Load().PlannerTasks.Single(t => t.Id == activity.Id);
                check(updatedActivity.DueOn == "2027-07-31" && updatedActivity.Stages.Count == 4 &&
                    updatedActivity.Stages.Take(3).Select(s => s.DueOn).SequenceEqual(activityDates.Take(3)) &&
                    updatedActivity.Stages[3].DueOn == "2027-06-01" && updatedActivity.Stages[3].DateLabel == "儿童节" &&
                    updatedActivity.Stages[3].Text == activityNames[3] && updatedActivity.Stages[3].OriginalText == onChildrenDay,
                    "节日别名编辑重开后保留 6.1、儿童节角标和新原文，其他阶段及总截止不变");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }
    }
}
