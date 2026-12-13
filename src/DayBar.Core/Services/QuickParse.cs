using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// 一句话建任务：从「明天 10:00 评审会 90分钟 工作 高」这类文本里解析出标题、起始/结束、分类、优先级、项目。
/// 只做轻量正则，不追求 NLP；解析结果总会给出可保存的 Title。
/// </summary>
public static class QuickParse
{
    public sealed record Result(
        string Title,
        DateTime Start,
        DateTime? Due,
        bool HasDeadline,
        string Category,
        int Priority,
        string? Project,
        string Summary,
        string? Error = null);

    private static readonly string[] Categories = { "工作", "学习", "生活", "个人" };
    private static readonly Regex DurationRe = new(@"(?<n>\d+(?:\.\d+)?|一|半|两|三|四|五)(?:个)?(?<unit>小时|钟头|分钟|min)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ClockRe = new(@"(?<pre>上午|下午|晚上|中午|凌晨|早上|早晨)?(?<h>\d{1,2})[:：](?<m>\d{2})", RegexOptions.Compiled);
    private static readonly Regex PointRe = new(@"(?<pre>上午|下午|晚上|中午|凌晨|早上|早晨)?(?<h>\d{1,2})点(?<half>半|一刻|整|(?<mm>\d{1,2})分?)?", RegexOptions.Compiled);
    private static readonly Regex MonthDayRe = new(@"\d{1,2}月\d{1,2}(?:日|号)?", RegexOptions.Compiled);
    private static readonly Regex ShortDateRe = new(@"(?<![0-9])\d{1,2}[-\/]\d{1,2}(?![0-9])", RegexOptions.Compiled);
    private static readonly Regex WeekRe = new(@"(?:下|本|这)?(?:周|星期)(?<d>[一二三四五六日天])", RegexOptions.Compiled);

    public static Result Parse(string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0)
            return new Result("", DateTime.Today.AddHours(9), null, false, "工作", 1, null, "无期限");

        bool hasDate = false, hasClock = false;
        DateTime date = DateTime.Today;
        TimeSpan? time = null;
        TimeSpan? duration = null;

        var m = DurationRe.Match(text);
        if (m.Success)
        {
            duration = SpanOf(m.Groups["n"].Value, m.Groups["unit"].Value);
            text = Cut(text, m);
        }

        var dm = MonthDayRe.Match(text);
        if (dm.Success)
        {
            var parsed = MonthDay(dm.Value);
            if (!parsed.HasValue)
                return InvalidDate(dm.Value);
            hasDate = true;
            date = parsed.Value;
            text = Cut(text, dm);
        }
        else
        {
            var sd = ShortDateRe.Match(text);
            if (sd.Success)
            {
                var parsed = ShortMonthDay(sd.Value);
                if (!parsed.HasValue)
                    return InvalidDate(sd.Value);
                hasDate = true;
                date = parsed.Value;
                text = Cut(text, sd);
            }
        }

        if (!hasDate)
        {
            var wm = WeekRe.Match(text);
            if (wm.Success)
            {
                hasDate = true;
                date = Weekday(wm.Groups["d"].Value, wm.Value.Contains('下'));
                text = Cut(text, wm);
            }
        }

        if (!hasDate)
        {
            foreach (var (word, off) in new[] { ("大后天", 3), ("后天", 2), ("明天", 1), ("今天", 0) })
            {
                int idx = text.IndexOf(word, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    hasDate = true;
                    date = DateTime.Today.AddDays(off);
                    text = text.Remove(idx, word.Length);
                    break;
                }
            }
        }

        var cm = ClockRe.Match(text);
        var pm = ClockRe.Match(text).Success ? Match.Empty : PointRe.Match(text);
        if (cm.Success || pm.Success)
        {
            var mm = cm.Success ? cm : pm;
            hasClock = true;
            int h = int.Parse(mm.Groups["h"].Value, CultureInfo.InvariantCulture);
            int min = 0;
            if (cm.Success)
                min = int.Parse(mm.Groups["m"].Value, CultureInfo.InvariantCulture);
            else if (mm.Groups["half"].Success)
            {
                min = mm.Groups["half"].Value switch { "半" => 30, "一刻" => 15, _ => int.TryParse(mm.Groups["mm"].Value, out var v) ? v : 0 };
            }
            var pre = mm.Groups["pre"].Value;
            if (pre is "下午" or "晚上" or "傍晚" && h < 12)
                h += 12;
            if (pre is "中午" && h < 11)
                h += 12;
            if (h >= 24 || min > 59)
                return InvalidTime(mm.Value);
            time = new TimeSpan(h, min, 0);
            text = cm.Success ? Cut(text, cm) : Cut(text, pm);
        }

        if (!hasDate && !hasClock && duration == null)
        { /* 无期限 */ }
        else if (!hasDate && hasClock)
        {
            // 只说时间：今天该时刻已过就顺延到明天
            var candidate = DateTime.Today.Add(time!.Value);
            if (candidate <= DateTime.Now)
                date = DateTime.Today.AddDays(1);
        }

        date = date.Date;
        var start = hasClock || hasDate ? date.Add(time ?? new TimeSpan(9, 0, 0)) : date.AddHours(9);
        if (!hasClock && hasDate)
            start = date.AddHours(9);
        if (!hasDate && !hasClock)
            start = DateTime.Today.AddHours(9);
        DateTime? due = duration.HasValue ? start.Add(duration.Value) : (DateTime?)null;
        bool hasDeadline = duration.HasValue || hasDate || hasClock;

        string cat = "工作";
        int prio = 1;
        string? project = null;

        // 分类/优先级/项目：#标签、【】或独立空格词
        foreach (var c in Categories)
        {
            var bm = FindToken(text, c);
            if (bm.Success)
            {
                cat = c;
                text = Cut(text, bm);
            }
        }
        foreach (var (word, p) in new[] { ("高", 0), ("重要", 0), ("中", 1), ("低", 2) })
        {
            var bm = FindToken(text, word);
            if (bm.Success)
            {
                prio = p;
                text = Cut(text, bm);
                break;
            }
        }
        var tag = Regex.Match(text, @"#(\w+|[^ #]+)");
        if (tag.Success)
        {
            project = tag.Groups[1].Value;
            text = Cut(text, tag);
        }

        var title = Regex.Replace(text, @"[ ，,。;；、]+", " ").Trim();
        title = Regex.Replace(title, @"\s{2,}", " ").Trim(' ', '-', ':', '：');
        if (title.Length == 0)
            title = Regex.Replace(raw ?? "", @"\s{2,}", " ").Trim();

        var sb = new StringBuilder();
        sb.Append(hasDeadline ? start.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : "无期限");
        if (due.HasValue)
            sb.Append(" → ").Append(due.Value.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));
        sb.Append(" · ").Append(cat).Append(" · ").Append(TaskLabels.PriorityLabel(prio));
        if (project != null)
            sb.Append(" · #").Append(project);

        return new Result(title, start, due, hasDeadline, cat, prio, project, sb.ToString());
    }

    private static Match FindToken(string text, string word)
    {
        return Regex.Matches(text, $@"[【\[]?{Regex.Escape(word)}[】\]]?")
            .Cast<Match>()
            .FirstOrDefault(m => m.Value.StartsWith('【') || m.Value.StartsWith('[') || IsWordToken(text, m))
            ?? Match.Empty;
    }

    private static TimeSpan SpanOf(string n, string unit)
    {
        bool inMinutes = unit is "分钟" || unit.Equals("min", StringComparison.OrdinalIgnoreCase);
        double value = n switch
        {
            "一" => 1,
            "半" => 0.5,
            "两" => 2,
            "三" => 3,
            "四" => 4,
            "五" => 5,
            _ => double.Parse(n, CultureInfo.InvariantCulture),
        };
        double minutes = inMinutes ? value : value * 60;
        return TimeSpan.FromMinutes(Math.Clamp(Math.Round(minutes), 5, 24 * 60));
    }

    private static DateTime? MonthDay(string raw)
    {
        var nums = Regex.Matches(raw, @"\d{1,2}");
        if (nums.Count != 2
            || !int.TryParse(nums[0].Value, out var month)
            || !int.TryParse(nums[1].Value, out var day)
            || month is < 1 or > 12 || day < 1)
            return null;

        // 无年份日期取下一次有效出现；2月29日可落到下一个闰年，而不是静默改成28日。
        var currentYear = DateTime.Today.Year;
        for (var year = currentYear; year <= currentYear + 8; year++)
        {
            if (day > DateTime.DaysInMonth(year, month))
                continue;
            var date = new DateTime(year, month, day);
            if (date >= DateTime.Today.AddDays(-1))
                return date;
        }
        return null;
    }

    private static DateTime? ShortMonthDay(string raw)
    {
        var parts = Regex.Split(raw, @"[-\/]");
        return parts.Length == 2 ? MonthDay($"{parts[0]}月{parts[1]}日") : null;
    }

    private static Result InvalidDate(string raw) => new(
        "", DateTime.Today.AddHours(9), null, false, "工作", 1, null,
        $"无法识别日期“{raw}”，请检查月份和日期。",
        $"无法识别日期“{raw}”，请检查月份和日期。");

    private static Result InvalidTime(string raw) => new(
        "", DateTime.Today.AddHours(9), null, false, "工作", 1, null,
        $"无法识别时间“{raw}”，有效范围为 00:00–23:59。",
        $"无法识别时间“{raw}”，有效范围为 00:00–23:59。");

    private static DateTime Weekday(string ch, bool next)
    {
        int target = ch switch { "一" => 1, "二" => 2, "三" => 3, "四" => 4, "五" => 5, "六" => 6, _ => 0 };
        int today = (int)DateTime.Today.DayOfWeek == 0 ? 7 : (int)DateTime.Today.DayOfWeek;
        int diff = target == 0 ? 7 - today : target - today;
        if (diff < 0)
            diff += 7;
        if (next)
            diff += 7;
        return DateTime.Today.AddDays(diff);
    }

    private static bool IsWordToken(string text, Match m)
    {
        int end = m.Index + m.Length;
        bool leftOk = m.Index == 0 || char.IsWhiteSpace(text[m.Index - 1]);
        bool rightOk = end >= text.Length || char.IsWhiteSpace(text[end]);
        return leftOk && rightOk;
    }

    private static string Cut(string text, Match m) => text.Remove(m.Index, m.Length);
}
