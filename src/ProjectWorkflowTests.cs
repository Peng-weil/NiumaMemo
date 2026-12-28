using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    static class ProjectWorkflowTests
    {
        static T Find<T>(DependencyObject element, string name) where T : FrameworkElement
        {
            var match = element as T;
            if (match != null && AutomationProperties.GetName(match) == name) return match;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                T child = Find<T>(VisualTreeHelper.GetChild(element, i), name);
                if (child != null) return child;
            }
            return null;
        }
        public static void Run(Action<bool,string> check)
        {
            var store = new NoteStore { Projects = Project.Samples() }; var note = new Note();
            note.Normalize(); store.Notes.Add(note);
            var controller = new Controller(Application.Current, store, null, null, false);
            var window = new NoteWindow(controller, note);
            try
            {
                var content = (FrameworkElement)window.Content;
                Action layOut = delegate
                {
                    content.Measure(new Size(370,410)); content.Arrange(new Rect(0,0,370,410)); content.UpdateLayout();
                };
                var a = store.Projects[0]; var b = store.Projects[1];
                window.FilterProjects(a.Id); layOut();
                var input = Find<TextBox>(content, "新增任务 1");
                input.Text = "项目草稿";
                window.FilterProjects(b.Id); layOut();
                check(note.Drafts[0].ProjectId == a.Id && note.Drafts[0].Text == input.Text,
                      "Switching projects does not reassign an unfinished draft.");
                Find<Button>(content, "添加任务 1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                input.Text = "下一条";
                Find<Button>(content, "添加任务 1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(store.PlannerTasks[0].ProjectId == a.Id && store.PlannerTasks[1].ProjectId == b.Id,
                      "The previous draft keeps its original project. The next entry uses the active filter.");
                var data = new DataObject(DataFormats.UnicodeText, "组装样件\n验证性能\n提交报告");
                input.RaiseEvent(new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText)); layOut();
                check(note.Drafts.Count == 3 && note.Drafts.All(d => d.ProjectId == b.Id),
                      "A multi-line paste keeps the chosen project on every draft.");
                note.Drafts[1].ProjectId = a.Id; note.Drafts[1].DueOn = Planner.DateKey(DateTime.Today.AddDays(4));
                note.Drafts[2].DueOn = Planner.DateKey(DateTime.Today.AddDays(9));
                Find<Button>(content, "添加全部草稿任务").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var selected = WorkDates.ForDay(store, DateTime.Today, a.Id);
                check(!selected[WorkGroup.Daily].Any() && selected[WorkGroup.Undated].Single() == store.PlannerTasks[0] &&
                      selected[WorkGroup.Soon].Single().Text == "验证性能" &&
                      selected[WorkGroup.Later].Count == 0 && WorkDates.ForDay(store,DateTime.Today)[WorkGroup.Later].Count == 1,
                      "Project filters keep undated tasks separate from today's routine and dated tasks.");
                controller.Tasks.Complete(store.PlannerTasks[0],true,DateTime.Today);
                check(WorkDates.ForDay(store,DateTime.Today,a.Id)[WorkGroup.Finished].Count == 1 &&
                      WorkDates.ForDay(store,DateTime.Today,b.Id)[WorkGroup.Finished].Count == 0,
                      "Completed tasks respect the same project filter as active tasks.");
                window.FilterProjects(null); layOut();
                Find<TextBox>(content,"新增任务 1").Text = "普通待办";
                Find<Button>(content, "添加任务 1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(WorkDates.ForDay(store,DateTime.Today,Project.Unclassified)[WorkGroup.Undated].Single().Text == "普通待办",
                      "A blank row in the all-project view does not inherit the previous filter.");
            }
            finally { controller.Exiting = true; window.Close(); controller.Dispose(); }
        }
    }
}
