using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 工作台月历：自绘单元格 + 跨天任务条。
/// 跨天任务在它经历的每一天都画出来，并且条子是**一整条连续矩形**（横跨格子间的缝隙），
/// 只有任务真正的第一天/最后一天才画圆角，视觉上就是一根连着的条。
/// 任务条高度固定：格子里放不下的部分收成一条「+N」条，悬停它展开列出被隐藏的任务。
/// 交互：悬停显示气泡，单击选中（描边），双击编辑；双击空白格 = 以该天为开始日期新建任务。
/// </summary>
public class MonthCalendar : Control
{
    private const int Rows = 6;
    private const double TextScale = 1.2;   // 与常驻条的字号对齐
    private readonly MainViewModel _vm;
    private readonly DateTime _month;

    private sealed class Bar
    {
        public TaskItem? Task;
        public List<TaskItem>? Hidden;   // 非空 = 「+N」条
        public Rect Rect;
        public DateTime From;
        public DateTime To;
        public bool StartsHere;
        public bool EndsHere;
        public bool IsOverflow => Hidden != null;
    }

    private List<Bar>? _bars;
    private double _barW = -1, _barH = -1;
    private Bar? _hoverBar;
    private TaskItem? _selected;
    private DateTime? _hoverDay;

    // 悬停气泡直接在控件内自绘：单层圆角矩形（主题底色 + 主题色细边），位置完全可控，
    // 也避开 ToolTip 原生弹层窗口在窗口管理器里的异常（会遗留空白顶层窗口）。
    // 延迟 350ms 出现，出现后跟手移动，离开任务条即消失。
    private Bar? _tipBar;
    private Point _pointer;
    private bool _tipShown;
    private DispatcherTimer? _tipTimer;

    private readonly record struct TipLine(string Text, Color Color, double Size, FontWeight Weight);

    public event Action<DateTime>? DayActivated;
    public event Action<TaskItem>? TaskActivated;

    public MonthCalendar(MainViewModel vm, DateTime month)
    {
        _vm = vm;
        _month = new DateTime(month.Year, month.Month, 1);
        ClipToBounds = true;
        Focusable = false;
        Cursor = new Cursor(StandardCursorType.Arrow);

        PointerMoved += (_, e) => OnMove(e.GetPosition(this));
        PointerExited += (_, _) => SetHover(null, null);
        DetachedFromVisualTree += (_, _) => _tipTimer?.Stop();
        Tapped += (_, e) =>
        {
            var p = e.GetPosition(this);
            var hit = HitBar(p);
            e.Handled = true;
            if (hit is { IsOverflow: false })
            {
                _selected = hit.Task;
                InvalidateVisual();
                return;
            }
            if (CellDate(p) is { } d)
            {
                _selected = null;
                InvalidateVisual();
            }
        };
        DoubleTapped += (_, e) =>
        {
            var p = e.GetPosition(this);
            var hit = HitBar(p);
            if (hit is { IsOverflow: false } b)
            {
                e.Handled = true;
                TaskActivated?.Invoke(b.Task!);
                return;
            }
            if (hit != null)
                return; // 「+N」条双击不做事
            e.Handled = true;
            if (DayAt(p) is { } d)
                DayActivated?.Invoke(d);
        };
    }

    private DateTime FirstDay => _month.AddDays(-(int)_month.DayOfWeek);
    private DateTime? DayAt(Point p) => CellDate(p);

    private DateTime? CellDate(Point p)
    {
        if (Bounds.Width < 10 || Bounds.Height < 10)
            return null;
        var cw = Bounds.Width / 7.0;
        var ch = Bounds.Height / Rows;
        var c = (int)Math.Floor(p.X / cw);
        var r = (int)Math.Floor(p.Y / ch);
        if (c < 0 || c > 6 || r < 0 || r > Rows - 1)
            return null;
        return FirstDay.AddDays(r * 7 + c);
    }

    /// <summary>命中最上层任务条：除了矩形包含指针，还要求指针所在格的日期确实在该任务区间内，
    /// 避免格子被其它行/上一版布局的条子误命中（表现为空白格也弹同一个气泡）。</summary>
    private Bar? HitBar(Point p)
    {
        var day = CellDate(p);
        foreach (var b in Bars())
        {
            if (!b.Rect.Contains(p))
                continue;
            if (!b.IsOverflow && day.HasValue && (day.Value.Date < b.From.Date || day.Value.Date > b.To.Date))
                continue;
            return b;
        }
        return null;
    }

    private List<Bar> Bars()
    {
        if (_bars != null && Math.Abs(_barW - Bounds.Width) < 0.5 && Math.Abs(_barH - Bounds.Height) < 0.5)
            return _bars;
        _barW = Bounds.Width;
        _barH = Bounds.Height;
        _bars = Layout();
        return _bars;
    }

    /// <summary>
    /// 按行（周）排布：任务条高度固定，不再随数量压缩；
    /// 一行能排几条就排几条，排不下的收进「+N」条（悬停展开全部隐藏任务）。
    /// </summary>
    private List<Bar> Layout()
    {
        var list = new List<Bar>();
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 40 || h < 40)
            return list;

        var cw = w / 7.0;
        var ch = h / Rows;
        var first = FirstDay;
        var header = Palette.F(24);
        var gap = Palette.F(2);
        var barH = Palette.F(17);
        var laneH = barH + gap;

        for (int row = 0; row < Rows; row++)
        {
            var weekStart = first.AddDays(row * 7);
            var weekEnd = weekStart.AddDays(6);
            var week = _vm.Tasks
                .Where(t => t.SpanFrom.HasValue && t.SpanTo.HasValue
                            && t.SpanTo.Value.Date >= weekStart.Date && t.SpanFrom.Value.Date <= weekEnd.Date)
                .OrderBy(t => t.SpanFrom!.Value)
                .ThenBy(t => t.Priority)
                .ThenBy(t => t.Title, StringComparer.Ordinal)
                .ToList();
            if (week.Count == 0)
                continue;

            var laneEnd = new List<int>();
            var items = new List<(TaskItem T, int C0, int C1, int Lane)>();
            foreach (var t in week)
            {
                int c0 = Math.Max(0, (int)(t.SpanFrom!.Value.Date - weekStart).TotalDays);
                int c1 = Math.Min(6, (int)(t.SpanTo!.Value.Date - weekStart).TotalDays);
                if (c1 < c0)
                    continue;
                int lane = -1;
                for (int i = 0; i < laneEnd.Count; i++)
                    if (laneEnd[i] < c0)
                    { lane = i; break; }
                if (lane < 0)
                { lane = laneEnd.Count; laneEnd.Add(c1); }
                else
                    laneEnd[lane] = c1;
                items.Add((t, c0, c1, lane));
            }

            var avail = Math.Max(laneH, ch - header - gap);
            var maxLanes = Math.Max(1, (int)Math.Floor((avail + gap) / laneH));
            var lanes = laneEnd.Count;
            var hideFrom = lanes > maxLanes ? Math.Max(0, maxLanes - 1) : int.MaxValue;

            var rowTop = row * ch;
            var hidden = new List<TaskItem>();
            foreach (var (t, c0, c1, lane) in items)
            {
                if (lane >= hideFrom)
                { hidden.Add(t); continue; }
                var x0 = c0 * cw + Palette.F(4);
                var x1 = (c1 + 1) * cw - Palette.F(4);
                var y0 = rowTop + header + lane * laneH;
                var room = rowTop + ch - y0 - 2;
                if (room < 5)
                    continue;
                var bh = Math.Min(barH, room);
                var from = weekStart.AddDays(c0);
                var to = weekStart.AddDays(c1);
                list.Add(new Bar
                {
                    Task = t,
                    Rect = new Rect(x0, y0, Math.Max(Palette.F(6), x1 - x0), bh),
                    From = from,
                    To = to,
                    StartsHere = t.SpanFrom!.Value.Date == from,
                    EndsHere = t.SpanTo!.Value.Date == to,
                });
            }

            if (hidden.Count > 0 && hideFrom < maxLanes)
            {
                var y0 = rowTop + header + hideFrom * laneH;
                var room = rowTop + ch - y0 - 2;
                if (room >= 5)
                {
                    var bh = Math.Min(barH, room);
                    list.Add(new Bar
                    {
                        Hidden = hidden,
                        Rect = new Rect(Palette.F(4), y0, Math.Max(Palette.F(6), w - Palette.F(8)), bh),
                        From = weekStart,
                        To = weekEnd,
                    });
                }
            }
        }
        return list;
    }

    private void OnMove(Point p)
    {
        _pointer = p;
        var hit = HitBar(p);
        // 悬停在任务条上时，也把指针所在格记为悬停格：格子描边不会因为指到条子上而消失。
        var day = CellDate(p);
        if (!ReferenceEquals(hit, _hoverBar) || day != _hoverDay)
            SetHover(hit, day);
        else if (_tipShown)
            InvalidateVisual(); // 气泡跟随指针
    }

    private void SetHover(Bar? bar, DateTime? day)
    {
        _hoverBar = bar;
        _hoverDay = day;
        InvalidateVisual();

        if (bar == null)
        {
            HideTip();
            return;
        }
        if (ReferenceEquals(bar, _tipBar))
            return; // 同一条任务条：已显示就跟随，正在等待就继续等待，不重置延迟
        _tipBar = bar;
        _tipShown = false;
        ShowTipAfterDelay();
    }

    private void ShowTipAfterDelay()
    {
        if (_tipTimer == null)
        {
            _tipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _tipTimer.Tick += (_, _) =>
            {
                _tipTimer!.Stop();
                if (_tipBar == null || _hoverBar == null)
                    return;
                _tipShown = true;
                InvalidateVisual();
            };
        }
        _tipTimer.Stop();
        _tipTimer.Start();
    }

    private void HideTip()
    {
        _tipTimer?.Stop();
        if (!_tipShown && _tipBar == null)
            return;
        _tipShown = false;
        _tipBar = null;
        InvalidateVisual();
    }

    /// <summary>悬停气泡内容：标题 / 时间 / 状态 / 优先级 / 子任务进度 / 备注摘要。字号与任务条一致（12）。</summary>
    private static List<TipLine> BuildTipLines(TaskItem t)
    {
        var lines = new List<TipLine>
        {
            new(t.Title, Palette.Text, 12, FontWeight.Bold),
            new("时间：" + t.RangeText, Palette.Text2, 12, FontWeight.Normal),
            new("状态：" + t.StatusText, t.IsOverdue ? Palette.Red : Palette.Text2, 12, FontWeight.Normal),
            new($"优先级：{t.PriorityLabel}" + (string.IsNullOrWhiteSpace(t.Project) ? "" : $"　项目：{t.Project}"),
                Palette.Text2, 12, FontWeight.Normal),
        };
        if (t.Subtasks.Count > 0)
            lines.Add(new($"子任务：{t.Subtasks.Count(s => s.IsDone)}/{t.Subtasks.Count} 完成",
                Palette.Text2, 12, FontWeight.Normal));
        if (!string.IsNullOrWhiteSpace(t.Notes))
            lines.Add(new("备注：" + (t.Notes.Length > 60 ? t.Notes[..60] + "…" : t.Notes),
                Palette.Text3, 12, FontWeight.Normal));
        return lines;
    }

    /// <summary>「+N」条的悬停气泡：列出这一周被收起的所有任务。</summary>
    private static List<TipLine> BuildOverflowLines(List<TaskItem> hidden)
    {
        var lines = new List<TipLine> { new($"还有 {hidden.Count} 项任务", Palette.Text, 12, FontWeight.Bold) };
        foreach (var t in hidden.Take(10))
            lines.Add(new("· " + t.Title + "　" + t.RangeText, Palette.Text2, 12, FontWeight.Normal));
        if (hidden.Count > 10)
            lines.Add(new($"…等共 {hidden.Count} 项", Palette.Text3, 12, FontWeight.Normal));
        return lines;
    }

    private static TextLayout MakeLayout(string text, Color color, double size, FontWeight weight,
        double maxWidth, TextWrapping wrap)
        => new(text, new Typeface(Ui.Font, FontStyle.Normal, weight), Palette.F(size), Palette.B(color),
            TextAlignment.Left, wrap, TextTrimming.None, null, FlowDirection.LeftToRight, maxWidth);

    /// <summary>
    /// 单层气泡：主题底色 + 主题色细边 + 圆角 8，简洁不抢眼；直接画在控件里并夹在可视范围内，
    /// 不会被窗口边缘裁掉。
    /// </summary>
    private void DrawTip(DrawingContext ctx)
    {
        if (!_tipShown || _tipBar is not { } b)
            return;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 60 || h < 60)
            return;

        var lines = b.IsOverflow ? BuildOverflowLines(b.Hidden!) : BuildTipLines(b.Task!);
        const double padX = 10, padY = 8;
        var spacing = Palette.F(3);

        // 先按不换行量出自然宽度，再给气泡一个不宽于 280 的内容宽度，超长行自动换行。
        var natural = 0.0;
        foreach (var line in lines)
            natural = Math.Max(natural,
                MakeLayout(line.Text, line.Color, line.Size, line.Weight, double.PositiveInfinity, TextWrapping.NoWrap).Width);
        var contentW = Math.Clamp(natural, Palette.F(120), Palette.F(280));
        contentW = Math.Min(contentW, Math.Max(40, w - padX * 2 - 8));

        var layouts = new List<TextLayout>();
        var contentH = 0.0;
        foreach (var line in lines)
        {
            var lay = MakeLayout(line.Text, line.Color, line.Size, line.Weight, contentW, TextWrapping.Wrap);
            layouts.Add(lay);
            contentH += lay.Height + spacing;
        }
        contentH = Math.Max(0, contentH - spacing);

        var bw = contentW + padX * 2;
        var bh = contentH + padY * 2;
        var x = _pointer.X + 14;
        if (x + bw > w - 4)
            x = _pointer.X - bw - 14;
        var y = _pointer.Y + 18;
        if (y + bh > h - 4)
            y = _pointer.Y - bh - 12;
        x = Math.Clamp(x, 4, Math.Max(4, w - bw - 4));
        y = Math.Clamp(y, 4, Math.Max(4, h - bh - 4));

        var box = new Rect(x, y, bw, bh);
        // 柔和投影（与回顾数字面板同款），无描边
        Ui.DrawSoftShadow(ctx, box, 8);
        ctx.DrawRectangle(Palette.B(Palette.Card), null, box, 8, 8);

        var tx = box.X + padX;
        var ty = box.Y + padY;
        foreach (var lay in layouts)
        {
            lay.Draw(ctx, new Point(tx, ty));
            ty += lay.Height + spacing;
        }
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 40 || h < 40)
            return;

        var cw = w / 7.0;
        var ch = h / Rows;
        var today = DateTime.Today;
        var first = FirstDay;

        // ── 背景格子（今日不铺整格底色，只把日期数字做成蓝色圆形高亮）──
        for (int i = 0; i < Rows * 7; i++)
        {
            var d = first.AddDays(i);
            var r = CellRect(i, cw, ch);
            var inMonth = d.Month == _month.Month && d.Year == _month.Year;
            var isToday = d.Date == today;
            var isHover = _hoverDay.HasValue && _hoverDay.Value.Date == d.Date;
            var bg = inMonth ? Palette.Card : Palette.GrayLight;
            var brush = Palette.B(bg);
            var pen = new Pen(Palette.B(Palette.Line), 1);
            ctx.DrawRectangle(brush, pen, r, 8, 8);
            if (isHover)
                ctx.DrawRectangle(null, new Pen(Palette.B(Palette.Accent), 0.9), r, 8, 8);

            var numTxt = Ft(d.Day.ToString(), isToday ? Colors.White : inMonth ? Palette.Text2 : Palette.Text3, 11 * TextScale,
                isToday ? FontWeight.Bold : null);
            var numX = r.X + 8;
            var numY = r.Y + 5;
            if (isToday)
            {
                // 白色加粗数字 + 蓝色圆形底衬（Palette.Accent），圆直径 23、与数字同心。
                const double dia = 23;
                var center = new Point(numX + numTxt.Width / 2, numY + numTxt.Height / 2);
                ctx.DrawEllipse(Palette.B(Palette.Accent), null, center, dia / 2, dia / 2);
                ctx.DrawText(numTxt, new Point(center.X - numTxt.Width / 2, center.Y - numTxt.Height / 2));
            }
            else
            {
                ctx.DrawText(numTxt, new Point(numX, numY));
            }
            if (d.Day == 1)
            {
                var m = Ft(d.ToString("M月"), Palette.Text3, 9 * TextScale);
                // 今日的“1 日”数字被圆衬占得更宽，月份标签相应右移，避免重叠。
                var monthX = isToday ? numX + Math.Max(numTxt.Width, 23) + 6 : numX + numTxt.Width + 4;
                ctx.DrawText(m, new Point(monthX, r.Y + 7));
            }
            if (isToday)
            {
                var tag = Ft("今天", Palette.Accent, 9 * TextScale, FontWeight.SemiBold);
                ctx.DrawText(tag, new Point(r.Right - tag.Width - 8, r.Y + 7));
            }
        }

        // ── 任务条 ──
        var bars = Bars();
        foreach (var b in bars)
        {
            if (b.IsOverflow)
            {
                var n = b.Hidden!.Count;
                ctx.DrawRectangle(Palette.B(Palette.GrayLight), null, new RoundedRect(b.Rect, new CornerRadius(3)));
                var txt = Ft($"+{n}", Palette.Text3, 12, FontWeight.SemiBold);
                ctx.DrawText(txt, new Point(b.Rect.X + 6, b.Rect.Y + (b.Rect.Height - txt.Height) / 2));
                if (ReferenceEquals(b, _hoverBar))
                    ctx.DrawRectangle(null, new Pen(Palette.B(Palette.Accent), 1), new RoundedRect(b.Rect, new CornerRadius(3)));
                continue;
            }

            var t = b.Task!;
            var isHover = ReferenceEquals(b, _hoverBar);
            var isSelected = ReferenceEquals(t, _selected);
            var color = t.IsDone ? Palette.Text3 : Palette.CategoryColor(t.Category);
            var fill = t.IsDone ? Palette.GrayLight : Palette.CategoryLight(t.Category);
            var rad = Math.Max(2, Math.Min(4, b.Rect.Height / 2));
            var rr = new CornerRadius(rad);
            ctx.DrawRectangle(Palette.B(fill), null, new RoundedRect(b.Rect, rr));
            if (b.StartsHere && b.Rect.Height >= 10)
                ctx.DrawRectangle(Palette.B(color), null,
                    new Rect(b.Rect.X + 4, b.Rect.Y + b.Rect.Height / 2 - 2, 4, 4), 2, 2);

            var padL = b.StartsHere ? 12 : 4;
            using (ctx.PushClip(new Rect(b.Rect.X + padL, b.Rect.Y, Math.Max(0, b.Rect.Width - padL - 4), b.Rect.Height)))
            {
                var size = 12;
                var txt = Ft(t.Title, t.IsDone ? Palette.Text3 : Palette.Text2, size, isHover ? FontWeight.Bold : null);
                var ty = b.Rect.Y + (b.Rect.Height - txt.Height) / 2;
                ctx.DrawText(txt, new Point(b.Rect.X + padL, ty));
            }
            // 单击选中：深灰细描边（悬停只加粗文字，避免“跳动”）。
            if (isSelected)
                ctx.DrawRectangle(null, new Pen(Palette.B(Color.Parse("#4A5160")), 1.2), new RoundedRect(b.Rect, rr));
        }

        DrawTip(ctx);
    }

    private static Rect CellRect(int i, double cw, double ch)
    {
        var c = i % 7;
        var r = i / 7;
        return new Rect(c * cw + 3, r * ch + 3, Math.Max(2, cw - 6), Math.Max(2, ch - 6));
    }

    private static FormattedText Ft(string text, Color color, double size, FontWeight? weight = null)
        => new(text, TextCulture, FlowDirection.LeftToRight,
            new Typeface(Ui.Font, FontStyle.Normal, weight ?? FontWeight.Normal), Palette.F(size), Palette.B(color));

    private static readonly CultureInfo TextCulture = CultureInfo.CurrentCulture;
}
