using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;

namespace LightNote
{
    // Stages are kept inside a task so moving it, filtering by project and
    // restoring a deletion always operate on the plan as a single item.
    [DataContract]
    public sealed class PlanStage
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Text = "";
        [DataMember] public string DueOn;
        [DataMember(EmitDefaultValue = false)] public string OriginalText;
        [DataMember(EmitDefaultValue = false)] public string DateLabel;
        [DataMember(EmitDefaultValue = false)] public string CompletedOn;

        static DateTime? ReadDay(string key)
        {
            DateTime date;
            return DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                ? (DateTime?)date : null;
        }

        public DateTime? DueDate { get { return ReadDay(DueOn); } }
        public bool Done { get { return !String.IsNullOrEmpty(CompletedOn); } }
        public PlanStage Copy() { return (PlanStage)MemberwiseClone(); }

        internal void Normalize(HashSet<string> ids)
        {
            if (String.IsNullOrWhiteSpace(Id) || !ids.Add(Id))
            {
                Id = Guid.NewGuid().ToString("N");
                ids.Add(Id);
            }
            Text = (Text ?? "").Trim();
            if (!ReadDay(CompletedOn).HasValue) CompletedOn = null;
        }

        internal static List<PlanStage> Prepare(List<PlanStage> drafts, DateTime due)
        {
            if (drafts == null || drafts.Count == 0) throw new ArgumentException("请至少添加一个阶段。");
            var stages = new List<PlanStage>(drafts.Count);
            var ids = new HashSet<string>();
            DateTime previous = DateTime.MinValue;
            foreach (PlanStage draft in drafts)
            {
                int i = stages.Count + 1;
                if (draft == null || String.IsNullOrWhiteSpace(draft.Text))
                    throw new ArgumentException("请填写第 " + i + " 阶段的内容。");
                DateTime? date = draft.DueDate;
                if (!date.HasValue) throw new ArgumentException("请设置第 " + i + " 阶段的截止日。");
                if (date.Value < previous) throw new ArgumentException("第 " + i + " 阶段的截止日早于上一阶段。");
                if (date.Value > due.Date) throw new ArgumentException("第 " + i + " 阶段的截止日晚于总截止日。");
                previous = date.Value;
                PlanStage copy = draft.Copy();
                copy.Normalize(ids);
                stages.Add(copy);
            }
            return stages;
        }
    }
}
