using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    public sealed partial class TaskComposer
    {
        // A preview never writes into the real project list. Build the same
        // directory for the picker, passive hints and the final Enter action.
        Dictionary<DraftRow, InputWorkflow> Routes()
        {
            var routes = new Dictionary<DraftRow, InputWorkflow>();
            var store = controller.Store;
            var reference = ReferenceDay;
            NoteStore catalog = null;
            foreach (var row in rows)
            {
                var flow = InputWorkflow.Read(row.Draft, store, row.ReferenceDay == reference ? row.Model : null, reference);
                routes.Add(row, flow);
                if (flow.Error != null || !flow.CreatesProject) continue;
                if (!flow.AddsTask || rows.Count == 1)
                {
                    flow.Proposed = flow.PendingProject(store, row.Draft);
                    continue;
                }
                if (catalog == null) catalog = new NoteStore { Projects = store.Projects.ToList() };
                var staged = InputWorkflow.FindProject(catalog, flow.Intent.ProjectName, true);
                if (staged == null)
                {
                    staged = flow.PendingProject(catalog, row.Draft);
                    catalog.Projects.Add(staged);
                }
                flow.Proposed = staged;
            }
            // Allow an explicit "create" line and references to it anywhere
            // in a multi-line paste, even if the reference precedes creation.
            if (catalog != null)
                foreach (var row in rows)
                {
                    var original = routes[row];
                    if (original.CreatesProject || original.Project != null || original.ProjectOverridden) continue;
                    var flow = InputWorkflow.Read(row.Draft, catalog, row.ReferenceDay == reference ? row.Model : null, reference);
                    if (flow.RoutesTask && flow.Project != null && !store.Projects.Contains(flow.Project))
                        routes[row] = flow;
                }
            return routes;
        }

        InputWorkflow Workflow(DraftRow row)
        {
            InputWorkflow flow;
            return Routes().TryGetValue(row, out flow) ? flow : InputWorkflow.Read(row.Draft, controller.Store, null, ReferenceDay);
        }

        internal InputWorkflow CurrentWorkflow(TaskDraft draft)
        {
            var row = rows.FirstOrDefault(r => r.Draft == draft);
            return row != null ? Workflow(row) : InputWorkflow.Read(draft, controller.Store, null, ReferenceDay);
        }

        void RefreshRoutes()
        {
            var routes = Routes();
            foreach (var row in rows) RefreshInsight(row, routes[row]);
        }

        void PickDraftProject(DraftRow row)
        {
            var draft = row.Draft;
            var flow = Workflow(row);
            var target = flow.RoutesTask && flow.Error == null ? flow.Destination : null;
            var pending = target != null && !controller.Store.Projects.Contains(target) ? target : null;
            string selected = target == null ? EffectiveProject(draft) : target.Id;
            owner.PickProject(selected, false, delegate(string id) {
                if (!rows.Contains(row) || !owner.Note.Drafts.Contains(draft)) return;
                var current = Workflow(row);
                if ((pending != null && id == pending.Id) || (current.RoutesTask &&
                    !current.ProjectOverridden && current.Project != null && current.Project.Id == id))
                {
                    draft.OverrideForProject = null;
                }
                else
                {
                    draft.ProjectId = id;
                    draft.ProjectChosen = true;
                    draft.OverrideForProject = current.RoutesTask ? current.Intent.ProjectName : null;
                    // If recognition is still running, it must not replace a
                    // deliberate choice made after the request was started.
                    if (row.Pending != null && !current.RoutesTask) Cancel(row);
                }
                RefreshRoutes(); UpdateRow(row); controller.Changed();
            }, row.Input, pending);
        }
    }
}
