using System;
using System.Globalization;

namespace LightNote
{
    // Stored form: [after:]unit[:interval[:ISO weekdays]]. Explicit weekday
    // selections stay on a fixed calendar, never relative to completion.
    internal sealed class RepeatRule
    {
        internal readonly string Unit;
        internal readonly int Interval;
        internal readonly string Days;
        internal readonly bool AfterCompletion;

        RepeatRule(string unit, int interval, string days = "", bool afterCompletion = false)
        { Unit = unit; Interval = interval; Days = days; AfterCompletion = afterCompletion; }

        static readonly RepeatRule daily = new RepeatRule("daily", 1);
        static readonly RepeatRule weekdays = new RepeatRule("weekly", 1, "12345");
        static readonly RepeatRule weekly = new RepeatRule("weekly", 1);
        static readonly RepeatRule monthly = new RepeatRule("monthly", 1);
        static readonly RepeatRule yearly = new RepeatRule("yearly", 1);

        internal static RepeatRule Parse(string rule)
        {
            if (rule == null || rule.Length > 18) return null;
            if (!rule.StartsWith("after:", StringComparison.Ordinal)) return ParseFixed(rule);
            var fixedRule = ParseFixed(rule.Substring(6));
            if (fixedRule == null || fixedRule.Days.Length != 0) return null;
            return new RepeatRule(fixedRule.Unit, fixedRule.Interval, "", true);
        }

        static RepeatRule ParseFixed(string rule)
        {
            switch (rule)
            {
                case "daily": return daily;
                case "weekdays": return weekdays;
                case "weekly": return weekly;
                case "monthly": return monthly;
                case "yearly": return yearly;
            }
            var parts = rule.Split(':');
            if (parts.Length < 2 || parts.Length > 3 || !ValidUnit(parts[0]) ||
                parts[1].Length < 1 || parts[1].Length > 3 || parts[1][0] == '0') return null;
            int interval = 0;
            foreach (char digit in parts[1])
            {
                if (digit < '0' || digit > '9') return null;
                interval = interval * 10 + (digit - '0');
            }
            if (parts.Length == 2) return new RepeatRule(parts[0], interval);
            if (parts[0] != "weekly" || parts[2].Length == 0) return null;
            char previous = '0';
            foreach (char day in parts[2])
            {
                if (day <= previous || day > '7') return null;
                previous = day;
            }
            return new RepeatRule(parts[0], interval, parts[2]);
        }

        static bool ValidUnit(string unit)
        { return unit == "daily" || unit == "weekly" || unit == "monthly" || unit == "yearly"; }

        internal static string Make(string unit, int interval, string days = "", bool afterCompletion = false)
        {
            if (!ValidUnit(unit) || interval < 1 || interval > 999) return null;
            string frequency = unit + ":" + interval.ToString(CultureInfo.InvariantCulture);
            if (String.IsNullOrEmpty(days)) return (afterCompletion ? "after:" : "") + (interval == 1 ? unit : frequency);
            if (unit != "weekly" || afterCompletion) return null;
            int mask = 0;
            foreach (char day in days)
            {
                if (day < '1' || day > '7') return null;
                mask |= 1 << (day - '1');
            }
            string selected = "";
            for (int i = 0; i < 7; i++)
                if ((mask & (1 << i)) != 0) selected += (char)('1' + i);
            if (interval == 1 && selected == "12345") return "weekdays";
            return frequency + ":" + selected;
        }
    }
}
