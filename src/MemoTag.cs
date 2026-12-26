using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace LightNote
{
    [DataContract]
    internal sealed class MemoTag
    {
        [DataMember(IsRequired = true)] internal string Kind, Text;
        [DataMember(EmitDefaultValue = false)] internal bool Hidden;
        // Only inferred calendar tags expire with the date. An independent user
        // annotation, even one in the time category, never schedules the task.
        [DataMember(EmitDefaultValue = false)] internal string LinkedDue;

        internal MemoTag() { }
        internal MemoTag(string kind, string text) { Kind = kind; Text = text; }
        internal MemoTag Copy() { return (MemoTag)MemberwiseClone(); }
        internal string Category { get { return Kind == "time" ? "时间" : "节点"; } }
        internal static bool Valid(List<MemoTag> tags)
        {
            if (tags == null) return true;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime date;
            return tags.Count <= 12 && tags.All(t => t != null && (t.Kind == "time" || t.Kind == "node") &&
                !String.IsNullOrWhiteSpace(t.Text) && t.Text.Length <= 256 && t.Text == t.Text.Trim() &&
                !Regex.IsMatch(t.Text, @"[\p{Cc}\p{Zl}\p{Zp}\u202A-\u202E\u2066-\u2069]") &&
                StringInfo.ParseCombiningCharacters(t.Text).Length <= 32 && keys.Add(t.Kind + "|" + t.Text) &&
                (t.LinkedDue == null || (t.Kind == "time" && DateTime.TryParseExact(t.LinkedDue, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out date))));
        }
        internal static List<MemoTag> CopyOf(IEnumerable<MemoTag> tags)
        { return tags == null ? null : tags.Select(t => t.Copy()).ToList(); }

        static List<MemoTag> Legacy(string label, bool node, string due)
        {
            var list = new List<MemoTag>();
            if (String.IsNullOrWhiteSpace(label)) return list;
            bool time = !node && HolidayCalendar.IsLabel(label);
            list.Add(new MemoTag(time ? "time" : "node", label) { LinkedDue = time ? due : null });
            if (!Valid(list)) list.Clear();
            return list;
        }
        // Null is the old one-badge representation. An empty list means the user
        // explicitly removed everything and must never regenerate the old badge.
        internal static List<MemoTag> Read(PlannerTask task)
        { return task.Tags ?? Legacy(task.DateLabel, task.ProjectEvent, task.DueOn); }

        internal static List<MemoTag> Recognized(TaskInsight insight)
        {
            if (insight == null) return new List<MemoTag>();
            if (insight.Tags == null || insight.Tags.Count == 0 || !Valid(insight.Tags))
                return Legacy(insight.DateLabel, insight.ProjectEvent, insight.DueOn);
            var tags = CopyOf(insight.Tags);
            foreach (var tag in tags.Where(t => t.Kind == "time")) tag.LinkedDue = insight.DueOn;
            return tags;
        }
        internal static List<MemoTag> Edited(List<MemoTag> before, List<MemoTag> after)
        {
            if (after == null || !Valid(after)) throw new ArgumentException("请检查标签名称、分类和数量。");
            var list = CopyOf(after);
            foreach (var tag in list)
            {
                var old = before.FirstOrDefault(t => t.Kind == tag.Kind && t.Text == tag.Text);
                tag.LinkedDue = old == null ? null : old.LinkedDue;
            }
            return list;
        }
        internal static List<MemoTag> ForDate(IEnumerable<MemoTag> tags, string due)
        { return tags == null ? null : CopyOf(tags.Where(t => t.LinkedDue == null || t.LinkedDue == due)); }

        internal static void Reschedule(PlannerTask task, string previous, string label)
        {
            if (task.Tags == null) return;
            if (previous != task.DueOn) task.Tags = ForDate(task.Tags, task.DueOn);
            if (task.DueOn != null && HolidayCalendar.IsLabel(label) && task.Tags.Count < 12 &&
                !task.Tags.Any(t => t.Kind == "time" && t.Text == label))
                task.Tags.Insert(0, new MemoTag("time", label) { LinkedDue = task.DueOn });
        }
        internal static bool Same(List<MemoTag> a, List<MemoTag> b)
        {
            return a == b || (a != null && b != null && a.Count == b.Count &&
                a.Zip(b, (x, y) => x.Text == y.Text && x.Kind == y.Kind && x.Hidden == y.Hidden && x.LinkedDue == y.LinkedDue).All(x => x));
        }
        internal static void Upgrade(PlannerTask task)
        {
            if (task.Tags != null || String.IsNullOrEmpty(task.DateLabel) || String.IsNullOrEmpty(task.OriginalText)) return;
            var source = LocalTaskParser.Parse(task.OriginalText, task.StartDate);
            if (source == null) return;
            var tags = Recognized(source);
            if (!tags.Any(t => t.Text == task.DateLabel)) return;
            var retained = ForDate(tags, task.DueOn);
            if (retained.Count == 0 || !retained.Any(t => t.Text == task.DateLabel)) return;
            task.Tags = retained;
            // Only remove a trailing annotation when it exactly accounts for the
            // difference from the re-parsed title. Never reset a manually edited title.
            string title = task.Text;
            foreach (var tag in retained.Where(t => t.Kind == "node"))
                title = Regex.Replace(title, @"\s*[(（【\[]\s*" + Regex.Escape(tag.Text) + @"\s*[)）】\]]\s*$", "");
            if (!String.IsNullOrWhiteSpace(title) && title == source.Title) task.Text = title;
        }
    }
}
