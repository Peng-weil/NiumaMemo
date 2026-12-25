using System;
using System.Windows;
using System.Windows.Controls;

namespace LightNote
{
    public sealed partial class TaskComposer
    {
        // Opening an old journal date should not backdate a newly captured deadline.
        DateTime ReferenceDay { get { return controller.SchedulingDay(owner.SelectedDay); } }
        TaskDraft Prepare(DraftRow row)
        {
            return TaskRecognition.Prepare(row.Draft, ReferenceDay,
                row.ReferenceDay == ReferenceDay ? row.Model : null);
        }

        Grid CreateSuggestion(DraftRow row, int index)
        {
            var strip = row.Suggestion = new Grid { Margin = new Thickness(0, 1, 0, 0) };
            for (int n = 0; n < 4; n++)
                strip.ColumnDefinitions.Add(new ColumnDefinition { Width = n == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            strip.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if ((e.PreviousSize.Width < 355) != (e.NewSize.Width < 355)) RefreshInsight(row);
            };
            row.ProposedDate = Ui.Button("", "调整识别日期 " + index, delegate { ChooseDate(row); });
            row.ProposedDate.FontSize = 11.5; row.ProposedDate.MinHeight = 21;
            row.ProposedDate.Padding = new Thickness(2, 0, 5, 0);
            row.Milestone = new Border { Margin = new Thickness(1, 0, 3, 0) };
            row.Analyze = Ui.Button("AI 识别", "AI 识别 " + index, delegate { Analyze(row); });
            row.Analyze.FontSize = 11.5; row.Analyze.MinHeight = 21; row.Analyze.Padding = new Thickness(4, 0, 4, 0);
            row.Dismiss = Ui.IconButton("close", "保留原文 " + index, "#667287", delegate
            {
                Cancel(row); row.Model = null; row.Draft.SkipRecognition = true;
                RefreshInsight(row); controller.Changed(); row.Input.Focus();
            });
            row.Dismiss.ToolTip = "忽略识别，按原文添加";
            row.Dismiss.Width = row.Dismiss.Height = row.Dismiss.MinHeight = 21;
            row.Dismiss.Padding = new Thickness(2);
            // The flexible column separates the date from the badge.
            Grid.SetColumn(row.Milestone, 2); Grid.SetColumn(row.Dismiss, 3);
            strip.Children.Add(row.ProposedDate); strip.Children.Add(row.Milestone); strip.Children.Add(row.Dismiss);
            return strip;
        }

        void RefreshInsight(DraftRow row)
        {
            if (row.ReferenceDay != ReferenceDay)
            {
                Cancel(row); row.Model = null; row.ReferenceDay = ReferenceDay;
            }
            TaskInsight insight = row.Preview = Prepare(row).Insight;
            var d = row.Draft;
            bool configured = controller.Models != null && controller.Models.Configured;
            var p = Palette.Get(owner.Note.Theme);
            row.Add.ToolTip = d.Repeat == null && configured && controller.AutomaticRecognition && !d.SkipRecognition &&
                !d.PreviewAttempted && d.Text.Length <= 3000 ?
                (rows.Count == 1 ? "添加后自动识别 · Enter" : "只添加这一条并自动识别") :
                (rows.Count == 1 ? "添加任务 · Enter" : "只添加这一条");
            row.Analyze.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;
            row.Analyze.IsEnabled = configured && d.Repeat == null && !String.IsNullOrWhiteSpace(d.Text) && d.Text.Length <= 3000;
            row.Analyze.Content = row.Pending != null ? "取消" : row.Model != null ? "AI ✓" : "AI";
            row.Analyze.FontWeight = FontWeights.SemiBold;
            row.Analyze.Foreground = Ui.Brush(p.Accent);
            row.Analyze.Background = Ui.Brush(row.Pending != null || row.Model != null ? "#30828282" : "#16828282");
            ToolTipService.SetShowOnDisabled(row.Analyze, true);
            row.Analyze.ToolTip = !configured ? null : row.Pending != null ? "正在识别，点击取消" :
                row.Model != null ? "已识别，点击改用本地结果，添加时不再发送" :
                d.Repeat != null ? "重复任务使用手动设置" : String.IsNullOrWhiteSpace(d.Text) ?
                (controller.AutomaticRecognition ? "添加后自动识别，也可以先点 AI 预览" : "输入后点击 AI 预览") :
                d.Text.Length > 3000 ? "AI 一次最多识别 3000 字" :
                (controller.AutomaticRecognition && !d.PreviewAttempted && !d.SkipRecognition ?
                    "添加后自动识别，点击可提前预览" : "点击识别本条任务") +
                    " · 仅发送本条和日期给" + ModelClient.Providers[controller.Models.Provider];
            // Keep quantities in the sentence without duplicating them in a second line.
            bool suggestion = insight != null && (insight.DueOn != null || insight.NeedsDate || insight.DateLabel != null);
            row.Suggestion.Visibility = suggestion ? Visibility.Visible : Visibility.Collapsed;
            if (!suggestion) return;
            row.Dismiss.Content = Ui.Glyph("close", p.Muted, 14);
            Ui.Milestone(row.Milestone, insight.DateLabel, p);
            DateTime due;
            bool showDate = Planner.TryDate(insight.DueOn, owner.SelectedDay, out due);
            row.ProposedDate.Visibility = showDate || insight.NeedsDate ? Visibility.Visible : Visibility.Collapsed;
            if (showDate || insight.NeedsDate)
            {
                bool detailed = insight.DateLabel != null;
                bool narrow = row.Suggestion.ActualWidth < 355;
                string prefix = insight.MonthOnly ? (narrow ? "计划 " : "计划截止  ") :
                    insight.Tentative && detailed ? (narrow ? "计划 " : "计划截止日  ") : "";
                string when = insight.MonthOnly ? TaskRecognition.MonthText(due) : TaskRecognition.DateText(due, owner.SelectedDay, detailed);
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(Ui.Glyph("calendar", p.Accent, 13));
                line.Children.Add(Ui.Text(" " + (insight.NeedsDate ? "日期待确认" : prefix + when), 11.5, p.Accent));
                row.ProposedDate.Content = line;
                row.ProposedDate.ToolTip = insight.NeedsDate ? "时间已经过去或不明确，点击选择日期。直接添加会保留原文，不设截止日。" :
                    insight.MonthOnly ? "只指定了月份，点击可选具体日期" :
                    (insight.Tentative ? "计划截止日 " : "截止日期 ") + insight.DueOn + " · 点击修改";
            }
            row.Suggestion.ToolTip = "将添加  " + insight.Title;
        }

        void ChooseDate(DraftRow row)
        {
            var draft = row.Draft;
            DateTime initial;
            string key = draft.DueOn ?? (row.Preview == null ? null : row.Preview.DueOn);
            bool hasDate = Planner.TryDate(key, owner.SelectedDay, out initial);
            string prompt = row.Preview != null && row.Preview.Tentative ? "计划截止日" : "截止日期";
            owner.PickDate(hasDate ? initial : owner.SelectedDay, true, prompt, delegate(DateTime? value)
            {
                Cancel(row);
                draft.DueOn = value.HasValue ? Planner.DateKey(value.Value) : null;
                draft.NoAutoDate = !value.HasValue && !String.IsNullOrWhiteSpace(draft.Text);
                if (value.HasValue) draft.Repeat = null;
                ApplyAppearance(); controller.Changed();
            }, row.Input, hasDate && (row.Preview == null || !row.Preview.MonthOnly));
        }

        internal void ResetModel()
        {
            foreach (var row in rows) { Cancel(row); row.Model = null; row.Draft.PreviewAttempted = false; RefreshInsight(row); }
        }
        void CancelAll()
        {
            foreach (var row in rows)
                if (row.Pending != null) { Cancel(row); RefreshInsight(row); }
        }
        static void Cancel(DraftRow row)
        {
            RecognitionRequest old = row.Pending; row.Pending = null;
            if (old != null) old.Cancel();
        }
        async void Analyze(DraftRow row)
        {
            if (row.Pending != null || row.Model != null)
            {
                Cancel(row); row.Model = null; RefreshInsight(row); row.Input.Focus(); return;
            }
            if (controller.Models == null || !controller.Models.Configured || row.Draft.Repeat != null) return;
            string text = row.Draft.Text;
            DateTime day = ReferenceDay;
            var request = new RecognitionRequest();
            {
                row.Draft.PreviewAttempted = true;
                row.Pending = request; RefreshInsight(row);
                try
                {
                    request.Response = controller.Models.AnalyzeAsync(text, day, request.Token);
                    var result = await request.Response;
                    if (request != row.Pending || row.Draft.Text != text || day != ReferenceDay) return;
                    TaskInsight prior = row.Preview;
                    row.Model = result; row.Draft.SkipRecognition = false;
                    if (result == null || (!result.NeedsDate && result.DateLabel == null && result.Metric == null && result.DueOn == null))
                    { row.Model = null; owner.Notice("未找到更多日期或节点，保留当前输入"); }
                    else
                    {
                        var updated = Prepare(row).Insight;
                        if (updated == null) { row.Model = null; owner.Notice("保留当前输入和手动设置"); }
                        else if (updated.NeedsDate) owner.Notice("请确认日期，未自动设置过去的时间");
                        else if (updated.DueOn == null && updated.DateLabel == null) owner.Notice("任务要求已保留在原句中");
                        else if (prior != null && prior.DueOn == updated.DueOn && prior.Metric == updated.Metric &&
                            prior.DateLabel == updated.DateLabel && prior.Title == updated.Title)
                            owner.Notice("AI 已核对，与当前结果一致");
                        else owner.Notice("AI 已识别，请核对后添加");
                    }
                    if (row.Analyze.IsKeyboardFocused) row.Input.Focus();
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    if (!request.Transferred && request == row.Pending)
                        owner.Notice(e is InvalidOperationException || e is ArgumentException ? e.Message : "识别失败，保留当前输入");
                }
                finally
                {
                    if (request == row.Pending) { row.Pending = null; RefreshInsight(row); }
                    if (!request.Transferred) request.Dispose();
                }
            }
        }
    }
}
