using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    internal static class TaskEditFlowTests
    {
        internal static void Run(string root, Action<bool, string> check)
        {
            var day = new DateTime(2027, 1, 8);
            var project = new Project { Name = "校样" };
            var store = new NoteStore { Projects = new List<Project> { project } };
            var note = store.CreateBlank();
            var disk = new Persistence(Path.Combine(root, "edit-task"));
            using (var controller = new Controller(Application.Current, store, disk, null, false, day))
            {
                var window = controller.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)window.Content;
                    var size = new Size(314, 300);
                    Action layout = () => { view.Measure(size); view.Arrange(new Rect(size)); view.UpdateLayout(); };
                    Func<string, TextBox> field = name => MonthUiTests.Named<TextBox>(view, name);
                    Func<string, Button> button = name => MonthUiTests.Named<Button>(view, name);
                    Action<string> click = name => {
                        var target = button(name);
                        if (!target.IsEnabled) throw new InvalidOperationException("按钮不可用 " + name);
                        target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    Func<PlannerTask, TaskRowView> row = item => MonthUiTests.Visible<TaskRowView>(view).Single(r => r.Task == item);
                    Action<PlannerTask> edit = item => { window.EditTask(item, field("新增任务 1")); layout(); };
                    Action<string> newProject = name => {
                        click("确认任务项目"); click("新建项目"); field("项目名称").Text = name; click("选用新项目");
                    };
                    var service = controller.Tasks;
                    window.ShowTasks(day); layout();
                    const string raw = "复核目录（排版A7）";
                    var task = service.Add(new[] { new TaskDraft { Text = "复核目录", OriginalText = raw,
                        ProjectId = project.Id, Tags = new List<MemoTag> { new MemoTag("node", "排版A7"),
                            new MemoTag("node", "留档") { Hidden = true } } } }, day, note.Id).Single();
                    var id = task.Id;
                    window.FilterProjects(project.Id); layout();
                    const string draft = "另一项草稿";
                    field("新增任务 1").Text = draft; layout();
                    var draftId = note.Drafts.Single().CommitId;
                    var before = ArchiveJson.Copy(task);
                    click("编辑任务：" + task.Text);
                    var form = MonthUiTests.Visible<TaskReview>(view).Single();
                    var update = button("更新任务");
                    check(form.TitleField.Text == task.Text && MonthUiTests.Visible<TextBlock>(form).Any(t =>
                        AutomationProperties.GetAutomationId(t) == "TaskReviewSource" && t.Text.EndsWith(raw)) &&
                        !MonthUiTests.Visible<Button>(form).Any(b => AutomationProperties.GetName(b) == "确认添加") &&
                        update.ActualWidth > 45 && update.TranslatePoint(new Point(0, update.ActualHeight), view).Y <= size.Height,
                        "窄窗编辑复用核对页，回填标题、原句并只提供更新操作");
                    form.TitleField.Text = "   ";
                    check(!update.IsEnabled, "编辑时空白标题不能保存");
                    form.TitleField.Text = "取消的修改";
                    newProject("临时项目");
                    click("确认任务标签");
                    check(field("标签名称 1").Text == "排版A7" && field("标签名称 2").Text == "留档" &&
                        MonthUiTests.Named<CheckBox>(view, "显示标签 2").IsChecked == false, "回填标签及其显隐状态");
                    field("标签名称 1").Text = "暂存"; click("保存标签");
                    click("确认任务重复"); click("每周");
                    controller.Flush();
                    check(ArchiveJson.Same(before, task) && disk.Load().Projects.Count == 1 && store.Projects.Count == 1,
                        "选择新项目、改标签与周期后即使自动保存，也没有提前更新原任务");
                    click("取消编辑任务");
                    update.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    check(!window.OverlayOpen && ArchiveJson.Same(before, task) && store.Projects.Count == 1 &&
                        field("新增任务 1").Text == draft, "取消后再触发过期按钮不会写入编辑或清空新任务草稿");

                    click("项目：" + project.Name + " · " + task.Text); field("确认任务标题").Text = "复核索引";
                    newProject("装订");
                    click("确认任务标签"); field("标签名称 1").Text = "复核B2"; click("保存标签");
                    click("确认任务截止日期"); field("输入日期").Text = "2027-01-10"; click("确认输入的日期");
                    update = button("更新任务");
                    click("更新任务"); update.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    var targetProject = store.Projects.Single(p => p.Name == "装订");
                    check(!window.OverlayOpen && store.PlannerTasks.Single() == task && task.Id == id && task.Text == "复核索引" &&
                        task.DueOn == "2027-01-10" && task.ProjectId == targetProject.Id && store.Projects.Count == 2 &&
                        task.OriginalText == raw && task.Tags.First().Text == "复核B2" && task.Tags.Last().Hidden &&
                        Project.Matches(note.ProjectFilter, task.ProjectId) && row(task).Group == WorkGroup.Soon,
                        "一次更新原任务及新项目，保留身份、原句和隐藏标签，连续确认不创建副本");
                    check(note.Drafts.Single().CommitId == draftId && field("新增任务 1").Text == draft &&
                        note.Drafts.Single().ProjectId == project.Id, "更新并切换项目后不影响待提交草稿的项目和内容");
                    var dateButton = MonthUiTests.Visible<Button>(row(task))
                        .Single(b => AutomationProperties.GetAutomationId(b) == "TaskDate");
                    dateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    click("确认任务项目"); click(project.Name);
                    click("确认任务截止日期"); click("清除截止日期"); click("更新任务");
                    check(task.ProjectId == project.Id && task.DueOn == null && row(task).Group == WorkGroup.Undated &&
                        task.Tags.Single(t => t.Hidden).Text == "留档", "改回已有项目并清除截止日期，列表立即归入未设截止日期");
                    service.Complete(task, true, day); layout();
                    edit(task); field("确认任务标题").Text = "核对索引"; click("更新任务");
                    check(task.Done && Planner.DoneOn(task, day) && task.Text == "核对索引" && task.Id == id,
                        "编辑已完成事项不改变完成日或重新打开任务");

                    window.FilterProjects(null); layout();
                    var start = day.AddDays(-7);
                    var actual = start.AddDays(-1);
                    var routine = service.Add(new[] { new TaskDraft { Text = "更换滤芯", Repeat = "after:weekly:2",
                        ScheduleFrom = Planner.DateKey(start) } }, start, note.Id).Single();
                    service.CompleteOn(CompletionDate.For(routine, start, day), actual); layout();
                    window.TaskMenu(routine, field("新增任务 1")); layout();
                    var commands = MonthUiTests.Visible<Button>(view).Select(b => AutomationProperties.GetName(b)).ToList();
                    check(commands.Count(name => name == "编辑任务") == 1 &&
                        !commands.Intersect(new[] { "设置项目", "编辑标签", "截止日期", "重复" }).Any() &&
                        commands.Contains("选择完成日期"), "任务菜单只保留一个编辑入口，补记完成日期仍可直接操作");
                    click("编辑任务");
                    check(button("更新任务").IsEnabled && AutomationProperties.GetItemStatus(button("按完成日")) == "已选" &&
                        MonthUiTests.Visible<TextBlock>(view).Any(t => AutomationProperties.GetAutomationId(t) == "TaskReviewNext" &&
                            t.Text.Contains("2027.1.14")) &&
                        MonthUiTests.Visible<TextBlock>(button("确认任务开始日期")).Any(t => t.Text == "2027.1.1"),
                        "按过去的开始日回填循环，预览依据提前完成的实际日期计算");
                    field("确认任务标题").Text = "更换净水滤芯";
                    click("确认任务重复"); click("自定义重复");
                    check(field("重复间隔").Text == "2" && !MonthUiTests.Visible<Button>(view)
                        .Any(b => AutomationProperties.GetName(b) == "选择完成日期"), "编辑重复间隔沿用双周规则，不混入打卡菜单");
                    click("增加间隔"); click("取消自定义重复"); click("更新任务");
                    check(routine.Repeat == "after:weekly:2" && routine.CompletedFor[Planner.DateKey(actual)] == Planner.DateKey(start) &&
                        Recurrence.Next(routine, day) == actual.AddDays(14) && row(routine).Group == WorkGroup.Upcoming,
                        "仅改标题不重启周期，保留提前完成的原定日和下次日期");
                    edit(routine); click("确认任务重复"); click("每月"); click("按原计划"); click("更新任务");
                    controller.Flush();
                    var restored = disk.Load();
                    var changed = restored.PlannerTasks.Single(t => t.Id == routine.Id);
                    var original = restored.PlannerTasks.Single(t => t.Id == id);
                    check(restored.PlannerTasks.Count == 2 && changed.Repeat == "monthly" &&
                        changed.CompletedDays.Single() == Planner.DateKey(actual) && changed.Text == "更换净水滤芯" &&
                        original.Done && original.Text == "核对索引" && original.OriginalText == raw && original.Tags.Last().Hidden &&
                        restored.Notes.Single(n => n.Id == note.Id).Drafts.Single().Text == draft,
                        "修改循环后重开仅保留原有两条任务，历史、已完成记录和新增草稿不丢失");
                    edit(routine); newProject("未生效项目");
                    field("确认任务标题").Text = "旧表单的改动";
                    service.Rename(routine, "并发保存的新标题");
                    click("更新任务");
                    check(window.OverlayOpen && routine.Text == "并发保存的新标题" && store.Projects.Count == 2 &&
                        MonthUiTests.Visible<TextBlock>(view).Any(t => AutomationProperties.GetAutomationId(t) == "TaskReviewError" &&
                            !String.IsNullOrEmpty(t.Text)), "旧编辑页不能覆盖较新的修改，也不能留下未提交的项目");
                    click("取消编辑任务");
                    var plan = service.SavePlan(null, "印刷", day.AddDays(5), project.Id, new List<PlanStage> {
                        new PlanStage { Text = "排版", DueOn = Planner.DateKey(day) },
                        new PlanStage { Text = "出样", DueOn = Planner.DateKey(day.AddDays(2)) }
                    }, day, note.Id);
                    service.SetStageDone(plan, plan.Stages[0], true, day); layout();
                    var firstStageId = plan.Stages[0].Id;
                    Action changePlan = () => {
                        edit(plan);
                        field("阶段名称 2").Text = "出样复核";
                        click("计划所属项目"); click("新建项目"); field("项目名称").Text = "出版"; click("选用新项目");
                        click("分阶段任务标签"); field("标签名称 1").Text = "终稿"; click("保存标签");
                    };
                    changePlan();
                    check(store.Projects.Count == 2 && MemoTag.Read(plan).Count == 0 && field("阶段名称 2").Text == "出样复核" &&
                        (string)button("保存分阶段任务").Content == "更新任务", "分阶段任务切换项目和标签后回到同一页，修改仅暂存");
                    click("取消编辑计划"); click("放弃计划更改");
                    check(store.Projects.Count == 2 && plan.ProjectId == project.Id && plan.Stages[1].Text == "出样" &&
                        MemoTag.Read(plan).Count == 0, "退出阶段编辑不遗留新项目、标签或阶段改动");
                    changePlan(); click("保存分阶段任务");
                    var revised = disk.Load().PlannerTasks.Single(t => t.Id == plan.Id);
                    check(revised.Stages[0].Id == firstStageId && revised.Stages[0].Done && revised.NextStage.Text == "出样复核" &&
                        revised.ProjectId == store.Projects.Single(p => p.Name == "出版").Id && revised.Tags.Single().Text == "终稿" &&
                        note.Drafts.Single().Text == draft, "一起更新项目、标签和未完成阶段，保留进度和新增草稿");
                }
                finally { controller.Exiting = true; window.Close(); }
            }
        }
    }
}
