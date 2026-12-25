using System;
using System.Collections.Generic;
using System.Linq;

namespace LightNote
{
    public sealed partial class NoteStore
    {
        internal IEnumerable<Note> DesktopNotes
        {
            get { return Notes.Where(n => !n.Trashed && String.IsNullOrEmpty(n.JournalDate)); }
        }
        internal IEnumerable<PlannerTask> TasksFor(string noteId)
        {
            return noteId == null ? PlannerTasks : PlannerTasks.Where(t => t.NoteId == noteId);
        }

        // Prior versions saved the source note but displayed one shared task list.
        // Keep each task once. Only the old trash promised to leave tasks visible.
        internal void BindNoteContents()
        {
            var owners = new HashSet<string>(Notes.Where(n => String.IsNullOrEmpty(n.JournalDate) &&
                (Version >= 10 || !n.Trashed)).Select(n => n.Id));
            Note fallback = null;
            foreach (var task in PlannerTasks)
            {
                if (owners.Contains(task.NoteId)) continue;
                if (fallback == null)
                {
                    fallback = DesktopNotes.FirstOrDefault() ?? CreateBlank();
                    owners.Add(fallback.Id);
                }
                task.NoteId = fallback.Id;
            }
            if (Version < 10)
            {
                // Only disambiguate the old, repeated default names. Never
                // replace a user's custom name with a task or a note snippet.
                var defaults = Notes.Where(n => String.IsNullOrEmpty(n.JournalDate) &&
                    (n.Title == "便签" || String.IsNullOrWhiteSpace(n.Title))).ToList();
                if (defaults.Count > 1)
                {
                    var used = new HashSet<string>(Notes.Select(n => n.DisplayTitle), StringComparer.CurrentCultureIgnoreCase);
                    int i = 1;
                    foreach (var note in defaults)
                    {
                        while (!used.Add("便签 " + i)) i++;
                        note.Title = "便签 " + i++;
                    }
                }
            }
        }

        internal string NextName()
        {
            var used = new HashSet<string>(Notes.Select(n => n.DisplayTitle), StringComparer.CurrentCultureIgnoreCase);
            int i = used.Contains("便签") ? 2 : 1;
            while (used.Contains("便签 " + i)) i++;
            return "便签 " + i;
        }

        internal Note CreateBlank()
        {
            var note = new Note { Title = NextName(), View = "tasks", Theme = DefaultTheme, Font = DefaultFont,
                FontSize = DefaultFontSize, Bold = DefaultBold };
            note.Normalize();
            Notes.Add(note);
            return note;
        }
    }
}
