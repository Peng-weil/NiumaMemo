using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LightNote
{
    static class Preview
    {
        public static void Render(Application app, string directory, string output, string[] args)
        {
            bool forms = args.Contains("--forms"), pair = args.Contains("--pair"), compact = args.Contains("--compact");
            bool menu = args.Contains("--menu"), fresh = args.Contains("--fresh");
            bool list = args.Contains("--notelist");
            bool writing = args.Contains("--writing");
            bool conflict = args.Contains("--conflict") || args.Contains("--conflict-small") || args.Contains("--conflict-dark");
            bool children = args.Contains("--children") || args.Contains("--children-small");
            bool plan = children || conflict || args.Contains("--plan") || args.Contains("--plan-tiny") || args.Contains("--plan-dark") || args.Contains("--plan-new");
            bool tiny = args.Contains("--children-small") || args.Contains("--conflict-small") || args.Contains("--tiny") || args.Contains("--plan-tiny");
            bool labels = args.Contains("--labels");
            bool work = args.Contains("--milestone");
            bool frame = work || args.Contains("--frame");
            bool small = args.Contains("--insight-small"), settings = args.Contains("--settings");
            bool insight = !settings && (frame || small || args.Contains("--insight"));
            bool two = !settings && (list || plan || forms || pair || (!fresh && (compact || tiny)) || insight || writing || labels);
            NoteStore store = Demo.Store();
            store.Notes[0].View = "tasks";
            store.Notes[0].Theme = "slate";
            store.PlannerTasks.Clear();
            DateTime today = DateTime.Today;
            Action<string, int, int?, string, int> add = delegate(string title, int index, int? offset, string repeat, int from)
            {
                store.PlannerTasks.Add(new PlannerTask {
                    Text = title, ProjectId = index < 0 ? null : store.Projects[index].Id,
                    CreatedOn = Planner.DateKey(today.AddDays(from)), Repeat = repeat,
                    DueOn = offset.HasValue ? Planner.DateKey(today.AddDays(offset.Value)) : null
                });
            };
            if (insight || settings)
            {
                if (frame)
                {
                    store.Notes[0].Title = "便签";
                    add("同步实验数据", 4, null, "daily", 0);
                }
                add("整理周会纪要", 3, null, null, 0);
                add("核对接口变更", 0, 1, null, -1);
                if (!small) add("确认勘察时间", 1, 3, null, 0);
                if (insight)
                    store.Notes[0].Drafts[0] = new TaskDraft {
                        Text = work ? "里程碑7（六月份）前，更新展区布置示意图" : "整理中文核心期刊目录，尽量年前。", ProjectId = store.Projects[work ? 0 : 4].Id, ProjectChosen = true
                    };
            }
            else
            {
                add("核对接口变更清单", 0, null, null, 0);
                add("整理现场勘察记录", 1, null, null, -1);
                add("同步实验数据", 4, null, "daily", 0);
                add("更新项目进度表", 3, null, null, 0);
                add("复核设备选型参数", 2, -2, null, -4);
                add("提交接口联调报告", 0, 0, null, -2);
                add("确认现场测试时间", 1, 1, null, -1);
                add("补充对照组结果", 4, 4, null, -1);
                add("完成二期验收方案", 0, 12, null, -3);
                add("整理投标技术附件", 2, 22, null, -2);
                add("归档本周资料", 3, null, null, 0);
                Planner.Complete(store.PlannerTasks.Last(), true, today);
            }
            store.Notes[1].View = "tasks"; store.Notes[1].Title = "工作便签";
            store.Notes[1].Markdown = "## 周会记录\n\n**周三 14:00**   第二会议室\n\n下周的安排\n- 确认来访人数和会议室\n- 与设计组核对时间\n- 周五发出新版资料\n\n**待确认**\n是否需要预留半小时答疑？";
            if (fresh && !two && !settings) { store = new NoteStore(); store.CreateBlank(); }
            if (children)
            {
                store.Notes[0].Title = "便签";
                store.PlannerTasks.Clear();
                var task = new PlannerTask { Text = "筹备夏季活动", DueOn = "2027-07-31", CreatedOn = "2026-12-26",
                    Stages = new System.Collections.Generic.List<PlanStage>() };
                foreach (var raw in new[] { "春节前拟定方案", "二月底完成初稿", "五一前确定场地", "儿童节前准备活动材料" })
                {
                    string title, badge; DateTime deadline;
                    if (!PlanDates.TryExtract(raw, new DateTime(2026, 12, 26), out title, out deadline, out badge))
                        throw new InvalidOperationException(raw);
                    string key = Planner.DateKey(deadline);
                    task.Stages.Add(new PlanStage { OriginalText = raw, Text = title, DueOn = key, DateLabel = badge,
                        CompletedOn = task.Stages.Count < 3 ? key : null });
                }
                store.PlannerTasks.Add(task);
            }
            else if (plan)
            {
                store.Notes[0].Title = "便签";
                store.PlannerTasks.Clear();
                if (!tiny && !conflict) add("核对预算清单", 3, null, null, 0);
                var task = new PlannerTask { Text = "写完活动方案", DueOn = Planner.DateKey(today.AddDays(16)), ProjectId = store.Projects[4].Id };
                task.Stages = new System.Collections.Generic.List<PlanStage>();
                foreach (var name in new[] { "完成构思", "完成初稿", "定稿并提交" })
                    task.Stages.Add(new PlanStage { Text = name, DueOn = Planner.DateKey(today.AddDays(2 + task.Stages.Count * 7)) });
                if (conflict)
                {
                    task.Text = "准备评审";
                    task.DueOn = "2027-09-14";
                    task.CreatedOn = "2026-12-25";
                    task.Stages[0].Text = "整理资料"; task.Stages[0].DueOn = "2027-02-28"; task.Stages[0].CompletedOn = "2027-02-28";
                    task.Stages[1].Text = "完成初稿"; task.Stages[1].DueOn = "2027-04-30"; task.Stages[1].CompletedOn = "2027-04-30";
                    task.Stages[2].Text = "提交材料"; task.Stages[2].DateLabel = "中秋前"; task.Stages[2].DueOn = task.DueOn;
                    task.Stages[2].OriginalText = "明年中秋之前提交材料";
                }
                store.PlannerTasks.Add(task);
                if (!tiny && !conflict) add("整理实验数据", 4, 4, null, 0);
                if (!tiny && !conflict) add("更新展区布置示意图", 0, 26, null, 0);
            }
            if (compact || args.Contains("--plan-dark") || args.Contains("--conflict-dark")) store.Notes[0].Theme = "dark";
            foreach (var task in store.PlannerTasks) task.NoteId = store.Notes[0].Id;
            if (list)
            {
                store.Notes[0].Title = "技术部";
                store.Notes[1].Title = "会议纪要"; store.Notes[1].View = "note"; store.Notes[1].Markdown = "周会记录  ·  提交前核对现场数据";
                store.CreateBlank().Title = "调研";
                store.CreateBlank();
            }
            // A preview must never use credentials or settings from the live application.
            directory = Path.Combine(directory, "preview-" + Guid.NewGuid().ToString("N"));
            using (Controller controller = new Controller(app, store, new Persistence(directory), null, false))
            {
                int w = list ? 438 : tiny ? 344 : work ? 466 : fresh || menu ? 396 : frame ? 436 : compact || small ? 370 : insight || settings ? 440 : 446;
                int h = list ? 444 : tiny ? 300 : plan ? 410 : fresh || menu ? 360 : frame ? 424 : compact || small ? 410 : insight || settings ? 438 : 570;
                if (fresh && !two && !tiny) { w = (int)store.Notes[0].Width; h = (int)store.Notes[0].Height; }
                int width = two ? w * 2 + 60 : w + 40, height = h + 40;
                NoteWindow first = new NoteWindow(controller, store.Notes[0]) { Width = w, Height = h };
                DrawingVisual canvas = new DrawingVisual();
                using (DrawingContext drawing = canvas.RenderOpen())
                {
                    drawing.DrawRectangle(Ui.Brush("#EAEAE7"), null, new Rect(0, 0, width, height));
                    if (children || conflict) first.ShowTasks(new DateTime(2027, 5, 1));
                    if (forms) { first.FilterProjects(store.Projects[0].Id); first.PreviewThreeTasks(); }
                    if (!fresh && (compact || (tiny && !plan))) first.ShowTasks(DateTime.Today.AddYears(1));
                    if (labels) first.PickProject(Project.Unclassified, true, delegate { }, null);
                    if (writing) { first.ShowNotes(); first.Editor.InsertOutline(new[] { "会议结论", "行动项", "负责人和时间" }); }
                    if (settings) first.ShowRecognitionSettings();
                    if (fresh && !two && !settings && !menu && args.Contains("--guide")) first.TryShowFirstGuide();
                    if (menu)
                    {
                        var layout = (FrameworkElement)first.Content;
                        layout.Measure(new Size(w,h)); layout.Arrange(new Rect(0,0,w,h)); layout.UpdateLayout();
                        first.OpenMenu();
                    }
                    Draw(drawing, first, 20, 20);
                    if (insight)
                    {
                        // Capture the unsubmitted draft first, then use the same pipeline as a real commit.
                        Note note = store.Notes[0];
                        var report = new TaskDraft {
                            Text = work ? "六月中旬，尽量更新一版中文核心期刊目录" : "六月中旬提交结题报告", ProjectId = store.Projects[work ? 4 : 2].Id, ProjectChosen = true
                        };
                        foreach (TaskDraft draft in new[] { note.Drafts[0], report })
                            controller.Tasks.Add(new[] { TaskRecognition.Prepare(draft, today, null) }, today, note.Id);
                        note.Drafts[0] = new TaskDraft();
                        if (!work && (frame || small)) note.Theme = "dark";
                        NoteWindow after = new NoteWindow(controller, note) { Width = w, Height = h };
                        Draw(drawing, after, w + 40, 20);
                    }
                    else if (list)
                    {
                        var manager = new NotesWindow(controller); manager.Refresh();
                        Draw(drawing, manager, w + 40, 20);
                    }
                    else if (two)
                    {
                        Note secondNote = pair ? store.Notes[1] : new Note { Id = store.Notes[0].Id, View = "tasks", Title = "工作便签", Width = w, Height = h };
                        NoteWindow second = new NoteWindow(controller, secondNote) { Width = w, Height = h };
                        if (plan)
                        {
                            if (conflict) store.PlannerTasks.First(t => t.HasStages).DueOn = "2027-07-31";
                            second.Note.Theme = first.Note.Theme; second.Render();
                            if (children) second.ShowTasks(new DateTime(2027, 5, 1));
                            second.EditPlan(args.Contains("--plan-new") ? null : store.PlannerTasks.First(t => t.HasStages));
                        }
                        else if (writing)
                        {
                            second.Note.Theme = "dark"; second.Render(); second.ShowNotes();
                            second.Editor.InsertOutline(new[] { "今日完成", "待解决", "明日计划" });
                        }
                        else if (tiny) second.ShowRecognitionSettings();
                        else if (labels)
                        {
                            second.Note.Theme = "dark"; second.Render(); second.PickProject(null, false, delegate { }, null);
                        }
                        else if (!pair) second.PickProject(null, true, delegate { }, null);
                        else
                        {
                            second.Note.Title = "调研"; second.Note.Theme = "dark"; second.Note.FontSize = 14;
                            second.Render();
                        }
                        Draw(drawing, second, w + 40, 20);
                    }
                }
                RenderTargetBitmap bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
                bitmap.Render(canvas);
                PngBitmapEncoder encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (FileStream stream = File.Create(output)) encoder.Save(stream);
            }
        }

        static void Draw(DrawingContext drawing, Window window, double x, double y)
        {
            FrameworkElement root = (FrameworkElement)window.Content;
            root.Measure(new Size(window.Width, window.Height));
            root.Arrange(new Rect(0, 0, window.Width, window.Height)); root.UpdateLayout();
            var snapshot = new RenderTargetBitmap((int)window.Width * 2, (int)window.Height * 2, 192, 192, PixelFormats.Pbgra32);
            snapshot.Render(root);
            drawing.DrawImage(snapshot, new Rect(x, y, window.Width, window.Height));
        }
    }
}
