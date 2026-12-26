using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    internal static class RecognitionWorkflowTests
    {
        const string Sample = "整理中文核心期刊目录，尽量年前。";
        static T Find<T>(DependencyObject node, string name) where T : FrameworkElement
        {
            T element = node as T;
            if (element != null && (name == null || AutomationProperties.GetName(element) == name)) return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var item = Find<T>(VisualTreeHelper.GetChild(node, i), name);
                if (item != null) return item;
            }
            return null;
        }
        public static void Run(string root, Action<bool,string> check)
        {
            Commands(root, check);
            var day = new DateTime(2026, 12, 25);
            var dir = Path.Combine(root, "recognition");
            var file = new Persistence(dir);
            var store = new NoteStore { Version = 6, Projects = Project.Samples() };
            var note = new Note { View = "tasks" };
            note.Normalize(); store.Notes.Add(note);
            store.PlannerTasks.Add(new PlannerTask { Text = Sample, CreatedOn = Planner.DateKey(day), Order = 1 });
            file.Save(store);
            var original = File.ReadAllBytes(file.FilePath); store = file.Load(); note = store.Notes[0];
            check(store.Version == NoteStore.CurrentVersion && File.ReadAllBytes(Path.Combine(dir, "notes.before-recognition.json")).SequenceEqual(original) &&
                store.PlannerTasks.Single().Text == Sample && store.PlannerTasks.Single().DueOn == null, "升级保留原文件，历史任务不被自动改写");
            var service = new Controller(Application.Current, store, file, null, false, day);
            var window = new NoteWindow(service, note);
            try
            {
                var content = (FrameworkElement)window.Content;
                Action layout = delegate
                {
                    content.Measure(new Size(370,410)); content.Arrange(new Rect(0,0,370,410)); content.UpdateLayout();
                };
                Action<string> click = delegate(string name)
                {
                    layout();
                    Button b = Find<Button>(content, name);
                    if (b == null || !b.IsEnabled || b.Visibility != Visibility.Visible) throw new Exception("按钮不可用 " + name);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    if (name == "添加任务 1") TaskReviewTests.ConfirmIfOpen(content);
                };
                string project = store.Projects[4].Id;
                window.FilterProjects(project); window.ShowTasks(day); layout();
                TextBox input = Find<TextBox>(content, "新增任务 1");
                input.Text = Sample; layout();
                check(note.Drafts[0].Text == Sample && note.Drafts[0].DueOn == null &&
                    Find<Border>(content, "重要节点 春节前") != null && Find<Button>(content, "AI 识别 1").Visibility == Visibility.Collapsed,
                    "输入即预览，不提前改写草稿，不需要 API Key");
                click("调整识别日期 1");
                check(Find<TextBox>(content, "输入日期").Text == "2027-02-05", "点击日期预览从计划中的除夕打开日历");
                click("关闭日期选择"); click("添加任务 1");
                var task = store.PlannerTasks.Last();
                check(task.Text == "整理中文核心期刊目录" && task.DateLabel == "春节前" && task.Tentative && task.DueOn == "2027-02-05" &&
                    task.Metric == "中文核心期刊" && task.ProjectId == project && task.OriginalText == Sample &&
                    WorkDates.Group(task, day) == WorkGroup.Later, "添加时记录计划日期、春节前角标、指标、原文及所选项目");
                file.Save(store);
                var saved = file.Load().PlannerTasks.Last();
                check(saved.ProjectId == project && saved.OriginalText == Sample && saved.DateLabel == "春节前" &&
                    saved.Tentative && saved.DueOn == "2027-02-05" && saved.Metric == "中文核心期刊", "重开后识别内容保持一致");
                window.ShowTasks(new DateTime(2027,2,6)); layout();
                var board = Find<PlannerBoard>(content, null);
                check(board.PendingCount == 1 && board.LateCount == 0 && !Planner.DueLabel(task, window.SelectedDay).Contains("逾期"),
                    "计划日期过后仍在近期列表，未计入逾期");
                service.Tasks.SetDeadline(task, new DateTime(2027,2,10));
                check(task.DateLabel == null && task.Metric != null && task.DueOn == "2027-02-10", "改期移除旧角标并保留指标");
                service.Tasks.Rename(task, "提交目录清单");
                service.Tasks.SetRepeat(task, "weekdays", window.SelectedDay);
                check(task.Metric == null && task.DueOn == null && !task.Tentative && task.OriginalText == Sample, "改名与调整重复方式不会遗留过时指标和日期");
                window.ShowTasks(day); input.Text = Sample; click("保留原文 1"); click("添加任务 1");
                check(store.PlannerTasks.Last().Text == Sample && store.PlannerTasks.Last().Metric == null &&
                    store.PlannerTasks.Last().DueOn == null, "关闭建议后按原文保存");
                input.Text = "六月中旬提交结题报告"; click("调整识别日期 1"); click("清除截止日期"); click("添加任务 1");
                check(store.PlannerTasks.Last().DueOn == null && store.PlannerTasks.Last().Text == "六月中旬提交结题报告", "主动清除截止日后不重复建议或丢弃原文");
                input.Text = "明天请购耗材"; click("调整识别日期 1"); click("清除截止日期");
                input.AppendText("和设备"); layout();
                check(note.Drafts.Single().NoAutoDate, "追加文字不会推翻刚清除日期的选择");
                input.SelectAll(); input.SelectedText = "下周五复核"; layout(); click("添加任务 1");
                check(store.PlannerTasks.Last().DueOn == "2027-01-01" && store.PlannerTasks.Last().Text == "复核",
                    "全选换成新任务，重新识别新句子的日期");
                input.Text = Sample; click("设置截止日期 1");
                Find<TextBox>(content, "输入日期").Text = "2027-02-03"; click("确认输入的日期"); click("添加任务 1");
                check(store.PlannerTasks.Last().DueOn == "2027-02-03" && store.PlannerTasks.Last().DateLabel == null &&
                    store.PlannerTasks.Last().Metric == "中文核心期刊", "手动选择的日子优先于文本中的节点");
                var data = new DataObject(DataFormats.UnicodeText, "六月中旬提交结题报告\n10月1日核实资料\n日常沟通");
                input.RaiseEvent(new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText)); layout();
                click("添加全部草稿任务");
                var batch = store.PlannerTasks.Skip(store.PlannerTasks.Count - 3).ToList();
                check(batch[0].Text == "提交结题报告" && batch[0].DueOn == "2027-06-15" && batch[1].DueOn == "2027-10-01" &&
                    batch[2].DueOn == null && batch.All(t => t.DateLabel == null && t.ProjectId == project) &&
                    TaskRecognition.DateText(batch[0].DueDate.Value, day, false) == "6.15", "多条同时添加逐条识别，六月中旬只显示 6.15，公历国庆当日不自动加角标");
                var repeat = new TaskDraft { Text = Sample, Repeat = "daily" };
                var remote = new TaskInsight { Title = "提交材料", DueOn = "2028-02-05", DateLabel = "国庆前", Metric = null };
                var fallback = TaskRecognition.Prepare(new TaskDraft { Text = Sample }, day, remote);
                check(TaskRecognition.Prepare(repeat, day, remote) == repeat && fallback.DueOn == "2027-02-05" &&
                    fallback.Insight.DateLabel == "春节前" && fallback.Insight.Metric == "中文核心期刊", "重复设置优先，模型结果不覆盖已核对的本地节日");
                input = Find<TextBox>(content, "新增任务 1");
                input.Text = "答辩前整理演示文稿";
                click("添加任务 1"); window.RefreshPlanner(); layout();
                var eventTask = store.PlannerTasks.Last();
                file.Save(store);
                check(eventTask.DateLabel == "答辩前" && eventTask.DueOn == null && eventTask.Text == "答辩前整理演示文稿" &&
                    file.Load().PlannerTasks.Last().DateLabel == "答辩前" && Find<Border>(content, "重要节点 答辩前") != null,
                    "未给出答辩日期时只显示明确提到的工作节点，保存后仍然无截止日");
                service.Tasks.SetDeadline(eventTask, day.AddDays(4));
                check(eventTask.DateLabel == "答辩前" && eventTask.DueOn == "2026-12-29" &&
                      LocalTaskParser.Parse("提交结题报告", day) == null, "手动补日期保留工作节点，普通任务名称不自动加角标");
                var eventCopy = TaskRecognition.Prepare(new TaskDraft { Text = "验收前整理资料" }, day,
                    new TaskInsight { Title = "整理资料", DateLabel = "验收前", DueOn = "2027-01-01" });
                check(eventCopy.DueOn == null && eventCopy.Insight.DateLabel == "验收前" &&
                    TaskRecognition.Prepare(new TaskDraft { Text = "六月中旬提交材料" }, day, remote).Insight.DateLabel == null,
                    "没有明示日期的工作节点不采用猜测日期，普通日期也不接受虚构节日");
                window.ShowRecognitionSettings(); layout();
                check(Find<PasswordBox>(content, "API Key") != null && !Find<Button>(content, "测试连接").IsEnabled &&
                    !File.Exists(Path.Combine(dir, "model.dpapi")), "设置面板默认离线，未输入密钥无法发送测试");
            }
            finally { service.Exiting = true; window.Close(); service.Dispose(); }
        }

        static void Commands(string root, Action<bool,string> check)
        {
            var day = new DateTime(2026, 12, 25);
            var file = new Persistence(Path.Combine(root, "actions"));
            var store = new NoteStore();
            var note = store.CreateBlank();
            using (var controller = new Controller(Application.Current, store, file, null, false, day))
            {
                var window = controller.GetWindow(note);
                try
                {
                    var view = (FrameworkElement)window.Content;
                    Action layout = delegate {
                        view.Measure(new Size(344, 360)); view.Arrange(new Rect(0, 0, 344, 360)); view.UpdateLayout();
                    };
                    Func<TextBox> input = () => Find<TextBox>(view, "新增任务 1");
                    Action<string> click = name => {
                        layout();
                        var button = Find<Button>(view, name);
                        if (button == null || !button.IsEnabled || button.Visibility != Visibility.Visible)
                            throw new Exception("操作按钮不可用 " + name + " / " + input().Text);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                    };
                    Action<string> enter = text => { input().Text = text; click("添加任务 1"); };
                    window.ShowTasks(day); layout();
                    const string phrase = "新建一个展览项目，年前尽量完成样册编写";
                    input().Text = phrase; layout();
                    check(!store.Projects.Any() && !store.PlannerTasks.Any() &&
                        Find<Border>(view, "重要节点 春节前") != null && input().Text == phrase,
                        "建项目并添加任务先预览日期和项目，打字时没有写入");
                    click("添加任务 1");
                    TaskReviewTests.ConfirmIfOpen(view);
                    var first = store.PlannerTasks.Single();
                    var project = store.Projects.Single();
                    check(first.ProjectId == project.Id && project.Name == "展览" && first.Text == "完成样册编写" &&
                        first.DueOn == "2027-02-05" && first.Tentative && first.DateLabel == "春节前" &&
                        note.ProjectFilter == project.Id && first.OriginalText == phrase && input().Text == "" &&
                        file.Load().PlannerTasks.Single().OriginalText == phrase, "离线一条指令建项目、归类、提取软截止日，保留原文并清空草稿");
                    enter("新建一个展览项目，明天复核清单");
                    TaskReviewTests.ConfirmIfOpen(view);
                    check(store.Projects.Count == 1 && store.PlannerTasks.Count == 2 &&
                        store.PlannerTasks.Last().Text == "复核清单" && store.PlannerTasks.Last().ProjectId == project.Id,
                        "复用同名项目，既有任务不变");
                    var second = store.PlannerTasks.Last();
                    enter("把刚才那条改到后天"); click("确认指令");
                    check(second.DueOn == "2026-12-27" && first.DueOn == "2027-02-05",
                        "上一条只指当前输入框刚添加的单条任务，不按时间排序猜测");
                    enter("把刚才那条改到年前"); click("确认指令");
                    check(second.DateLabel == "春节前" && second.DueOn == "2027-02-05",
                        "按节日改期会同步更新截止日和角标");
                    enter("把上一条改到明天"); click("确认指令");
                    check(second.DateLabel == null, "改回普通日期时清除节日角标");
                    enter("新建一个布置项目");
                    check(store.Projects.Count == 2 && note.ProjectFilter == store.Projects.Last().Id &&
                        store.PlannerTasks.Count == 2, "仅新建项目会切换项目，不生成空待办");
                    enter("展览：每天整理展柜");
                    check(TaskReviewTests.ConfirmIfOpen(view), "带项目的重复任务先核对归属和重复方式");
                    check(store.PlannerTasks.Last().Repeat == "daily" && store.PlannerTasks.Last().Text == "整理展柜" &&
                        store.PlannerTasks.Last().ProjectId == project.Id, "项目简称和重复任务可一起输入");
                    const string postpone = "把复核清单改到下周五";
                    enter(postpone); click("取消指令");
                    check(second.DueOn == "2026-12-26" && input().Text == postpone, "取消改期保留旧日和原始指令");
                    click("添加任务 1"); click("确认指令");
                    check(second.DueOn == "2027-01-01" && input().Text == "" && store.PlannerTasks.Count == 3,
                        "改期只更新当前便签的目标任务");
                    enter("把复核清单移到布置项目"); click("确认指令");
                    check(second.ProjectId == store.Projects.Last().Id, "移动任务到已存在的项目");
                    enter("把复核清单改名为现场复核"); click("确认指令");
                    enter("把现场复核标记为完成"); click("确认指令");
                    check(second.Done && controller.Tasks.CanUndoFor(note.Id) && controller.Tasks.UndoCompletion(note.Id) && !second.Done,
                        "自然语言改名、完成可用，完成后仍能撤销");
                    enter("把布置项目改名为布展"); click("确认指令");
                    enter("把当前便签改名为现场工作"); click("确认指令");
                    check(store.Projects.Last().Name == "布展" && note.Title == "现场工作" &&
                        file.Load().Notes.Single().Title == "现场工作", "改项目名称和便签名称分别确认、分别持久化");
                    enter("现场复核");
                    enter("把现场复核标记为完成");
                    check(store.PlannerTasks.Count == 4 && !second.Done && input().Text.Length > 0 &&
                        Find<Button>(view, "确认指令") == null, "同名待办不盲选，指令留在输入框");
                    enter("分阶段任务：月底提交材料；明天整理；后天校对");
                    check(Find<TextBox>(view, "阶段名称 1").Text == "整理" &&
                        Find<TextBox>(view, "阶段名称 2").Text == "校对", "新建分阶段指令预填阶段及日期");
                    click("保存分阶段任务");
                    check(store.PlannerTasks.Last().HasStages && store.PlannerTasks.Last().Text == "提交材料" &&
                        store.PlannerTasks.Last().Stages.Count == 2 && input().Text.Length == 0, "阶段计划保存后消费指令，不重复添加");
                    input().Text = "新建一个检查项目，明天开会"; click("保留原文 1"); click("添加任务 1");
                    check(store.Projects.Count == 2 && store.PlannerTasks.Last().Text == "新建一个检查项目，明天开会" &&
                        store.PlannerTasks.Last().DueOn == null, "保留原文时不创建项目、不执行操作");
                    enter("删除任务现场复核");
                    check(store.PlannerTasks.Count == 6 && input().Text.Length > 0, "即使明确要求删除，也不能删除重名待办");
                    enter("显示全部项目");
                    check(note.ProjectFilter == null && store.PlannerTasks.Count == 6 && input().Text == "", "指令可以回到全部项目");
                    enter("删除任务提交材料"); click("确认指令");
                    check(store.PlannerTasks.Count == 5 && controller.Tasks.UndoCompletion(note.Id) &&
                        store.PlannerTasks.Single(t => t.Text == "提交材料").HasStages, "明确删除前需确认，撤销时保留所有阶段");
                }
                finally { controller.Exiting = true; window.Close(); }
            }
        }
    }
}
