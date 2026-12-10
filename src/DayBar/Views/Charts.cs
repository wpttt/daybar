using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>甘特图：日期轴在底部，今天之前的任务也画；可横向拖动/滚轮平移查看更早或更晚。</summary>
public class GanttChart : Control
{
    private readonly MainViewModel _vm;
    private const double PadL = 8, PadR = 8, AxisH = 26, PadTop = 6;
    private double _offset;      // 相对默认窗口（今天-7 天）的平移天数
    private bool _drag;
    private Point _last;
    private double _dragDays;

    // 渲染期间由 Render 计算，供鼠标事件换算像素 → 天数（保证手感与画面一致）
    private double _pxPerDay = 46;

    // 悬停气泡 + 双击编辑：命中区域在 Render 里收集
    private readonly List<(Rect Rect, Models.TaskItem Task)> _hits = new();
    private Models.TaskItem? _hover;
    private Point _pointer;
    private bool _tipShown;
    private DispatcherTimer? _tipTimer;

    public event Action<Models.TaskItem>? TaskActivated;

    public GanttChart(MainViewModel vm)
    {
        _vm = vm;
        MinHeight = 200;
        ClipToBounds = true;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        _vm.Changed += OnViewModelChanged;
        DetachedFromVisualTree += (_, _) => _vm.Changed -= OnViewModelChanged;

        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            _drag = true;
            _last = e.GetPosition(this);
            _dragDays = _offset;
            e.Pointer.Capture(this);
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (!_drag)
            {
                UpdateHover(e.GetPosition(this));
                return;
            }
            var p = e.GetPosition(this);
            // 像素位移 → 天数位移：向左拖 = 看更早（offset 变小）
            _offset = Math.Round(_dragDays - (p.X - _last.X) / Math.Max(6, _pxPerDay), 2);
            InvalidateVisual();
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            _drag = false;
            e.Pointer.Capture(null);
        };
        PointerCaptureLost += (_, _) => _drag = false;
        PointerExited += (_, _) => { _hover = null; _tipShown = false; _tipTimer?.Stop(); InvalidateVisual(); };
        DoubleTapped += (_, e) =>
        {
            var hit = HitTest(e.GetPosition(this));
            if (hit == null)
                return;
            e.Handled = true;
            TaskActivated?.Invoke(hit);
        };
        PointerWheelChanged += (_, e) =>
        {
            _offset = Math.Round(_offset + (e.Delta.Y > 0 ? -3 : 3), 2);
            InvalidateVisual();
            e.Handled = true;
        };
    }

    private void OnViewModelChanged() => InvalidateVisual();

    /// <summary>可视天数由宽度决定；过宽时按小数天数走，避免每跨一档尺寸就跳变。</summary>
    private static double VisibleDays(double w) => Math.Max(10, w / 46);

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        _hits.Clear();
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 20 || h <= 60)
            return;

        var span = VisibleDays(w);
        var startX = DateTime.Today.AddDays(-7 + Math.Floor(_offset));
        // 网格点按「天」对齐：第 i 个刻度就是 startX + i 天，画到正好铺满宽度
        var pxPerDay = (w - PadL - PadR) / span;
        _pxPerDay = pxPerDay;
        double X(DateTime d) => PadL + (d.Date - startX.Date).TotalDays * pxPerDay;

        var axisY = h - AxisH;
        var dayCount = (int)Math.Ceiling(span) + 1;
        var todayX = X(DateTime.Today);
        // 网格 + 底部日期刻度（只在底部画一次日期，避免顶部/底部重复）
        for (int i = 0; i < dayCount; i++)
        {
            var d = startX.AddDays(i);
            var x = PadL + i * pxPerDay;
            if (x > w)
                break;
            var weekday = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            ctx.DrawLine(new Pen(Palette.BA(weekday ? Palette.Text3 : Palette.Line, weekday ? 0.34 : 0.5), 1),
                new Point(x, PadTop), new Point(x, axisY));
            if (d.Day == 1)
            {
                var mft = Ft(d.ToString("M月"), Palette.Text2, Palette.F(11), FontWeight.SemiBold);
                var mx = Math.Clamp(x + 2, 0, Math.Max(0, w - mft.Width));
                ctx.DrawText(mft, new Point(Math.Min(mx, Math.Max(0, w - mft.Width)), axisY + 6));
            }
        }
        // 每 46px 一个日刻度
        var step = Math.Max(1, (int)Math.Round(46 / pxPerDay));
        var todayDate = DateTime.Today.Date;
        for (int i = 0; i < dayCount; i += step)
        {
            var d = startX.AddDays(i);
            var x = PadL + i * pxPerDay;
            if (x > w - 12)
                break;
            if (d.Day == 1)
                continue;
            if (d.Date == todayDate)
                continue;   // 今天由红色标注单独画，避免两行字叠在一起
            var ft = Ft(d.ToString("M/d"), Palette.Text3, Palette.F(11));
            var lx = Math.Clamp(x - ft.Width / 2, 0, Math.Max(0, w - ft.Width));
            ctx.DrawText(ft, new Point(lx, axisY + 6));
        }
        ctx.DrawLine(new Pen(Palette.B(Palette.Line), 1), new Point(0, axisY), new Point(w, axisY));

        // 今天竖线（虚线；「今天」二字与虚线中心对齐，且不跟具体日期）
        var tx = todayX;
        if (tx >= -1 && tx <= w + 1)
        {
            ctx.DrawLine(new Pen(Palette.B(Palette.Red), 1.4, new DashStyle(new double[] { 4, 3 }, 0)),
                new Point(tx, PadTop), new Point(tx, axisY));
            var tft = Ft("今天", Palette.Red, Palette.F(11), FontWeight.SemiBold);
            var lx = Math.Clamp(tx - tft.Width / 2, 0, Math.Max(0, w - tft.Width));
            ctx.DrawText(tft, new Point(lx, axisY + 6));
        }

        // 任务条：包含已过期/更早开始的
        var end = startX.AddDays(dayCount);
        var tasks = _vm.AllTasks
            .Where(t => !t.IsDone)
            .Select(t => (t, start: BarStart(t), end: BarEnd(t)))
            .Where(x => x.start.HasValue && x.end.HasValue
                        && x.end.Value.Date >= startX.Date && x.start!.Value.Date <= end.Date)
            .OrderBy(x => x.end)
            .Take(24)
            .ToList();
        if (tasks.Count == 0)
        {
            var hint = new FormattedText("这段时间没有安排任务；拖动可平移时间轴。", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Font), Palette.F(11), Palette.B(Palette.Text3));
            ctx.DrawText(hint, new Point((w - hint.Width) / 2, (axisY + PadTop) / 2));
            return;
        }

        var top = PadTop + 8;
        var rowH = Math.Min(36, Math.Max(20, (axisY - top - 2) / tasks.Count));
        var barH = Math.Max(15, rowH - 7);

        for (int r = 0; r < tasks.Count; r++)
        {
            var (t, bs, be) = tasks[r];
            var y = top + r * rowH;
            var color = Palette.CategoryColor(t.Category);
            var sx = Math.Clamp(X(bs!.Value), 0, Math.Max(0, w - 6));
            // 先算右端再回推左端，保证 clamp 的 min <= max（min>max 会抛异常，导致切到甘特视图时整体退出）
            var ex = Math.Clamp(X(be!.Value) + pxPerDay, Math.Min(sx + 6, w), w);
            sx = Math.Min(sx, Math.Max(0, ex - 14));
            var rect = new Rect(sx, y, ex - sx, barH);
            _hits.Add((new Rect(sx, y - 2, Math.Max(14, ex - sx), barH + 4), t));
            var days = Math.Max(0, (be.Value.Date - bs.Value.Date).TotalDays);
            if (days < 1)
            {
                // 单日任务：画一个小圆点标记，文字放到右侧，避免一行字被截成「评…」
                var side = Math.Max(12, barH - 4);
                _hits.Add((new Rect(sx, y, side + 10, barH), t));
                ctx.FillRectangle(Palette.B(color), new Rect(sx, y + (barH - side) / 2, side, side), 4);
                var tf = new FormattedText(t.Title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(Ui.Font), Palette.F(10.5), Palette.B(Palette.Text));
                var lx = sx + side + 7;
                var maxTw = w - lx - 6;
                if (maxTw > 12 && tf.Width > maxTw)
                {
                    var cut = t.Title;
                    while (cut.Length > 1 && tf.Width > maxTw)
                    {
                        cut = cut.Substring(0, cut.Length - 1);
                        tf = new FormattedText(cut + "…", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                            new Typeface(Ui.Font), Palette.F(10.5), Palette.B(Palette.Text));
                    }
                }
                if (tf.Width <= maxTw || maxTw <= 12)
                    ctx.DrawText(tf, new Point(lx, y + (barH - tf.Height) / 2));
                continue;
            }

            ctx.FillRectangle(Palette.B(color), rect, 5);

            var label = t.Title;
            var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Font), Palette.F(10.5), Palette.B(Colors.White));
            var maxW = Math.Max(0, rect.Width - 12);
            if (ft.Width > maxW)
            {
                while (label.Length > 1 && ft.Width > maxW)
                {
                    label = label.Substring(0, label.Length - 1);
                    ft = new FormattedText(label + "…", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        new Typeface(Ui.Font), Palette.F(10.5), Palette.B(Colors.White));
                }
            }
            if (ft.Width <= maxW)
                ctx.DrawText(ft, new Point(sx + 6, y + (barH - ft.Height) / 2));
        }

        DrawTip(ctx);
    }

    private Models.TaskItem? HitTest(Point p)
    {
        for (int i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Rect.Contains(p))
                return _hits[i].Task;
        return null;
    }

    private void UpdateHover(Point p)
    {
        _pointer = p;
        var hit = HitTest(p);
        if (ReferenceEquals(hit, _hover))
        {
            if (_tipShown)
                InvalidateVisual(); // 气泡跟随指针
            return;
        }
        _hover = hit;
        _tipShown = false;
        _tipTimer?.Stop();
        if (hit != null)
        {
            _tipTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _tipTimer.Tick -= OnTipTick;
            _tipTimer.Tick += OnTipTick;
            _tipTimer.Start();
        }
        InvalidateVisual();
    }

    private void OnTipTick(object? sender, EventArgs e)
    {
        _tipTimer!.Stop();
        if (_hover == null)
            return;
        _tipShown = true;
        InvalidateVisual();
    }

    /// <summary>甘特图悬停气泡：与月历完全同款 —— 单层圆角、无描边、柔和投影、12 号字。</summary>
    private void DrawTip(DrawingContext ctx)
    {
        if (!_tipShown || _hover is not { } t)
            return;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 60 || h < 60)
            return;

        var lines = new List<(string Text, Color Color, FontWeight Weight)>
        {
            (t.Title, Palette.Text, FontWeight.Bold),
            ("时间：" + t.RangeText, Palette.Text2, FontWeight.Normal),
            ("状态：" + t.StatusText, t.IsOverdue ? Palette.Red : Palette.Text2, FontWeight.Normal),
            ($"优先级：{t.PriorityLabel}" + (string.IsNullOrWhiteSpace(t.Project) ? "" : $"　项目：{t.Project}"),
                Palette.Text2, FontWeight.Normal),
        };
        if (t.Subtasks.Count > 0)
            lines.Add(($"子任务：{t.Subtasks.Count(s => s.IsDone)}/{t.Subtasks.Count} 完成", Palette.Text2, FontWeight.Normal));
        if (!string.IsNullOrWhiteSpace(t.Notes))
            lines.Add(("备注：" + (t.Notes.Length > 60 ? t.Notes[..60] + "…" : t.Notes), Palette.Text3, FontWeight.Normal));

        const double padX = 10, padY = 8;
        var spacing = Palette.F(3);
        var contentW = 0.0;
        foreach (var line in lines)
            contentW = Math.Max(contentW, TipLayout(line.Text, line.Color, line.Weight, double.PositiveInfinity, TextWrapping.NoWrap).Width);
        contentW = Math.Clamp(contentW, Palette.F(120), Palette.F(280));
        contentW = Math.Min(contentW, Math.Max(40, w - padX * 2 - 8));

        var layouts = new List<TextLayout>();
        var contentH = 0.0;
        foreach (var line in lines)
        {
            var lay = TipLayout(line.Text, line.Color, line.Weight, contentW, TextWrapping.Wrap);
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
        Ui.DrawSoftShadow(ctx, box, 8);
        ctx.DrawRectangle(Palette.B(Palette.Card), null, box, 8, 8);

        var ty = box.Y + padY;
        foreach (var lay in layouts)
        {
            lay.Draw(ctx, new Point(box.X + padX, ty));
            ty += lay.Height + spacing;
        }
    }

    private static TextLayout TipLayout(string text, Color color, FontWeight weight, double maxWidth, TextWrapping wrap)
        => new(text, new Typeface(Ui.Font, FontStyle.Normal, weight), Palette.F(12), Palette.B(color),
            TextAlignment.Left, wrap, TextTrimming.None, null, FlowDirection.LeftToRight, maxWidth);

    private static DateTime? BarStart(Models.TaskItem t)
        => t.StartAt?.Date ?? t.DueAt?.Date ?? t.SoftDue?.Date;

    private static DateTime? BarEnd(Models.TaskItem t)
        => t.DueAt?.Date ?? t.SoftDue?.Date ?? t.StartAt?.Date;
    private static FormattedText Ft(string text, Color color, double size, FontWeight? weight = null)
    {
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(Ui.Font, FontStyle.Normal, weight ?? FontWeight.Normal), size, Palette.B(color));
    }
}

/// <summary>每日完成柱状图，自适应宽高。</summary>
public class BarChart : Control
{
    private readonly MainViewModel _vm;

    public BarChart(MainViewModel vm)
    {
        _vm = vm;
        MinHeight = 150;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 20 || h <= 40)
            return;

        const int DayCount = 7;
        var list = Enumerable.Range(0, DayCount).Select(i => DateTime.Today.AddDays(-DayCount + 1 + i)).ToList();
        var counts = list.Select(d => _vm.CountDoneOn(d)).ToList();
        var max = Math.Max(1, counts.Max());
        if (counts.All(x => x == 0))
        {
            var hint = new FormattedText("最近 7 天还没有完成记录", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Font), Palette.F(11), Palette.B(Palette.Text3));
            ctx.DrawText(hint, new Point((w - hint.Width) / 2, 30));
        }

        var gap = 8.0;
        var barW = (w - gap * (DayCount + 1)) / DayCount;
        var baseY = h - 22;
        var maxH = Math.Max(20, baseY - 24);

        ctx.DrawLine(new Pen(Palette.B(Palette.Line), 1), new Point(0, baseY), new Point(w, baseY));

        for (int i = 0; i < DayCount; i++)
        {
            var x = gap + i * (barW + gap);
            var bh = counts[i] / (double)max * maxH;
            if (bh > 0)
            {
                ctx.FillRectangle(Palette.B(Palette.Accent), new Rect(x, baseY - bh, barW, bh), 4);
                var cf = new FormattedText(counts[i].ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(Ui.Font), Palette.F(10), Palette.B(Palette.Text2));
                ctx.DrawText(cf, new Point(x + (barW - cf.Width) / 2, baseY - bh - cf.Height - 2));
            }
            var df = new FormattedText(list[i].ToString("M/d"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Font), Palette.F(9.5), Palette.B(Palette.Text3));
            ctx.DrawText(df, new Point(x + (barW - df.Width) / 2, baseY + 4));
        }
    }

    private static FormattedText Ft(string text, Color color, double size, FontWeight? weight = null)
    {
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(Ui.Font, FontStyle.Normal, weight ?? FontWeight.Normal), size, Palette.B(color));
    }
}
