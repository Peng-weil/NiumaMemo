using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace LightNote
{
    // A preview already in flight can follow its input into the saved row.
    // The preview and the committed task share one HTTP request.
    internal sealed class RecognitionRequest : IDisposable
    {
        readonly CancellationTokenSource source = new CancellationTokenSource();
        internal bool Transferred;
        internal Task<TaskInsight> Response;
        internal CancellationToken Token { get { return source.Token; } }
        internal void Cancel() { source.Cancel(); }
        public void Dispose() { source.Dispose(); }
    }

    internal sealed class SubmittedTask
    {
        internal TaskDraft Source, Prepared;
        internal DateTime ReferenceDay;
        internal RecognitionRequest Request;
        internal bool Automatic;
    }

    public sealed partial class Controller
    {
        readonly Dictionary<PlannerTask, RecognitionRequest> analyzing = new Dictionary<PlannerTask, RecognitionRequest>();
        readonly Dictionary<PlannerTask, string> recognitionMessages = new Dictionary<PlannerTask, string>();
        readonly SemaphoreSlim slots = new SemaphoreSlim(2, 2);

        internal Controller(Application app, NoteStore store, Persistence persistence, EventWaitHandle showSignal,
            bool withTray, DateTime? referenceDay, ModelClient client)
            : this(app, store, persistence, showSignal, withTray, referenceDay)
        {
            Models = client;
        }

        internal bool AutomaticRecognition
        { get { return Models != null && Models.Configured && !Store.ManualRecognitionOnly; } }

        internal string RecognitionStatus(PlannerTask task)
        {
            if (analyzing.ContainsKey(task)) return "正在识别";
            string message;
            return recognitionMessages.TryGetValue(task, out message) ? message : null;
        }

        internal void CancelRecognition(PlannerTask task)
        {
            recognitionMessages.Remove(task);
            RecognitionRequest pending;
            if (!analyzing.TryGetValue(task, out pending)) return;
            analyzing.Remove(task);
            pending.Cancel();
        }

        void StopRecognition()
        {
            foreach (var task in analyzing.Keys.ToArray()) CancelRecognition(task);
            recognitionMessages.Clear();
            if (!Exiting) RefreshRecognitionRows();
        }

        void RefreshRecognitionRows()
        {
            foreach (var window in windows.Values) window.RefreshPlanner();
        }

        // Only the composer calls this after a user commit. Loading, editing,
        // opening a date or undoing a deletion can never start a new request.
        internal void AfterSubmission(IList<PlannerTask> added, IList<SubmittedTask> inputs)
        {
            // Persist the new rows AND the cleared input before contacting any provider.
            bool saved = persistence != null && Flush();
            for (int i = 0; i < added.Count; i++)
            {
                var item = inputs[i];
                var task = added[i];
                if (!saved || Exiting || Models == null || !Models.Configured)
                {
                    if (item.Request != null) { item.Request.Cancel(); item.Request.Dispose(); }
                    continue;
                }
                if (item.Request == null && (!item.Automatic || !AutomaticRecognition))
                {
                    if (item.Prepared.Insight != null && item.Prepared.Insight.NeedsDate)
                        recognitionMessages[task] = "请确认日期";
                    continue;
                }
                var request = item.Request ?? new RecognitionRequest();
                analyzing[task] = request;
                // Return control to the input and let WPF paint the saved task first.
                App.Dispatcher.BeginInvoke(DispatcherPriority.Background,
                    new Action(delegate { RecognizeSaved(task, item, request); }));
            }
            RefreshRecognitionRows();
        }

        bool Current(PlannerTask task, SubmittedTask item, RecognitionRequest request)
        {
            RecognitionRequest current;
            return !Exiting && analyzing.TryGetValue(task, out current) && current == request &&
                Models != null && Models.Configured && Store.PlannerTasks.Contains(task) &&
                task.Repeat == null && !task.Done &&
                task.Text == item.Prepared.Text.Trim() && task.DueOn == item.Prepared.DueOn;
        }

        async void RecognizeSaved(PlannerTask task, SubmittedTask item, RecognitionRequest request)
        {
            bool acquired = false;
            string message = null;
            TaskDraft revised = null;
            try
            {
                if (request.Response == null)
                {
                    await slots.WaitAsync(request.Token);
                    acquired = true;
                    if (!Current(task, item, request) || !AutomaticRecognition) return;
                    request.Response = Models.AnalyzeAsync(item.Source.Text, item.ReferenceDay, request.Token);
                }
                TaskInsight reply = await request.Response;
                if (!Current(task, item, request) || request.Token.IsCancellationRequested) return;
                // Committed tasks can only receive date/label enrichment. A late
                // reply must never turn a saved task into an executable action.
                if (reply != null && reply.Command != null) return;
                revised = TaskRecognition.Prepare(item.Source, item.ReferenceDay, reply);
                if (revised.Insight != null && revised.Insight.NeedsDate) message = "请确认日期";
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                // Never expose model payloads or credentials in the UI.
                message = "识别失败，已保留本地结果";
            }
            finally
            {
                if (acquired) slots.Release();
                bool current = Current(task, item, request);
                RecognitionRequest active;
                if (analyzing.TryGetValue(task, out active) && active == request) analyzing.Remove(task);
                request.Dispose();
                if (current)
                {
                    if (message != null) recognitionMessages[task] = message;
                    if (revised != null && message == null && Tasks.ApplyRecognition(task, revised)) Flush();
                    else RefreshRecognitionRows();
                }
            }
        }
    }
}
