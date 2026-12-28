using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views.Pages;

/// <summary>
/// 甘特图画布：按 macOS 版 <c>GanttChartView</c> 规格自绘。
///
/// 整窗宽正好显示 <see cref="GanttPage.SpanDays"/> 天，所以「滚动」表现为拖动平移时间窗
/// （按整天对齐），不用 ScrollViewer —— 竖向布局才能随窗口自适应，也不和纵向滚动打架。
///
/// 一个任务一条横条：起点 = StartAt（缺省 = DueAt 前一天），终点 = DueAt；
/// 没有截止时间的任务只画一个小方点。按分类分组，组间留间距。
///
/// 轴上标注的约定：**标注对应网格线**（即某一天 0 点那条线），不是两条网格线中间。
/// 所以标注文字左对齐在网格线上；「今天」的红色标记也在网格线上，
/// 但它的文字放在图顶端，避免和轴上的日期标注重叠。
///
/// 悬停提示直接在控件内自绘（与月历同款），不用原生 ToolTip 弹层。
/// </summary>
public sealed class GanttCanvas : Control
{
    private static readonly string[] CategoryOrder = { "工作", "学习", "生活", "个人" };

    private readonly WorkbenchContext _ctx;
    private readonly Action _onChanged;

    private Metrics _m;
    private bool _hasMetrics;
    private double _labelH;
    private readonly List<BarBox> _bars = new();
    private readonly List<GroupTag> _groups = new();

    // 拖动平移
    private bool _pressed;
    private bool _dragging;
    private Point _press;
    private double _dragBase;
    private double _dragDayW;

    // 悬停气泡
    private BarBox? _hover;
    private BarBox? _tipBar;
    private Point _pointer;
    private bool _tipShown;
    private DispatcherTimer? _tipTimer;

    /// <summary>时间窗被拖动/滚轮平移后触发（顶栏的范围文字据此刷新，不必重建整页）。</summary>
    public event Action? OffsetChanged;

    private sealed class BarBox
    {
        public TaskItem Task = null!;
        public string Title = "";
        public string Category = "";
        public double X;
        public double Y;
        public double Width;
        public double Height;
        /// <summary>可点击宽度：圆点要把右侧的标题算进去（macOS 版 contentShape 覆盖整个 HStack）。</summary>
        public double HitWidth;
        public bool IsPoint;
        public bool ShowsLabel;
        public bool Done;
    }

    private sealed record GroupTag(string Name, int Count, double Y);

    private readonly record struct Metrics(
        double Width, double Height, double PadL, double PadR, double AxisY, double DayW, DateTime Base, int Days);

    public GanttCanvas(WorkbenchContext ctx)
    {
        _ctx = ctx;
        ClipToBounds = true;
        Focusable = false;
        Cursor = new Cursor(StandardCursorType.Arrow);

        _onChanged = () => InvalidateVisual();
        _ctx.Vm.Changed += _onChanged;

        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => CancelDrag();
        PointerExited += (_, _) => SetHover(null);
        PointerWheelChanged += OnWheel;
        DetachedFromVisualTree += (_, _) =>
        {
            _ctx.Vm.Changed -= _onChanged;
            _tipTimer?.Stop();
        };
    }

    private static double F(double v) => Palette.F(v);

    // ── 度量 ────────────────────────────────────────────────────────────

    private Metrics ComputeMetrics(double w, double h)
    {
        var padL = F(6);
        var padR = F(10);
        var axisH = F(30);
        var axisY = Math.Max(F(40), h - axisH);
        var days = GanttPage.SpanDays(_ctx.GanttSpan);
        var dayW = Math.Max(F(2), (w - padL - padR) / days);
        var baseDate = DateTime.Today.AddDays(Math.Round(_ctx.GanttOffsetDays));
        return new Metrics(w, h, padL, padR, axisY, dayW, baseDate, days);
    }

    private static int DayOffset(DateTime d, DateTime baseDate) => (d.Date - baseDate).Days;

    private static double XOf(int offset, Metrics m) => m.PadL + offset * m.DayW;

    private static int Rank(string category)
    {
        var i = Array.IndexOf(CategoryOrder, category);
        return i < 0 ? CategoryOrder.Length : i;
    }

    private static bool IsWeekend(int offset, DateTime baseDate)
    {
        var wd = baseDate.AddDays(offset).DayOfWeek;
        return wd == DayOfWeek.Sunday || wd == DayOfWeek.Saturday;
    }

    // ── 布局 ────────────────────────────────────────────────────────────

    private void BuildLayout(Metrics m)
    {
        _bars.Clear();
        _groups.Clear();

        var entries = new List<(TaskItem Task, int From, int To, bool IsPoint)>();
        foreach (var t in _ctx.Vm.Tasks)
        {
            if (t.HasDeadline)
            {
                if (t.DueAt is not { } due)
                    continue;
                var startRaw = t.StartAt ?? due.AddDays(-1);
                var i0 = DayOffset(startRaw, m.Base);
                var i1 = Math.Max(i0, DayOffset(due, m.Base));
                if (i1 < 0 || i0 > m.Days - 1)
                    continue;
                entries.Add((t, i0, i1, false));
            }
            else
            {
                // 没有截止时间：只在开始那天画一个小方点
                if ((t.StartAt ?? t.DueAt) is not { } anyDay)
                    continue;
                var i = DayOffset(anyDay, m.Base);
                if (i < 0 || i > m.Days - 1)
                    continue;
                entries.Add((t, i, i, true));
            }
        }
        if (entries.Count == 0)
            return;

        var grouped = entries.GroupBy(e => e.Task.Category)
            .OrderBy(g => Rank(g.Key))
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();

        var labelH = F(14);
        var gapAfterGroup = F(7);
        // 顶部留出一条给「今天」的小胶囊，别让它压到分组标题或任务条上。
        var topInset = F(18);
        var available = m.AxisY - topInset - F(4) - grouped.Count * (labelH + gapAfterGroup);
        var rowH = Math.Max(F(14), Math.Min(F(30), available / Math.Max(1, entries.Count)));
        _labelH = labelH;

        var y = topInset;
        var stop = false;
        foreach (var g in grouped)
        {
            if (y + labelH > m.AxisY - F(6))
                break;
            var sorted = g.OrderBy(e => e.From).ThenBy(e => e.Task.Title, StringComparer.Ordinal).ToList();
            _groups.Add(new GroupTag(g.Key, sorted.Count, y));
            y += labelH;

            foreach (var e in sorted)
            {
                if (y + rowH > m.AxisY - F(2))
                {
                    stop = true;
                    break;
                }

                if (e.IsPoint)
                {
                    var side = Math.Min(rowH - F(2), F(13));
                    _bars.Add(new BarBox
                    {
                        Task = e.Task,
                        Title = e.Task.Title,
                        Category = e.Task.Category,
                        X = Math.Max(XOf(e.From, m) + F(2), m.PadL),
                        Y = y + (rowH - side) / 2,
                        Width = side,
                        Height = side,
                        HitWidth = side + F(5) + Lay(e.Task.Title, Palette.Text2, 10).Width,
                        IsPoint = true,
                        ShowsLabel = true,
                        Done = e.Task.IsDone,
                    });
                }
                else
                {
                    var sx = Math.Max(XOf(e.From, m) + F(1), m.PadL);
                    var ex = Math.Min(XOf(e.To + 1, m) - F(2), m.Width - m.PadR);
                    var width = Math.Max(F(6), ex - sx);
                    // 10.5pt 中文约 11pt 宽，放不下就不画字（截断成「评…」比不画更难看）
                    var fits = width >= e.Task.Title.Length * F(10.5) + F(14);
                    _bars.Add(new BarBox
                    {
                        Task = e.Task,
                        Title = e.Task.Title,
                        Category = e.Task.Category,
                        X = sx,
                        Y = y + F(2),
                        Width = width,
                        Height = Math.Max(F(10), rowH - F(4)),
                        HitWidth = width,
                        IsPoint = false,
                        ShowsLabel = fits,
                        Done = e.Task.IsDone,
                    });
                }
                y += rowH;
            }
            if (stop)
                break;
            y += gapAfterGroup;
        }
    }

    private BarBox? HitBar(Point p)
    {
        if (!_hasMetrics)
            return null;
        foreach (var b in _bars)
        {
            if (p.X >= b.X && p.X <= b.X + b.HitWidth && p.Y >= b.Y && p.Y <= b.Y + b.Height)
                return b;
        }
        return null;
    }

    // ── 绘制 ────────────────────────────────────────────────────────────

    private static TextLayout Lay(string text, Color color, double size, FontWeight weight = FontWeight.Normal)
        => new(text, new Typeface(Ui.Font, FontStyle.Normal, weight), F(size), Palette.B(color),
            TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, null, FlowDirection.LeftToRight,
            double.PositiveInfinity);

    private static void DrawCentered(DrawingContext ctx, TextLayout lay, Rect box)
        => lay.Draw(ctx, new Point(box.X + (box.Width - lay.Width) / 2, box.Y + (box.Height - lay.Height) / 2));

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 20 || h < F(40))
            return;

        _m = ComputeMetrics(w, h);
        _hasMetrics = true;
        BuildLayout(_m);

        var radius = F(10);
        ctx.DrawRectangle(Palette.B(Palette.Bg), null, new Rect(0, 0, w, h), radius, radius);

        using (ctx.PushClip(new Rect(0, 0, w, h)))
        {
            DrawGrid(ctx, _m);
            DrawToday(ctx, _m);
            DrawGroups(ctx, _m);
            DrawBars(ctx, _m);
            DrawAxis(ctx, _m);

            if (_bars.Count == 0)
            {
                var hint = Lay("这段时间没有安排任务；左右拖动可平移时间轴。", Palette.Text3, 11);
                DrawCentered(ctx, hint, new Rect(0, 0, w, _m.AxisY));
            }

            DrawTip(ctx, w, h);
        }
    }

    private static void DrawGrid(DrawingContext ctx, Metrics m)
    {
        for (var i = 0; i <= m.Days; i++)
        {
            var weekend = IsWeekend(i, m.Base);
            var brush = weekend ? Palette.BA(Palette.Text3, 0.16) : Palette.BA(Palette.Line, 0.8);
            ctx.FillRectangle(brush, new Rect(XOf(i, m), 0, 1, m.AxisY));
        }
        ctx.FillRectangle(Palette.B(Palette.Line), new Rect(0, m.AxisY, m.Width, 1));
    }

    /// <summary>「今天」：红色虚线 + 顶端的小胶囊。文字放在图顶端，避免和轴上的日期标注重叠。</summary>
    private static void DrawToday(DrawingContext ctx, Metrics m)
    {
        var idx = DayOffset(DateTime.Today, m.Base);
        if (idx < 0 || idx > m.Days - 1)
            return;
        var x = XOf(idx, m);
        ctx.DrawLine(new Pen(Palette.B(Palette.Red), F(1.4), new DashStyle(new double[] { 5, 4 }, 0)),
            new Point(x, 0), new Point(x, m.AxisY));

        var capsule = new Rect(Math.Max(x - F(17), F(2)), F(2), F(34), F(15));
        ctx.DrawRectangle(Palette.B(Palette.Red), null, capsule, capsule.Height / 2, capsule.Height / 2);
        DrawCentered(ctx, Lay("今天", Colors.White, 10, FontWeight.SemiBold), capsule);
    }

    private void DrawGroups(DrawingContext ctx, Metrics m)
    {
        var dot = F(6);
        var x = F(8);
        foreach (var g in _groups)
        {
            var cy = g.Y + _labelH / 2;
            ctx.DrawEllipse(Palette.B(Palette.CategoryColor(g.Name)), null, new Point(x + dot / 2, cy), dot / 2, dot / 2);
            var lay = Lay($"{g.Name} · {g.Count}", Palette.Text3, 9.5, FontWeight.SemiBold);
            lay.Draw(ctx, new Point(x + dot + F(5), cy - lay.Height / 2));
        }
    }

    private void DrawBars(DrawingContext ctx, Metrics m)
    {
        foreach (var b in _bars)
        {
            var rect = new Rect(b.X, b.Y, b.Width, b.Height);
            var color = Palette.CategoryColor(b.Category);
            var brush = Palette.BA(color, b.Done ? 0.4 : 1.0);

            if (b.IsPoint)
            {
                ctx.DrawRectangle(brush, null, rect, F(3), F(3));
                // 方点右侧的标题只用正文色，避免彩色底上的白字溢出到网格上
                var lay = Lay(b.Title, Palette.Text2, 10);
                lay.Draw(ctx, new Point(b.X + b.Width + F(5), b.Y + (b.Height - lay.Height) / 2));
                continue;
            }

            ctx.DrawRectangle(brush, null, rect, F(4), F(4));
            if (!b.ShowsLabel)
                continue;
            var title = Lay(b.Title, Colors.White, 10, FontWeight.Medium);
            using (ctx.PushClip(rect))
                title.Draw(ctx, new Point(b.X + F(6), b.Y + (b.Height - title.Height) / 2));
        }
    }

    /// <summary>轴上的日期标注：**左对齐在网格线上**（网格线 = 某一天 0 点）。</summary>
    private static void DrawAxis(DrawingContext ctx, Metrics m)
    {
        var step = Math.Max(1, (int)Math.Ceiling(F(52) / m.DayW));
        var tIdx = DayOffset(DateTime.Today, m.Base);
        for (var i = 0; i < m.Days; i += step)
        {
            var d = m.Base.AddDays(i);
            var text = d.Day == 1 ? $"{d.Month} 月" : $"{d.Month}/{d.Day}";
            var color = i == tIdx ? Palette.Red : (d.Day == 1 ? Palette.Text2 : Palette.Text3);
            var lay = Lay(text, color, 10);
            lay.Draw(ctx, new Point(XOf(i, m), m.AxisY + F(8)));
        }
    }

    // ── 悬停气泡 ────────────────────────────────────────────────────────

    private void SetHover(BarBox? bar)
    {
        _hover = bar;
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
                if (_tipBar == null || _hover == null)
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

    private void DrawTip(DrawingContext ctx, double w, double h)
    {
        if (!_tipShown || _tipBar is not { } b)
            return;
        if (w < 60 || h < 60)
            return;

        const double padX = 10, padY = 8;
        var lines = TaskTip.Text(b.Task).Split('\n');
        var lays = lines.Select(line => Lay(line, Palette.Text, 11)).ToList();
        var lineGap = F(2);
        var bw = lays.Max(l => l.Width) + padX * 2;
        var bh = lays.Sum(l => l.Height) + lineGap * Math.Max(0, lays.Count - 1) + padY * 2;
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
        foreach (var lay in lays)
        {
            lay.Draw(ctx, new Point(box.X + padX, ty));
            ty += lay.Height + lineGap;
        }
    }

    // ── 交互 ────────────────────────────────────────────────────────────

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _pressed = true;
        _dragging = false;
        _press = e.GetPosition(this);
        _dragBase = _ctx.GanttOffsetDays;
        _dragDayW = _hasMetrics && _m.DayW > 0 ? _m.DayW : Math.Max(4, Bounds.Width / 14.0);
        HideTip();
        e.Pointer.Capture(this);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        _pointer = p;

        if (_pressed)
        {
            var dx = p.X - _press.X;
            var dy = p.Y - _press.Y;
            // 没怎么动就不算拖动：这样点任务条才不会被当成拖动时间窗
            if (!_dragging && Math.Abs(dx) < 4 && Math.Abs(dy) < 4)
                return;
            _dragging = true;
            // 向左拖 = 看更早（与 macOS 端手感一致）
            var steps = Math.Round(-dx / Math.Max(F(4), _dragDayW));
            var next = _dragBase + steps;
            if (Math.Abs(next - _ctx.GanttOffsetDays) > 0.001)
            {
                _ctx.GanttOffsetDays = next;
                OffsetChanged?.Invoke();
                InvalidateVisual();
            }
            return;
        }

        var hit = HitBar(p);
        if (!ReferenceEquals(hit, _hover))
            SetHover(hit);
        else if (_tipShown)
            InvalidateVisual(); // 气泡跟随指针
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_pressed)
            return;
        var wasDrag = _dragging;
        CancelDrag();
        e.Pointer.Capture(null);

        if (wasDrag)
            return;
        // 点任务条打开编辑器
        if (HitBar(e.GetPosition(this)) is { } hit)
        {
            e.Handled = true;
            Ui.MarkTap(this);
            _ctx.Edit(hit.Task);
        }
    }

    private void CancelDrag()
    {
        _pressed = false;
        _dragging = false;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        _ctx.GanttOffsetDays += e.Delta.Y > 0 ? -3 : 3;
        e.Handled = true;
        OffsetChanged?.Invoke();
        InvalidateVisual();
    }
}
