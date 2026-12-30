using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Services;

namespace DayBar.Views.Pages;

/// <summary>近 7 天里的某一天及其完成量（对应 macOS <c>DayCount</c>）。</summary>
public readonly record struct ReviewDay(DateTime Day, int Count);

/// <summary>分类占比的一片（对应 macOS <c>CategorySlice</c>）。</summary>
public readonly record struct ReviewSlice(string Name, int Count);

/// <summary>回顾页自绘控件共用的文字与文案工具。</summary>
internal static class ReviewDraw
{
    /// <summary>与 macOS 的 <c>Locale(identifier: "zh_CN")</c> 对齐：星期缩写、日期文案都不随系统语言变。</summary>
    public static readonly CultureInfo Zh = new("zh-CN");

    public static FormattedText Text(string text, double size, Color color, FontWeight? weight = null)
        => new(text, Zh, FlowDirection.LeftToRight,
            new Typeface(Ui.Font, FontStyle.Normal, weight ?? FontWeight.Normal),
            Palette.F(size), Palette.B(color));
}

/// <summary>
/// 近 N 天完成柱状图：
/// 每列 = 数量 + 圆角 3 的柱子（宽 20，最大高 78）+ 日期；底对齐，等分整宽。
/// 7 天用星期标注；30 天用 M/d，标注间隔随宽度自适应（今天必标）。
/// 所有非零柱统一 accent 色，今天不再特殊着色。
/// </summary>
public sealed class WeeklyBarChart : Control
{
    private const double MaxBar = 78;
    private const double BarWidth = 20;
    private const double Gap = 4;

    private readonly IReadOnlyList<ReviewDay> _days;

    public WeeklyBarChart(IReadOnlyList<ReviewDay> days)
    {
        _days = days;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Top;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var label = ReviewDraw.Text("0", 10, Palette.Text3).Height;
        return new Size(0, label * 2 + Palette.F(Gap) * 2 + Palette.F(MaxBar));
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (_days.Count == 0 || w <= 10 || h <= 10)
            return;

        var peak = Math.Max(1, _days.Max(d => d.Count));
        var colW = w / _days.Count;
        var gap = Palette.F(Gap);
        var radius = Palette.F(3);
        // 列数多（近 30 天）时柱子按列宽收窄、日期标注按可用宽度跳着画，避免文字互相压住。
        var dense = _days.Count > 14;
        var barW = dense ? Math.Min(Palette.F(BarWidth), Math.Max(Palette.F(2), colW - gap)) : Palette.F(BarWidth);
        var dateW = ReviewDraw.Text("12/31", 10, Palette.Text3).Width;
        var step = dense ? Math.Max(1, (int)Math.Ceiling((dateW + Palette.F(6)) / Math.Max(1, colW))) : 1;

        for (var i = 0; i < _days.Count; i++)
        {
            var (day, count) = _days[i];
            var cx = colW * i + colW / 2;

            // 7 天用星期（周一…周日）；30 天用具体日期 M/d。
            var label = dense ? day.ToString("M/d", ReviewDraw.Zh) : day.ToString("ddd", ReviewDraw.Zh);
            var dateText = ReviewDraw.Text(label, 10, Palette.Text3);
            var countText = ReviewDraw.Text(count.ToString(CultureInfo.InvariantCulture), 10, Palette.Text3);

            var barH = count == 0 ? Palette.F(2) : Math.Max(Palette.F(6), Palette.F(MaxBar) * count / peak);
            var dateTop = h - dateText.Height;
            var barTop = dateTop - gap - barH;

            var brush = count == 0 ? Palette.B(Palette.Line) : Palette.B(Palette.Scheme);
            ctx.DrawRectangle(brush, null, new Rect(cx - barW / 2, barTop, barW, barH), radius, radius);

            // 30 天只给有数据的日子标数字；日期从今天往前每 step 天标一个，今天必标。
            if (!dense || count > 0)
            {
                var tx = Math.Clamp(cx - countText.Width / 2, 0, Math.Max(0, w - countText.Width));
                ctx.DrawText(countText, new Point(tx, barTop - gap - countText.Height));
            }
            if (!dense || i == _days.Count - 1 || (_days.Count - 1 - i) % step == 0)
            {
                var tx = Math.Clamp(cx - dateText.Width / 2, 0, Math.Max(0, w - dateText.Width));
                ctx.DrawText(dateText, new Point(tx, dateTop));
            }
        }
    }
}

/// <summary>
/// 全年任务日历热力图（GitHub 贡献图样式）：
/// 周一为每周首日，约 53 列 × 7 行；顶部中文月份，左侧一/三/五；格子边长随宽度在 6–14 逻辑像素间自适应。
/// 0 = Line 灰；1/2/3/≥4 分别 accent 30% / 55% / 80% / 100%。
/// 悬停自绘气泡显示「M月d日 · N 项任务」；点击回调节点（由页面跳到日历并选中该日）。
/// </summary>
public sealed class YearHeatmap : Control
{
    private const double CellMin = 6;
    private const double CellMax = 14;
    private const double CellGap = 2;
    private const double LeftGutter = 18;
    private const double TopGap = 4;

    private readonly int _year;
    private readonly IReadOnlyDictionary<DateTime, int> _heat;
    private readonly Action<DateTime> _onPick;
    private readonly DateTime _yearStart;
    private readonly int _offset;
    private readonly int _days;
    private readonly int _weeks;

    private DateTime? _hover;
    private Point _pointer;

    public YearHeatmap(int year, IReadOnlyDictionary<DateTime, int> heat, Action<DateTime> onPick)
    {
        _year = year;
        _heat = heat;
        _onPick = onPick;
        _yearStart = new DateTime(year, 1, 1);
        _offset = ((int)_yearStart.DayOfWeek + 6) % 7;   // 周一 = 0，周一为首行
        _days = DateTime.IsLeapYear(year) ? 366 : 365;
        _weeks = (_offset + _days + 6) / 7;

        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Top;
        Cursor = new Cursor(StandardCursorType.Hand);

        PointerMoved += (_, e) =>
        {
            var p = e.GetPosition(this);
            _pointer = p;
            var day = Hit(p);
            if (day != _hover || day != null)
            {
                _hover = day;
                InvalidateVisual();
            }
        };
        PointerExited += (_, _) =>
        {
            _hover = null;
            InvalidateVisual();
        };
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            if (Hit(e.GetPosition(this)) is { } day)
            {
                e.Handled = true;
                _onPick(day);
            }
        };
    }

    private double CellSize(double width)
    {
        if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0)
            return Palette.F(CellMin);
        var gap = Palette.F(CellGap);
        var avail = width - Palette.F(LeftGutter) - gap * (_weeks - 1);
        return Math.Clamp(avail / _weeks, Palette.F(CellMin), Palette.F(CellMax));
    }

    /// <summary>热力图整块（左侧星期列 + 网格）在当前宽度下居中时的网格起点。</summary>
    private double GridLeft(double width, double cell)
    {
        var gutter = Palette.F(LeftGutter);
        var gap = Palette.F(CellGap);
        var total = gutter + _weeks * cell + (_weeks - 1) * gap;
        return Math.Max(gutter, (width - total) / 2 + gutter);
    }

    private double Top(double cell) => ReviewDraw.Text("1月", 9, Palette.Text3).Height + Palette.F(TopGap);

    protected override Size MeasureOverride(Size availableSize)
    {
        var cell = CellSize(availableSize.Width);
        var gap = Palette.F(CellGap);
        return new Size(0, Top(cell) + 7 * cell + 6 * gap);
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        if (w <= 1)
            return;

        var cell = CellSize(w);
        var gap = Palette.F(CellGap);
        var left = GridLeft(w, cell);
        var top = Top(cell);
        var radius = Palette.F(2);

        for (var d = 0; d < _days; d++)
        {
            var date = _yearStart.AddDays(d);
            var idx = _offset + d;
            var col = idx / 7;
            var row = idx % 7;
            var x = left + col * (cell + gap);
            var y = top + row * (cell + gap);
            var count = _heat.TryGetValue(date, out var c) ? c : 0;
            var brush = count switch
            {
                <= 0 => Palette.B(Palette.Line),
                1 => Palette.BA(Palette.Scheme, 0.30),
                2 => Palette.BA(Palette.Scheme, 0.55),
                3 => Palette.BA(Palette.Scheme, 0.80),
                _ => Palette.B(Palette.Scheme),
            };
            ctx.DrawRectangle(brush, null, new Rect(x, y, cell, cell), radius, radius);
        }

        // 月份标签：放在每月第一天所在列，和上一标签重叠时跳过。
        var lastRight = double.NegativeInfinity;
        for (var m = 1; m <= 12; m++)
        {
            var first = new DateTime(_year, m, 1);
            var col = (_offset + (first - _yearStart).Days) / 7;
            var x = left + col * (cell + gap);
            var label = ReviewDraw.Text($"{m}月", 9, Palette.Text3);
            if (x < lastRight + Palette.F(4) || x + label.Width > w)
                continue;
            ctx.DrawText(label, new Point(x, 0));
            lastRight = x + label.Width;
        }

        // 左侧星期标签：一 / 三 / 五（行号 1 / 3 / 5，周一为首行）。
        foreach (var (row, text) in new[] { (1, "一"), (3, "三"), (5, "五") })
        {
            var label = ReviewDraw.Text(text, 8.5, Palette.Text3);
            var y = top + row * (cell + gap) + (cell - label.Height) / 2;
            ctx.DrawText(label, new Point(left - Palette.F(LeftGutter), y));
        }

        DrawTip(ctx, w);
    }

    private DateTime? Hit(Point p)
    {
        var w = Bounds.Width;
        if (w <= 1)
            return null;
        var cell = CellSize(w);
        var gap = Palette.F(CellGap);
        var left = GridLeft(w, cell);
        var top = Top(cell);
        if (p.X < left || p.Y < top)
            return null;
        var col = (int)((p.X - left) / (cell + gap));
        var row = (int)((p.Y - top) / (cell + gap));
        if (col < 0 || col >= _weeks || row < 0 || row >= 7)
            return null;
        var cellX = left + col * (cell + gap);
        var cellY = top + row * (cell + gap);
        if (p.X > cellX + cell || p.Y > cellY + cell)
            return null;
        var d = col * 7 + row - _offset;
        return d < 0 || d >= _days ? null : _yearStart.AddDays(d);
    }

    private void DrawTip(DrawingContext ctx, double w)
    {
        if (_hover is not { } day)
            return;
        var count = _heat.TryGetValue(day, out var c) ? c : 0;
        var lay = ReviewDraw.Text($"{day:M月d日} · {count} 项任务", 10.5, Palette.Text);
        const double padX = 10, padY = 7;
        var bw = lay.Width + padX * 2;
        var bh = lay.Height + padY * 2;
        var h = Bounds.Height;
        var x = _pointer.X + 14;
        if (x + bw > w - 4)
            x = _pointer.X - bw - 14;
        var y = _pointer.Y + 18;
        if (y + bh > h - 4)
            y = _pointer.Y - bh - 12;
        x = Math.Clamp(x, 4, Math.Max(4, w - bw - 4));
        y = Math.Clamp(y, 4, Math.Max(4, h - bh - 4));

        var box = new Rect(x, y, bw, bh);
        Ui.DrawSoftShadow(ctx, box, 8);
        ctx.DrawRectangle(Palette.B(Palette.Card), null, box, 8, 8);
        ctx.DrawText(lay, new Point(box.X + padX, box.Y + padY));
    }
}

/// <summary>
/// 自适应多列容器：可用宽度 ≥ 断点时子项等宽并排，否则纵向堆叠，间距 14。
/// 用于「时间分布 | 项目统计」（2 列，820）和「已完成 / 逾期 / 待办」三面板（3 列，900）。
/// </summary>
public sealed class ResponsiveColumns : Panel
{
    private readonly int _columns;
    private readonly double _breakpoint;
    private readonly double _spacing;

    public ResponsiveColumns(int columns, double breakpoint, double spacing = 14)
    {
        _columns = Math.Max(1, columns);
        _breakpoint = breakpoint;
        _spacing = spacing;
    }

    private bool SideBySide(double width) => _columns > 1 && width >= Palette.F(_breakpoint);

    protected override Size MeasureOverride(Size availableSize)
    {
        var n = Children.Count;
        if (n == 0)
            return default;
        var gap = Palette.F(_spacing);
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        if (SideBySide(width))
        {
            var colW = Math.Max(0, (width - gap * (_columns - 1)) / _columns);
            var height = 0.0;
            foreach (var child in Children)
            {
                child.Measure(new Size(colW, double.PositiveInfinity));
                height = Math.Max(height, child.DesiredSize.Height);
            }
            return new Size(width, height);
        }

        var total = 0.0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            total += child.DesiredSize.Height;
        }
        if (n > 1)
            total += gap * (n - 1);
        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var n = Children.Count;
        if (n == 0)
            return finalSize;
        var gap = Palette.F(_spacing);
        if (SideBySide(finalSize.Width))
        {
            var colW = Math.Max(0, (finalSize.Width - gap * (_columns - 1)) / _columns);
            for (var i = 0; i < n; i++)
                Children[i].Arrange(new Rect(i * (colW + gap), 0, colW, finalSize.Height));
        }
        else
        {
            var y = 0.0;
            foreach (var child in Children)
            {
                var h = child.DesiredSize.Height;
                child.Arrange(new Rect(0, y, finalSize.Width, h));
                y += h + gap;
            }
        }
        return finalSize;
    }
}

/// <summary>
/// 时间分布环形图（对齐 macOS <c>ReviewView.CategoryBreakdown.donut</c>）：
/// 110×110、环宽 14、轨道 grayLight、弧从 12 点起顺时针、中心写总数 +「已完成」。
/// </summary>
public sealed class CategoryDonut : Control
{
    private const double Diameter = 110;
    private const double RingWidth = 14;

    private readonly IReadOnlyList<ReviewSlice> _slices;
    private readonly int _total;

    public CategoryDonut(IReadOnlyList<ReviewSlice> slices)
    {
        _slices = slices;
        _total = slices.Sum(s => s.Count);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var s = Palette.F(Diameter);
        return new Size(s, s);
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        var lineW = Palette.F(RingWidth);
        var r = Math.Min(w, h) / 2 - lineW / 2;
        if (r <= 0)
            return;

        var cx = w / 2;
        var cy = h / 2;
        var ring = new Rect(cx - r, cy - r, r * 2, r * 2);

        // 轨道：Circle().strokeBorder(Palette.grayLight, lineWidth: 14)
        ctx.DrawEllipse(null, new Pen(Palette.B(Palette.GrayLight), lineW), ring);

        if (_total > 0)
        {
            var acc = 0.0;
            foreach (var slice in _slices)
            {
                var span = (double)slice.Count / _total;
                var brush = Palette.B(Palette.CategoryColor(slice.Name));
                if (span >= 0.9999)
                    ctx.DrawEllipse(null, new Pen(brush, lineW), ring);   // 单片占满：整圆
                else if (span > 0)
                    ctx.DrawGeometry(null, new Pen(brush, lineW, null, PenLineCap.Flat), Arc(cx, cy, r, acc, acc + span));
                acc += span;
            }
        }

        // 中心：总数（18 semibold）+「已完成」（10 text3），VStack(spacing: 0) 居中
        var totalText = ReviewDraw.Text(_total.ToString(CultureInfo.InvariantCulture), 18, Palette.Text, FontWeight.SemiBold);
        var caption = ReviewDraw.Text("已完成", 10, Palette.Text3);
        var top = cy - (totalText.Height + caption.Height) / 2;
        ctx.DrawText(totalText, new Point(cx - totalText.Width / 2, top));
        ctx.DrawText(caption, new Point(cx - caption.Width / 2, top + totalText.Height));
    }

    /// <summary>一段弧：角度 = 360×比例 − 90（0 比例 = 12 点方向），顺时针。</summary>
    private static StreamGeometry Arc(double cx, double cy, double r, double start, double end)
    {
        var a0 = (360 * start - 90) * Math.PI / 180;
        var a1 = (360 * end - 90) * Math.PI / 180;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(cx + r * Math.Cos(a0), cy + r * Math.Sin(a0)), false);
            ctx.ArcTo(new Point(cx + r * Math.Cos(a1), cy + r * Math.Sin(a1)),
                new Size(r, r), 0, a1 - a0 > Math.PI, SweepDirection.Clockwise);
            ctx.EndFigure(false);
        }
        return geometry;
    }
}
