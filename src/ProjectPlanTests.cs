using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    internal static class ProjectPlanTests
    {
        static T Find<T>(DependencyObject node, string name) where T : FrameworkElement
        {
            var element = node as UIElement;
            if (element != null && element.Visibility != Visibility.Visible) return null;
            if (node is T && AutomationProperties.GetName(node) == name) return (T)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
            {
                var item = Find<T>(VisualTreeHelper.GetChild(node, i), name);
                if (item != null) return item;
            }
            return null;
        }

        internal static void Run(string root, Action<bool,string> check)
        {
            var day = new DateTime(2030, 1, 1);
            var file = new Persistence(Path.Combine(root, "project-plan"));
            var store = new NoteStore();
            var note = new Note { Width = 344, Height = 300 };
            store.Notes.Add(note); store.Normalize();
            var controller = new Controller(Application.Current, store, file, null, false, day);
            var existing = controller.Tasks.CreateProject("校对", 2);
            var window = controller.GetWindow(note);
            try
            {
                var view = (FrameworkElement)window.Content;
                Action layout = delegate {
                    view.Measure(new Size(344, 300)); view.Arrange(new Rect(0, 0, 344, 300)); view.UpdateLayout();
                };
                Func<string, TextBox> field = name => Find<TextBox>(view, name);
                Func<string, Button> button = name => Find<Button>(view, name);
                Action<string> click = name => {
                    layout(); var b = button(name);
                    if (b == null || !b.IsEnabled) throw new InvalidOperationException("找不到按钮 " + name);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); layout();
                };
                window.ShowTasks(day); window.FilterProjects(Project.Unclassified); layout();
                const string first = "新建一个布景项目，月底交效果图";
                field("新增任务 1").Text = first;
                var id = note.Drafts.Single().CommitId;
                click("分阶段任务");
                check(field("总任务").Text == "交效果图" && button("计划所属项目").ToolTip.ToString().Contains("布景") &&
                    store.Projects.Count == 1 && store.PlannerTasks.Count == 0,
                    "从未分类打开分阶段预览，剥离指令和日期，暂不创建项目");
                click("计划所属项目"); click("布景，待创建，已选");
                check(store.Projects.Count == 1 && note.Drafts.Single().Text == first,
                    "下拉菜单中选回待创建项目不提前写入");
                click("取消编辑计划");
                check(store.Projects.Count == 1 && note.Drafts.Single().Text == first, "取消计划保留原草稿，不生成空项目");
                click("分阶段任务");
                field("阶段名称 1").Text = "检查底图"; click("保存分阶段任务");
                check(store.Projects.Count == 1 && store.PlannerTasks.Count == 0 &&
                    field("阶段名称 1").Text == "检查底图", "缺少阶段日期时保留编辑，项目和任务都不写入");
                click("计划所属项目"); click("校对");
                field("阶段名称 1").Text = "明天检查底图"; click("保存分阶段任务");
                var saved = file.Load().PlannerTasks.Single();
                check(store.Projects.Count == 1 && saved.Id == id && saved.ProjectId == existing.Id &&
                    saved.OriginalText == first && note.Drafts.Single().Text == "",
                    "计划内改选已有项目后仅保存所选归属，保留指令原文和草稿身份");

                const string staged = "新建一个排版项目，分阶段任务：月底交目录；明天整理；后天校对";
                field("新增任务 1").Text = staged; click("添加任务 1");
                check(field("总任务").Text == "交目录" && field("阶段名称 2").Text == "校对" &&
                    store.Projects.Count == 1, "建项目和分阶段复合指令预填总任务及步骤");
                click("保存分阶段任务");
                var project = store.Projects.Single(p => p.Name == "排版");
                var plan = store.PlannerTasks.Single(t => t.ProjectId == project.Id);
                check(store.Projects.Count == 2 && plan.Stages.Count == 2 && plan.OriginalText == staged &&
                    plan.NextStage.DueOn == "2030-01-02" && file.Load().Projects.Count == 2,
                    "保存后项目与全部阶段一起落盘");
                window.EditPlan(plan); layout();
                field("阶段名称 1").Text = "初步整理";
                controller.Tasks.EditProject(project, "制版", 3); layout();
                check(button("计划所属项目").ToolTip.ToString().Contains("制版") &&
                    field("阶段名称 1").Text == "初步整理", "其他窗口重命名时刷新项目，保留阶段输入");
                controller.Tasks.RemoveProject(project); layout();
                click("计划所属项目"); click("校对"); click("保存分阶段任务");
                check(plan.ProjectId == existing.Id && plan.NextStage.Text == "初步整理" &&
                    plan.NextStage.DueOn == "2030-01-02", "原项目被移除后仍可改选归属并保存修改");

                field("新增任务 1").Text = "新建装订项目，月底归档"; click("分阶段任务");
                click("计划所属项目");
                var shared = controller.Tasks.CreateProject("装订", 4);
                click("装订，待创建，已选");
                click("装订");
                field("阶段名称 1").Text = "明天汇总"; click("保存分阶段任务");
                check(store.Projects.Count == 2 && store.PlannerTasks.Last().ProjectId == shared.Id,
                    "编辑期间另一窗口先创建同名项目，保存计划时直接复用");

                var pending = new Project { Name = "封面" };
                bool rejected = false;
                try
                {
                    controller.Tasks.SavePlan(null, "交稿", day.AddDays(1), pending.Id,
                        new List<PlanStage> { new PlanStage { Text = "校验", DueOn = "2030-01-10" } },
                        day, note.Id, null, null, null, pending, null);
                }
                catch (ArgumentException) { rejected = true; }
                check(rejected && store.Projects.Count == 2 && store.PlannerTasks.Count == 3,
                    "服务层拒绝无效阶段时也不留下孤立项目");

                field("新增任务 1").Text = "新建整编项目，月底核对清单";
                click("设置项目 1"); click("未分类"); click("分阶段任务");
                field("阶段名称 1").Text = "明天汇总材料"; click("保存分阶段任务");
                saved = file.Load().PlannerTasks.Last();
                check(saved.Text == "核对清单" && saved.ProjectId == null && store.Projects.Count == 2,
                    "识别指令后手选未分类，进入分阶段计划继续尊重手选结果");
            }
            finally { controller.Exiting = true; window.Close(); }
        }
    }
}
