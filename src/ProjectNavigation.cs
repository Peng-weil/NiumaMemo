using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LightNote
{
    public sealed partial class NoteWindow
    {
        ProjectBar projects;
        Grid projectStatus;
        Button jumpButton;
        TextBlock staticCount, pendingCount, lateCount, jumpCaption;
        Border jumpIcon;

        Grid BuildTaskStatus()
        {
            projectStatus = new Grid { Margin = new Thickness(5, 0, 0, 0) };
            staticCount = Ui.Text("", 11, "#686967");
            staticCount.Margin = new Thickness(4, 0, 4, 0);
            AutomationProperties.SetAutomationId(staticCount, "PendingCount");
            projectStatus.Children.Add(staticCount);
            jumpButton = Ui.Button("", "定位最早到期的任务", delegate { board.JumpToDue(); });
            jumpButton.Focusable = false;
            jumpButton.MinHeight = 23; jumpButton.Padding = new Thickness(3, 1, 3, 1);
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            pendingCount = Ui.Text("", 11, "#686967");
            lateCount = Ui.Text("", 11, "#B7493A");
            jumpCaption = Ui.Text("", 11, "#202020");
            jumpCaption.FontWeight = FontWeights.SemiBold; jumpCaption.MinWidth = 47;
            jumpCaption.TextAlignment = TextAlignment.Center;
            jumpCaption.Margin = new Thickness(8, 0, 0, 0);
            jumpIcon = new Border { Margin = new Thickness(2, 0, 0, 0) };
            line.Children.Add(pendingCount); line.Children.Add(lateCount); line.Children.Add(jumpCaption);
            line.Children.Add(jumpIcon);
            // Keep room for the save indicator even with a long count at minimum window width.
            jumpButton.Content = new Viewbox { Child = line, StretchDirection = StretchDirection.DownOnly, MaxWidth = 158 };
            projectStatus.Children.Add(jumpButton);
            return projectStatus;
        }

        void UpdateProjectStrip()
        {
            // Keep the existing sort control reachable after dragging a date, even without projects.
            projects.Visibility = Note.View == "tasks" && (controller.Store.Projects.Count != 0 || Note.ManualDeadlineOrder)
                ? Visibility.Visible : Visibility.Collapsed;
        }
        public void RefreshPlanner()
        {
            UpdateProjectStrip();
            projects.Refresh(); composer.UpdateProjects(); board.Refresh(selectedDay);
            RefreshTaskStatus();
            if (planEditor != null) planEditor.RefreshProject();
        }
        internal void RefreshTaskStatus()
        {
            projectStatus.Visibility = Note.View == "tasks" && board.HasTasks ? Visibility.Visible : Visibility.Collapsed;
            staticCount.Visibility = board.HasDue ? Visibility.Collapsed : Visibility.Visible;
            jumpButton.Visibility = board.HasDue ? Visibility.Visible : Visibility.Collapsed;
            staticCount.Text = pendingCount.Text = "待办 " + board.PendingCount;
            staticCount.Foreground = pendingCount.Foreground = Ui.Brush(palette.Muted);
            lateCount.Text = board.LateCount == 0 ? "" : " · 逾期 " + board.LateCount;
            lateCount.Foreground = Ui.Brush(palette.Key == "dark" ? "#FFA399" : "#B7493A");
            jumpCaption.Text = board.ShowingJump ? "已定位" : board.EarliestLabel;
            jumpCaption.Foreground = Ui.Brush(palette.Ink);
            jumpIcon.Child = board.HasDue ? Ui.Glyph(board.ShowingJump ? "check" : "right", palette.Ink, 12) : null;
            jumpButton.ToolTip = board.JumpTip;
            AutomationProperties.SetHelpText(jumpButton, pendingCount.Text + lateCount.Text + " · " + jumpCaption.Text);
        }

        public void FilterProjects(string id)
        {
            board.CommitEditing();
            if (id != null && id != Project.Unclassified && Project.Find(controller.Store, id) == null) return;
            Note.ProjectFilter = id; DismissNotice(); RefreshPlanner(); controller.Changed(); FocusComposer();
        }
        internal void MoveProject(string from, string to)
        {
            board.CommitEditing();
            if (!ProjectOrder.Move(Note, controller.Store, from, to)) return;
            RefreshPlanner(); board.ScrollToTop(); controller.Changed(); FocusComposer();
        }
        public void PickProject(string selected, bool filtering, Action<string> choose, IInputElement back, Project pending = null)
        {
            var picker = new ProjectPicker(controller, palette, selected, filtering, selectedDay, delegate(string id)
            {
                CloseOverlay(true);
                if (id != null && id != Project.Unclassified && Project.Find(controller.Store, id) == null &&
                    (pending == null || id != pending.Id))
                { Notice("项目已移除，请重新选择"); return; }
                choose(id);
            }, delegate { CloseOverlay(true); }, Note.Id, filtering ? (Action<bool>)(byProject =>
            {
                CloseOverlay(false);
                Note.GroupByProject = byProject;
                Note.ManualDeadlineOrder = false;
                FilterProjects(null);
            }) : null, pending, reviewEditor == null ? null :
                (Func<string, int, Project>)((name, color) => pending = reviewEditor.StageProject(name, color)));
            ShowOverlay(picker, 286, back);
        }
        string ProjectName(string id)
        {
            Project project = Project.Find(controller.Store, id);
            return project == null ? "未分类" : project.Name;
        }
        internal void AssignProject(PlannerTask task, IInputElement back)
        {
            PickProject(task.ProjectId, false, delegate(string id)
            {
                controller.Tasks.SetProject(task, id);
                RevealProject(task);
                Notice("已移至「" + ProjectName(id) + "」");
            }, back);
        }
    }
}
