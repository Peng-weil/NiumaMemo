using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    internal static class ProjectOrder
    {
        internal static bool Grouped(Note note, NoteStore store)
        { return note.GroupByProject && note.ProjectFilter == null && store.Projects.Count != 0; }

        internal static void Prune(Note note, HashSet<string> projects)
        {
            if (note.ProjectOrder == null) return;
            var seen = new HashSet<string>();
            note.ProjectOrder.RemoveAll(id => !projects.Contains(id) || !seen.Add(id));
            if (note.ProjectOrder.Count == 0) note.ProjectOrder = null;
        }

        // Resolve stable IDs against the current projects after rename, deletion,
        // sync or restore. New projects follow the user's existing shortcuts.
        internal static List<Project> Ordered(Note note, NoteStore store)
        {
            if (note == null || note.ProjectOrder == null || note.ProjectOrder.Count == 0)
                return store.Projects.ToList();
            var pending = store.Projects.ToDictionary(p => p.Id);
            var result = new List<Project>();
            foreach (string id in note.ProjectOrder)
            {
                Project project;
                if (id == null || !pending.TryGetValue(id, out project)) continue;
                result.Add(project); pending.Remove(id);
            }
            result.AddRange(store.Projects.Where(p => pending.ContainsKey(p.Id)));
            return result;
        }

        internal static bool Move(Note note, NoteStore store, string from, string to)
        {
            if (from == to) return false;
            var ids = Ordered(note, store).Select(p => p.Id).ToList();
            int destination = ids.IndexOf(to);
            if (destination < 0 || !ids.Remove(from)) return false;
            ids.Insert(destination, from);
            note.ProjectOrder = ids;
            note.GroupByProject = true;
            note.ProjectFilter = null;
            return true;
        }
    }
}
