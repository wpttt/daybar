using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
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
/// 近 7 天完成柱状图（对齐 macOS <c>ReviewView.WeeklyBarChart</c>）：
/// 每列 = 数量 + 圆角 3 的柱子（宽 20，最大高 78）+ 日期；底对齐，等分整宽。
/// 今天列用 accent 实色 + semibold，其余用 accent 35%；0 计数画 2px 的 line 色条。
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

        var today = DateTime.Today;
        var peak = Math.Max(1, _days.Max(d => d.Count));
        var colW = w / _days.Count;
        var gap = Palette.F(Gap);
        var radius = Palette.F(3);
        // 列数多（近 30 天）时柱子按列宽收窄，标签也只留关键的，避免互相压住。
        var dense = _days.Count > 14;
        var barW = dense ? Math.Min(Palette.F(BarWidth), Math.Max(Palette.F(2), colW - gap)) : Palette.F(BarWidth);

        for (var i = 0; i < _days.Count; i++)
        {
            var (day, count) = _days[i];
            var isToday = day.Date == today;
            var labelColor = isToday ? Palette.Accent : Palette.Text3;
            var cx = colW * i + colW / 2;

            // macOS 用 Foundation 的 EEE（zh_CN 下是「周三」）；.NET 的等价缩写是 ddd，EEE 会被当成字面量。
            var dateText = ReviewDraw.Text(isToday ? "今天" : day.ToString("ddd", ReviewDraw.Zh), 10, labelColor);
            var countText = ReviewDraw.Text(count.ToString(CultureInfo.InvariantCulture), 10, labelColor,
                isToday ? FontWeight.SemiBold : FontWeight.Normal);

            var barH = count == 0 ? Palette.F(2) : Math.Max(Palette.F(6), Palette.F(MaxBar) * count / peak);
            var dateTop = h - dateText.Height;
            var barTop = dateTop - gap - barH;

            var brush = count == 0
                ? Palette.B(Palette.Line)
                : isToday ? Palette.B(Palette.Accent) : Palette.BA(Palette.Accent, 0.35);

            ctx.DrawRectangle(brush, null, new Rect(cx - barW / 2, barTop, barW, barH), radius, radius);
            // 列数多时只给有数据的日子标数字、只给首尾标日期，避免文字互相压住。
            if (!dense || count > 0)
                ctx.DrawText(countText, new Point(cx - countText.Width / 2, barTop - gap - countText.Height));
            if (!dense || isToday || i == 0)
                ctx.DrawText(dateText, new Point(cx - dateText.Width / 2, dateTop));
        }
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
