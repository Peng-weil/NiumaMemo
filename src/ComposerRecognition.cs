using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace LightNote
{
    public sealed partial class TaskComposer
    {
        // Opening an old journal date should not backdate a newly captured deadline.
        DateTime ReferenceDay { get { return controller.SchedulingDay(owner.SelectedDay); } }

        Grid CreateSuggestion(DraftRow row, int index)
        {
            var strip = row.Suggestion = new Grid { Margin = new Thickness(0, 1, 0, 0) };
            strip.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            strip.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int n = 0; n < 4; n++)
                strip.ColumnDefinitions.Add(new ColumnDefinition { Width = n == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            row.ActionHint = Ui.Text("", 11.5, "#686967");
            row.ActionHint.TextTrimming = TextTrimming.CharacterEllipsis;
            row.ActionHint.Margin = new Thickness(1, 0, 3, 0);
            var actionRow = new Grid();
            actionRow.ColumnDefinitions.Add(new ColumnDefinition());
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumnSpan(actionRow, 3); strip.Children.Add(actionRow);
            actionRow.Children.Add(row.ActionHint);
            row.UseWritten = Ui.Button("按文字", "按文字选择项目 " + index, delegate {
                row.Draft.OverrideForProject = null;
                RefreshRoutes(); controller.Changed(); row.Input.Focus();
            });
            row.UseWritten.MinHeight = 20; row.UseWritten.FontSize = 11.5;
            row.UseWritten.Padding = new Thickness(5, 0, 5, 0);
            Grid.SetColumn(row.UseWritten, 1); actionRow.Children.Add(row.UseWritten);
            strip.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if ((e.PreviousSize.Width < 355) != (e.NewSize.Width < 355) && rows.Contains(row))
                    RefreshInsight(row, Workflow(row));
            };
            row.ProposedDate = Ui.Button("", "调整识别日期 " + index, delegate { ChooseDate(row); });
            row.ProposedDate.FontSize = 11.5; row.ProposedDate.MinHeight = 21;
            row.ProposedDate.Padding = new Thickness(2, 0, 5, 0);
            row.TagButton = TagViews.Create("编辑草稿标签 " + index, delegate { EditDraftTags(row); });
            row.TagButton.MaxWidth = 134;
            row.Analyze = Ui.Button("AI 识别", "AI 识别 " + index, delegate { Analyze(row); });
            row.Analyze.FontSize = 11.5; row.Analyze.MinHeight = 21; row.Analyze.Padding = new Thickness(4, 0, 4, 0);
            row.Dismiss = Ui.IconButton("close", "保留原文 " + index, "#667287", delegate
            {
                Cancel(row); row.Model = null; row.Draft.Tags = null; row.Draft.OverrideForProject = null;
                row.Draft.SkipRecognition = true;
                RefreshInsight(row); controller.Changed(); row.Input.Focus();
            });
            row.Dismiss.ToolTip = "忽略指令和日期，按原文添加";
            row.Dismiss.Width = row.Dismiss.Height = row.Dismiss.MinHeight = 21;
            row.Dismiss.Padding = new Thickness(2);
            // The flexible column separates the date from the badge.
            Grid.SetColumn(row.TagButton, 2); Grid.SetColumn(row.Dismiss, 3);
            strip.Children.Add(row.ProposedDate); strip.Children.Add(row.TagButton); strip.Children.Add(row.Dismiss);
            return strip;
        }

        static List<MemoTag> DraftTags(DraftRow row)
        {
            return row.Draft.Tags == null ? MemoTag.Recognized(row.Preview) :
                MemoTag.ForDate(row.Draft.Tags, row.Preview == null ? row.Draft.DueOn : row.Preview.DueOn);
        }

        void EditDraftTags(DraftRow row)
        {
            Cancel(row);
            RefreshInsight(row);
            var before = DraftTags(row);
            owner.ShowTags(before, row.Input, delegate(List<MemoTag> values) {
                row.Draft.Tags = MemoTag.Edited(before, values);
                RefreshInsight(row); controller.Changed();
            });
        }

        void RefreshInsight(DraftRow row)
        { if (rows.Contains(row)) RefreshRoutes(); }

        void ShowSchedule(DraftRow row, InputWorkflow flow, Palette p)
        {
            string repeat = row.Draft.Repeat ?? flow.Rule;
            string first = row.Draft.ScheduleFrom ?? flow.RuleFrom;
            DateTime date;
            bool dated = Planner.TryDate(row.Draft.DueOn, owner.SelectedDay, out date);
            row.Date.Content = dated ? (object)TaskRecognition.DateText(date, owner.SelectedDay, false) : Ui.Glyph("calendar", p.Muted, 15);
            row.Date.ToolTip = repeat != null ? "开始日期 " + (first ?? Planner.DateKey(ReferenceDay)) :
                dated ? "截止日期 " + row.Draft.DueOn : "设置截止日期";
            row.Repeat.Content = repeat == null ? (object)Ui.Glyph("repeat", p.Muted, 15) :
                WorkDates.ShortRule(repeat);
            row.Repeat.ToolTip = repeat == null ? "设置重复 · 可自定义间隔或一周多天" :
                WorkDates.RuleLabel(repeat) + " · 修改重复方式";
            row.Date.Foreground = Ui.Brush(repeat != null || dated ? p.Accent : p.Muted);
            row.Repeat.Foreground = Ui.Brush(repeat != null ? p.Accent : p.Muted);
            System.Windows.Automation.AutomationProperties.SetHelpText(row.Date, row.Date.ToolTip.ToString());
        }

        void RefreshInsight(DraftRow row, InputWorkflow flow)
        {
            if (row.ReferenceDay != ReferenceDay)
            {
                Cancel(row); row.Model = null; row.ReferenceDay = ReferenceDay;
            }
            var d = row.Draft;
            ShowProject(row, flow);
            TaskInsight insight = row.Preview = flow.AddsTask && flow.Error == null ?
                TaskRecognition.Prepare(flow.Source(d), ReferenceDay, row.Model).Insight : null;
            bool configured = controller.Models != null && controller.Models.Configured;
            var p = Palette.Get(owner.Note.Theme);
            ShowSchedule(row, flow, p);
            string repeat = d.Repeat ?? flow.Rule;
            row.Add.ToolTip = !flow.UnsupportedRepeat && repeat == null && configured && controller.AutomaticRecognition && !d.SkipRecognition && d.Tags == null &&
                !d.PreviewAttempted && d.Text.Length <= 3000 ?
                (rows.Count == 1 ? "识别后确认添加 · Enter" : "只添加这一条并自动识别") :
                (rows.Count == 1 ? "添加任务 · Enter" : "只添加这一条");
            row.Analyze.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;
            row.Analyze.IsEnabled = row.Pending != null || (configured && !flow.UnsupportedRepeat && repeat == null && !String.IsNullOrWhiteSpace(d.Text) && d.Text.Length <= 3000);
            bool waiting = rows.Count == 1 && row.Pending != null;
            row.Add.IsEnabled = !waiting && !String.IsNullOrWhiteSpace(d.Text);
            row.Analyze.Content = waiting ? "跳过" : row.Pending != null ? "取消" : row.Model != null ? "AI ✓" : "AI";
            row.Analyze.FontWeight = FontWeights.SemiBold;
            row.Analyze.Foreground = Ui.Brush(p.Accent);
            row.Analyze.Background = Ui.Brush(row.Pending != null || row.Model != null ? "#30828282" : "#16828282");
            ToolTipService.SetShowOnDisabled(row.Analyze, true);
            row.Analyze.ToolTip = !configured ? null : waiting ? "停止等待 AI，直接核对本地结果" :
                row.Pending != null ? "正在识别，点击取消" :
                row.Model != null ? "已识别，点击改用本地结果，添加时不再发送" :
                flow.UnsupportedRepeat ? "请手选重复方式或拆成多条" :
                repeat != null ? "循环已在本机识别，回车可修改重复方式和开始日期" : String.IsNullOrWhiteSpace(d.Text) ?
                (controller.AutomaticRecognition ? "回车自动识别，核对后添加" : "输入后点击 AI 识别") :
                d.Text.Length > 3000 ? "AI 一次最多识别 3000 字" :
                (controller.AutomaticRecognition && !d.PreviewAttempted && !d.SkipRecognition && d.Tags == null ?
                    "点击或回车识别，核对后添加" : "点击识别本条任务") +
                    " · 仅发送本条和日期给" + ModelClient.Providers[controller.Models.Provider];
            string action = flow.Error ?? flow.Caption;
            if (flow.UnsupportedRepeat) action = "暂不支持这种周期，可手选或拆成多条";
            if (repeat != null && flow.AddsTask && flow.Error == null && !String.IsNullOrWhiteSpace(d.Text))
            {
                DateTime start;
                if (!Planner.TryDate(d.ScheduleFrom ?? flow.RuleFrom, ReferenceDay, out start)) start = ReferenceDay;
                DateTime? next = Recurrence.Next(repeat, start, start);
                string route = flow.Intent == null ? null : flow.Describe();
                action = (String.IsNullOrEmpty(route) ? "" : route + " · ") + WorkDates.RuleLabel(repeat) +
                    (next.HasValue ? " · 首次 " + TaskRecognition.DateText(next.Value, ReferenceDay, true) : " · 请核对开始日期");
            }
            if (waiting) action = "AI 正在识别…";
            else if (action == null && flow.Intent == null && !d.SkipRecognition && InputWorkflow.MayNeedModel(d.Text) &&
                (row.Pending != null || (controller.AutomaticRecognition && !d.PreviewAttempted && d.Repeat == null)))
                action = row.Pending != null ? "AI 正在识别操作…" : "回车让 AI 识别操作";
            row.ActionHint.Text = action ?? "";
            row.UseWritten.Visibility = flow.ProjectOverridden ? Visibility.Visible : Visibility.Collapsed;
            row.UseWritten.Foreground = Ui.Brush(p.Accent);
            row.UseWritten.ToolTip = flow.ProjectOverridden ? "按文字使用「" + flow.Intent.ProjectName + "」" : null;
            row.ActionHint.Foreground = Ui.Brush(flow.Error == null ? p.Accent : p.Key == "dark" ? "#FFA399" : "#A43D33");
            row.ActionHint.ToolTip = action;
            row.Add.Content = action != null && !flow.AddsTask ? Ui.Glyph("right", p.Paper, 15) : Ui.Icon("plus", p.Paper);
            if (action != null) row.Add.ToolTip = action + (flow.Error == null ? " · Enter" : "");
            var tags = DraftTags(row);
            bool hasFields = tags.Count > 0 || d.Tags != null || (insight != null && (insight.DueOn != null || insight.NeedsDate));
            bool suggestion = action != null || hasFields;
            row.Suggestion.Visibility = suggestion ? Visibility.Visible : Visibility.Collapsed;
            if (!suggestion) return;
            row.Dismiss.Content = Ui.Glyph("close", p.Muted, 14);
            row.Suggestion.ToolTip = action;
            row.ActionHint.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetRow(row.TagButton, action == null ? 0 : 1);
            Grid.SetRow(row.ProposedDate, action == null ? 0 : 1);
            TagViews.Render(row.TagButton, tags, p, hasFields);
            if (insight == null)
            {
                row.ProposedDate.Visibility = Visibility.Collapsed;
                return;
            }
            DateTime due;
            bool showDate = Planner.TryDate(insight.DueOn, owner.SelectedDay, out due);
            row.ProposedDate.Visibility = showDate || insight.NeedsDate ? Visibility.Visible : Visibility.Collapsed;
            if (showDate || insight.NeedsDate)
            {
                string prefix = row.Suggestion.ActualWidth < 355 ? "" : "截止日期  ";
                string when = insight.MonthOnly ? TaskRecognition.MonthText(due) : TaskRecognition.DateText(due, owner.SelectedDay, true);
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(Ui.Glyph("calendar", p.Accent, 13));
                line.Children.Add(Ui.Text(" " + (insight.NeedsDate ? "日期待确认" : prefix + when), 11.5, p.Accent));
                row.ProposedDate.Content = line;
                row.ProposedDate.ToolTip = insight.NeedsDate ? "时间已经过去或不明确，点击选择日期。直接添加会保留原文，不设截止日期。" :
                    insight.MonthOnly ? "只指定了月份，点击可选具体日期" :
                    "截止日期 " + insight.DueOn + (insight.Tentative ? " · 弹性安排，不标记逾期" : "") + " · 点击修改";
            }
            row.Suggestion.ToolTip = (action == null ? "" : action + "\n") + "将添加  " + insight.Title;
        }

        void ChooseDate(DraftRow row)
        {
            var draft = row.Draft;
            DateTime initial;
            var flow = Workflow(row);
            string repeat = draft.Repeat ?? flow.Rule;
            if (repeat != null)
            {
                if (!Planner.TryDate(draft.ScheduleFrom ?? flow.RuleFrom, ReferenceDay, out initial)) initial = ReferenceDay;
                owner.PickDate(initial, false, "开始日期", delegate(DateTime? value) {
                    if (!value.HasValue) return;
                    if (value.Value < owner.SelectedDay) { owner.Notice("开始日期不能早于当前便签日期"); return; }
                    Cancel(row); row.Model = null;
                    draft.ScheduleFrom = Planner.DateKey(value.Value);
                    draft.Repeat = repeat;
                    draft.DueOn = null; draft.NoAutoDate = false;
                    ApplyAppearance(); controller.Changed();
                }, row.Input, scheduleStart: true);
                return;
            }
            string key = draft.DueOn ?? (row.Preview == null ? null : row.Preview.DueOn);
            bool hasDate = Planner.TryDate(key, owner.SelectedDay, out initial);
            owner.PickDate(hasDate ? initial : owner.SelectedDay, true, "截止日期", delegate(DateTime? value)
            {
                Cancel(row);
                draft.DueOn = value.HasValue ? Planner.DateKey(value.Value) : null;
                draft.NoAutoDate = !value.HasValue && !String.IsNullOrWhiteSpace(draft.Text);
                if (value.HasValue) { draft.Repeat = null; draft.ScheduleFrom = null; }
                ApplyAppearance(); controller.Changed();
            }, row.Input, hasDate && (row.Preview == null || !row.Preview.MonthOnly));
        }

        internal void ResetModel()
        {
            foreach (var row in rows) { Cancel(row); row.Model = null; row.Draft.PreviewAttempted = false; }
            RefreshRoutes();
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
        async void Analyze(DraftRow row, bool commandRequest = false)
        {
            if (rows.Count == 1 && row.Pending != null)
            {
                Cancel(row);
                RefreshInsight(row);
                var fallback = Workflow(row);
                if (fallback.AddsTask) Review(row, fallback, Snapshot(row, ReferenceDay, fallback), null);
                else row.Input.Focus();
                return;
            }
            if (row.Pending != null || row.Model != null)
            {
                Cancel(row); row.Model = null; RefreshInsight(row); row.Input.Focus(); return;
            }
            if (controller.Models == null || !controller.Models.Configured || row.Draft.Repeat != null) return;
            string text = row.Draft.Text;
            var local = Workflow(row);
            if (local.UnsupportedRepeat || local.Rule != null) return;
            string query = local.Intent != null && local.AddsTask && local.Error == null ? local.Body : text;
            DateTime day = ReferenceDay;
            var request = new RecognitionRequest();
            {
                row.Draft.PreviewAttempted = true;
                row.Pending = request; RefreshInsight(row);
                try
                {
                    request.Response = controller.Models.AnalyzeAsync(query, day, request.Token);
                    var result = await request.Response;
                    if (request != row.Pending || row.Draft.Text != text || day != ReferenceDay) return;
                    TaskInsight prior = row.Preview;
                    row.Model = result; row.Draft.SkipRecognition = false;
                    if (rows.Count == 1)
                    {
                        var current = Workflow(row);
                        if (current.AddsTask)
                        {
                            Review(row, current, Snapshot(row, day, current), null);
                            return;
                        }
                    }
                    if (result != null && result.Command != null)
                    {
                        var action = Workflow(row);
                        owner.Notice(action.Error ?? (action.Caption == null ? "保留当前输入" : "请核对操作，再按回车确认"));
                    }
                    else if (result == null || (result.RequestPrefix == null && !result.NeedsDate && !(result.SemanticNodes && prior != null && prior.ProjectEvent) &&
                        MemoTag.Recognized(result).Count == 0 && result.Metric == null && result.DueOn == null))
                    { row.Model = null; owner.Notice(commandRequest ? "没有识别到操作，再按回车可作为普通任务添加" : "未找到更多日期或节点，保留当前输入"); }
                    else
                    {
                        var updated = TaskRecognition.Prepare(Workflow(row).Source(row.Draft), day, result).Insight;
                        if (updated == null) { row.Model = null; owner.Notice("保留当前输入和手动设置"); }
                        else if (updated.NeedsDate) owner.Notice("请确认日期，未自动设置过去的时间");
                        else if (updated.DueOn == null && MemoTag.Recognized(updated).Count == 0) owner.Notice("任务要求已保留在原句中");
                        else if (prior != null && prior.DueOn == updated.DueOn && prior.Metric == updated.Metric &&
                            MemoTag.Same(MemoTag.Recognized(prior), MemoTag.Recognized(updated)) && prior.Title == updated.Title)
                            owner.Notice("AI 已核对，与当前结果一致");
                        else owner.Notice("AI 已识别，请核对后添加");
                    }
                    if (row.Analyze.IsKeyboardFocused) row.Input.Focus();
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    if (!request.Transferred && request == row.Pending && row.Draft.Text == text && day == ReferenceDay)
                    {
                        var current = Workflow(row);
                        if (rows.Count == 1 && current.AddsTask && !owner.OverlayOpen)
                            Review(row, current, Snapshot(row, day, current), "AI 识别失败，请核对本地结果");
                        else owner.Notice(e is InvalidOperationException || e is ArgumentException ? e.Message : "识别失败，保留当前输入");
                    }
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
