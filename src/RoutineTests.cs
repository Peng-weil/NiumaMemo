using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;

namespace LightNote
{
    public static class RoutineTests
    {
        public static void Run(Action<bool, string> check)
        {
            DateTime friday = new DateTime(2027, 1, 8), saturday = friday.AddDays(1), monday = friday.AddDays(3);
            NoteStore store = new NoteStore();
            TaskService service = new TaskService(store);
            int changes = 0;
            service.Changed += delegate { changes++; };
            var tasks = service.Add(new[] {
                new TaskDraft { Text = "核对日程", Repeat = "daily" },
                new TaskDraft { Text = "发送日报", Repeat = "weekdays" },
                new TaskDraft { Text = "提交报告" }
            }, friday, "test");
            PlannerTask daily = tasks[0], workday = tasks[1], once = tasks[2];
            check(changes == 1 && !Planner.Daily(store, friday.AddDays(-1)).Any() &&
                Planner.Daily(store, saturday).SequenceEqual(new[] { daily, once }) &&
                Planner.Daily(store, saturday.AddDays(1)).SequenceEqual(new[] { daily, once }) &&
                Planner.Daily(store, monday).SequenceEqual(tasks),
                "Daily and Monday-Friday schedules respect creation dates and skip weekends only when requested.");

            service.Complete(daily, true, friday);
            service.Complete(daily, true, friday);
            service.Complete(workday, true, saturday);
            check(changes == 2 && Planner.Completed(store, friday).SequenceEqual(new[] { daily }) &&
                !Planner.Completed(store, saturday).Any() && !Planner.Daily(store, friday).Contains(daily) &&
                Planner.Daily(store, saturday).Contains(daily) && !service.Move(daily.Id, once.Id, true, friday),
                "Repeated checks, unscheduled completions and dragging a checked occurrence do not mutate the list.");

            service.Complete(daily, true, monday);
            check(Planner.DoneOn(daily, friday) && Planner.DoneOn(daily, monday) && Planner.HasDayMarker(store, monday) &&
                service.UndoCompletion() && !Planner.DoneOn(daily, monday) && Planner.DoneOn(daily, friday) &&
                !Planner.HasDayMarker(store, monday) && !service.CanUndoCompletion,
                "Undo changes only the selected occurrence and its calendar marker.");

            service.Complete(once, true, monday);
            check(!Planner.Completed(store, friday).Contains(once) && Planner.Completed(store, monday).Contains(once) &&
                !Planner.Completed(store, monday.AddDays(1)).Contains(once) && Planner.Daily(store, monday.AddYears(2)).Count(t => t == daily) == 1 &&
                store.PlannerTasks.Count == 3,
                "One-time completions stay on their actual date and missed recurring days do not generate a backlog.");

            service.SetDeadline(daily, monday);
            bool rejected = false;
            try
            {
                service.Add(new[] { new TaskDraft { Text = "A" }, new TaskDraft { Text = "B", Repeat = "daily", DueOn = Planner.DateKey(monday) } }, friday, "test");
            }
            catch (ArgumentException) { rejected = true; }
            check(rejected && store.PlannerTasks.Count == 3 && daily.Repeat == "daily" && daily.DueOn == null,
                "Conflicting schedules are rejected as a batch and a deadline cannot silently disable recurrence.");

            service.Complete(daily, true, saturday);
            service.SetRepeat(daily, null, saturday);
            check(daily.Done && daily.Repeat == null && Planner.DoneOn(daily, friday) && Planner.DoneOn(daily, saturday) &&
                !Planner.Daily(store, monday).Contains(daily) && service.UndoCompletion() &&
                Planner.DoneOn(daily, friday) && Planner.Daily(store, monday).Contains(daily),
                "Stopping a checked routine preserves history and keeps the last tick reversible.");

            service.SetDeadline(daily, monday);
            check(Planner.LongTerm(store, monday).Contains(daily) && !Planner.Daily(store, monday).Contains(daily) &&
                Planner.Completed(store, friday).Contains(daily) && !Planner.LongTerm(store, friday).Contains(daily),
                "A stopped routine can become a dated one-time task without overwriting past completions.");

            service.SetRepeat(daily, "weekdays", monday);
            service.Complete(daily, true, monday);
            long order = daily.Order;
            service.Remove(daily);
            bool removed = !store.PlannerTasks.Contains(daily) && !Planner.Completed(store, friday).Contains(daily);
            service.Add(new[] { new TaskDraft { Text = "新增" } }, monday, "test");
            check(removed && service.UndoCompletion() && !service.UndoCompletion() && store.PlannerTasks[0] == daily &&
                daily.Order == order && Planner.DoneOn(daily, monday) && Planner.DoneOn(daily, friday) &&
                store.PlannerTasks.Select(t => t.Order).Distinct().Count() == store.PlannerTasks.Count,
                "Delete and undo restore a whole routine, its original order and history even after another task was added.");

            NoteStore restored;
            using (MemoryStream stream = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(NoteStore));
                serializer.WriteObject(stream, store);
                stream.Position = 0;
                restored = (NoteStore)serializer.ReadObject(stream);
                restored.Normalize();
            }
            PlannerTask reopened = restored.PlannerTasks.Single(t => t.Id == daily.Id);
            check(reopened.Repeat == "weekdays" && reopened.DueOn == null && Planner.DoneOn(reopened, friday) && Planner.DoneOn(reopened, monday) &&
                Planner.Daily(restored, monday.AddDays(1)).Contains(reopened) && !Planner.Daily(restored, monday.AddDays(5)).Contains(reopened),
                "Recurring schedules and independent daily completions survive a JSON round trip.");
        }
    }
}
