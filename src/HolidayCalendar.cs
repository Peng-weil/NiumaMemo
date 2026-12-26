using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LightNote
{
    // Use the same names in ordinary tasks, plan fields, model validation and badges.
    internal static class HolidayCalendar
    {
        sealed class Holiday
        {
            public int Month, Day;
            public bool Lunar;
            public string Caption;

            public DateTime InYear(int year)
            {
                if (!Lunar) return new DateTime(year, Month, Day);
                var calendar = new ChineseLunisolarCalendar();
                // The calendar counts an inserted leap month in its month index.
                int leap = calendar.GetLeapMonth(year);
                int index = leap != 0 && leap <= Month ? Month + 1 : Month;
                return calendar.ToDateTime(year, index, Day, 0, 0, 0, 0);
            }
        }

        static readonly Dictionary<string, Holiday> Names = new Dictionary<string, Holiday>(StringComparer.Ordinal);
        internal static readonly string Pattern;
        static readonly Regex Label;

        static HolidayCalendar()
        {
            Add(1, 1, false, "元旦", "元旦", "元旦节");
            Add(3, 8, false, "妇女节", "妇女节", "三八妇女节", "国际妇女节");
            Add(3, 12, false, null, "植树节");
            Add(5, 1, false, null, "劳动节", "五一", "五一节", "五一劳动节");
            Add(5, 4, false, "青年节", "青年节", "五四青年节");
            Add(6, 1, false, "儿童节", "儿童节", "国际儿童节", "六一", "六一节", "六一儿童节", "六一国际儿童节");
            Add(9, 10, false, null, "教师节");
            Add(10, 1, false, null, "国庆", "国庆节");
            Add(12, 24, false, null, "平安夜");
            Add(12, 25, false, null, "圣诞", "圣诞节");
            Add(1, 1, true, "春节", "春节", "过年");
            Add(1, 15, true, null, "元宵", "元宵节");
            Add(5, 5, true, null, "端午", "端午节");
            Add(7, 7, true, null, "七夕", "七夕节");
            Add(8, 15, true, null, "中秋", "中秋节");
            Add(9, 9, true, null, "重阳", "重阳节");

            // A long name such as 六一儿童节 must be consumed as a single date.
            Pattern = "(?:" + String.Join("|", Names.Keys.OrderByDescending(k => k.Length).Select(Expression)) + ")";
            Label = new Regex(@"\A" + Pattern + @"(?:(?:之|以)?[前后]|当天|期间)?\z", RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100));
        }

        static void Add(int month, int day, bool lunar, string caption, params string[] names)
        {
            var value = new Holiday { Month = month, Day = day, Lunar = lunar, Caption = caption };
            foreach (var name in names) Names.Add(name, value);
        }

        static string Expression(string name)
        {
            if (name == "过年") return @"过年(?=(?:之|以)?前)";
            // Do not mistake 周六一早, 第六十一 or 六一班 for holidays.
            if (name == "五一" || name == "六一")
                return @"(?<![0-9初第周一二三四五六七八九十])(?<!星期)(?<!礼拜)" + name +
                    @"(?![0-9一二三四五六七八九十班组队])";
            return Regex.Escape(name);
        }

        internal static bool IsLabel(string label)
        {
            return !String.IsNullOrEmpty(label) && label.Length <= 64 && Label.IsMatch(label);
        }

        internal static bool TryResolve(string name, int year, bool annual, bool before, bool next,
            DateTime today, out DateTime date, out string label)
        {
            date = today;
            label = null;
            Holiday holiday;
            if (!Names.TryGetValue(name, out holiday)) return false;
            int offset = before ? -1 : 0;
            date = holiday.InYear(year).AddDays(offset);
            // On the eve the deadline is still valid. On the day itself
            // “下一个儿童节” refers to next year.
            if (annual && (date < today || (next && !before && date == today)))
                date = holiday.InYear(year + 1).AddDays(offset);
            label = (holiday.Caption ?? name) + (before ? "前" : "");
            return true;
        }
    }
}
