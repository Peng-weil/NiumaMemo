using System.Collections.Generic;

namespace LightNote
{
    internal sealed class TaskInsight
    {
        internal ModelCommand Command;
        internal List<MemoTag> Tags = new List<MemoTag>();
        internal bool SemanticNodes;
        internal string RequestPrefix;
        internal string Headline;
        public string Title, DateLabel, Metric, DueOn;
        public bool Tentative, MonthPeriod, MonthOnly, NeedsDate, ProjectEvent, HasTimeEvidence, VerifiedTitle;
    }
}
