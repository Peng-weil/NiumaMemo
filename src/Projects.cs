using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

namespace LightNote
{
    [DataContract]
    public sealed class Project
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name;
        [DataMember] public int Color;

        public const string Unclassified = "-";
        static readonly string[] Reserved = { "全部", "全部项目", "所有项目", "未分类", Unclassified };

        internal static List<Project> Samples()
        {
            return new[] { "原型", "设计", "开发", "运维", "调研" }
                .Select((name, index) => new Project { Name = name, Color = index }).ToList();
        }

        public static Project Find(NoteStore store, string id)
        {
            if (store == null || store.Projects == null || DefaultId(id) == null) return null;
            return store.Projects.FirstOrDefault(p => p != null && p.Id == id);
        }

        public static bool Matches(string filter, string id)
        {
            if (String.IsNullOrWhiteSpace(filter)) return true;
            return filter == Unclassified ? String.IsNullOrWhiteSpace(id) : filter == id;
        }

        public static string DefaultId(string filter)
        {
            return String.IsNullOrWhiteSpace(filter) || filter == Unclassified ? null : filter;
        }

        // Preserve a written draft as unclassified across filter changes. An
        // empty input should take its next project from the active view.
        internal static void Detach(TaskDraft draft)
        {
            draft.ProjectId = null;
            draft.ProjectChosen = !String.IsNullOrWhiteSpace(draft.Text);
            if (!draft.ProjectChosen) draft.OverrideForProject = null;
        }

        internal static string Validate(NoteStore store, Project edited, string name, int color)
        {
            if (String.IsNullOrWhiteSpace(name)) throw new ArgumentException("请输入项目名称。");
            name = name.Trim();
            if (name.Any(Char.IsControl)) throw new ArgumentException("项目名称请写在一行内。");
            if (StringInfo.ParseCombiningCharacters(name).Length > 24) throw new ArgumentException("项目名称最多 24 个字。");
            if (Reserved.Contains(name)) throw new ArgumentException("这个名称已用于筛选，请换一个名称。");
            if (store.Projects.Any(p => p != edited && String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("已有同名项目，请换一个名称。");
            if (color < 0 || color > 7) throw new ArgumentException("请重新选择项目颜色。");
            return name;
        }

        internal static void NormalizeStore(NoteStore store)
        {
            // Missing in older files. An explicit empty list means the user removed
            // every project and must survive reopening.
            if (store.Projects == null) store.Projects = new List<Project>();
            store.Projects.RemoveAll(p => p == null);
            var ids = new HashSet<string>();
            var names = new HashSet<string>(Reserved, StringComparer.OrdinalIgnoreCase);
            int fallback = 1;
            foreach (Project project in store.Projects)
            {
                if (DefaultId(project.Id) == null || !ids.Add(project.Id))
                {
                    project.Id = Guid.NewGuid().ToString("N");
                    ids.Add(project.Id);
                }
                project.Color = Math.Max(0, Math.Min(7, project.Color));
                project.Name = (project.Name ?? "").Trim();
                if (project.Name.Length == 0 || !names.Add(project.Name))
                {
                    do { project.Name = "项目 " + fallback++; } while (!names.Add(project.Name));
                }
            }
            foreach (PlannerTask task in store.PlannerTasks)
                if (!ids.Contains(task.ProjectId)) task.ProjectId = null;
            foreach (Note note in store.Notes)
            {
                if (note.ProjectFilter != Unclassified && !ids.Contains(note.ProjectFilter)) note.ProjectFilter = null;
                ProjectOrder.Prune(note, ids);
                foreach (TaskDraft draft in note.Drafts)
                    if (draft.ProjectId != null && !ids.Contains(draft.ProjectId)) Detach(draft);
            }
        }
    }
}
