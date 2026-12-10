using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// M6 日历互通：把任务导出成 .ics（iCalendar），Outlook / 系统日历 / 手机日历都能导入或订阅。
/// 有日期无时间的任务用全天事件（VALUE=DATE）。
/// </summary>
public static class Ics
{
    public static string Build(IEnumerable<TaskItem> tasks)
    {
        var sb = new StringBuilder();
        sb.Append("BEGIN:VCALENDAR\r\n");
        sb.Append("VERSION:2.0\r\n");
        sb.Append("PRODID:-//DayBar//DayBar Desktop Calendar//CN\r\n");
        sb.Append("CALSCALE:GREGORIAN\r\n");
        sb.Append("METHOD:PUBLISH\r\n");
        sb.Append("X-WR-CALNAME:DayBar 任务\r\n");
        sb.Append("X-WR-TIMEZONE:China Standard Time\r\n");

        var stamp = DateTime.Now.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        foreach (var t in tasks)
        {
            var start = t.BarFrom;
            var end = t.BarTo;
            if (start == null && end == null)
                continue;

            sb.Append("BEGIN:VEVENT\r\n");
            sb.Append("UID:daybar-").Append(t.Id).Append("@daybar.local\r\n");
            sb.Append("DTSTAMP:").Append(stamp).Append("\r\n");

            bool allDay = !start.HasValue || (start.Value.Hour == 0 && start.Value.Minute == 0 && !HasExplicitStart(t));
            if (allDay)
            {
                var d = (start ?? end)!.Value.Date;
                sb.Append("DTSTART;VALUE=DATE:").Append(d.ToString("yyyyMMdd", CultureInfo.InvariantCulture)).Append("\r\n");
                var endDate = (end?.Date ?? d).AddDays(1);
                sb.Append("DTEND;VALUE=DATE:").Append(endDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)).Append("\r\n");
            }
            else
            {
                var s = start!.Value;
                var e = end ?? t.StartAt?.AddHours(1) ?? s.AddHours(1);
                if (e <= s)
                    e = s.AddHours(1);
                sb.Append("DTSTART;TZID=China Standard Time:").Append(s.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)).Append("\r\n");
                sb.Append("DTEND;TZID=China Standard Time:").Append(e.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)).Append("\r\n");
            }

            sb.Append("SUMMARY:").Append(Escape(t.Title)).Append("\r\n");
            if (!string.IsNullOrWhiteSpace(t.Category))
                sb.Append("CATEGORIES:").Append(Escape(t.Category)).Append("\r\n");
            sb.Append("PRIORITY:").Append(t.Priority switch { 0 => "1", 1 => "5", _ => "9" }).Append("\r\n");
            if (!string.IsNullOrWhiteSpace(t.Notes))
                sb.Append("DESCRIPTION:").Append(Escape(t.Notes)).Append("\r\n");
            if (!string.IsNullOrWhiteSpace(t.Project))
                sb.Append("X-DAYBAR-PROJECT:").Append(Escape(t.Project)).Append("\r\n");
            if (t.IsDone)
                sb.Append("STATUS:COMPLETED\r\n").Append("PERCENT-COMPLETE:100\r\n");
            sb.Append("END:VEVENT\r\n");
        }

        sb.Append("END:VCALENDAR\r\n");
        return sb.ToString();
    }

    private static bool HasExplicitStart(TaskItem t) => t.StartAt.HasValue;

    private static string Escape(string s) => s
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n");
}
