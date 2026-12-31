using System;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 编辑器共用的严格解析：日期只接受 yyyy-M-d / yyyy-MM-dd / M-d，时间只接受 h\:mm / hh\:mm 且必须落在一天之内。
/// 文本框允许手输，所以解析口径必须和保存校验完全一致。
/// </summary>
internal static class TaskEditorParse
{
    public static bool TryDate(string? text, out DateTime d)
    {
        d = DateTime.Today;
        var s = (text ?? "").Trim().Replace('/', '-').Replace('.', '-');
        return DateTime.TryParseExact(s, new[] { "yyyy-M-d", "yyyy-MM-dd", "M-d" },
            CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
    }

    public static bool TryTime(string? text, out TimeSpan t)
    {
        t = default;
        var s = (text ?? "").Trim().Replace('：', ':');
        if (s.Length == 0)
            return false;
        if (!s.Contains(':') && s.Length <= 2)
            s += ":00";
        return TimeSpan.TryParseExact(s, new[] { "h\\:mm", "hh\\:mm" },
                   CultureInfo.InvariantCulture, out t)
               && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1);
    }
}

/// <summary>
/// 与月历同一视觉语言的小号悬浮日历：‹ 月份 ›、日格、可选时间。
/// 点一下日期输入框就弹出；文本框仍可手输 yyyy-MM-dd。
/// </summary>
internal sealed class TaskEditorDatePicker
{
    public readonly Popup Pop;
    private readonly TextBox _date;
    private readonly TextBox? _time;
    private readonly Grid _days;
    private readonly TextBlock _month;
    private DateTime _display = DateTime.Today;
    private DateTime _picked = DateTime.Today;
    private int _hour = 9;
    private int _minute;
    private TextBlock? _hourText;
    private TextBlock? _minuteText;
    private bool _filling;
    private string? _appliedTime;
    // 日历内部（选日期 / 点时间箭头）写回输入框时置位：此时 TextChanged 可能异步触发，
    // 单靠同步的 _filling 会在回调时已复位，导致浮层被误收起。仅用户手输才收起浮层。
    private bool _writingDate;
    private bool _writingTime;

    public TaskEditorDatePicker(TextBox date, TextBox? time, string? defTime)
    {
        _date = date;
        _time = time;
        if (!string.IsNullOrEmpty(defTime) && TaskEditorParse.TryTime(defTime, out var ts))
        { _hour = ts.Hours; _minute = ts.Minutes; }

        var prev = NavBtn("‹");
        var next = NavBtn("›");
        _month = Ui.Txt("", 12, Palette.Text, FontWeight.SemiBold);
        _month.HorizontalAlignment = HorizontalAlignment.Center;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(2, 0, 2, 6) };
        head.Children.Add(prev);
        Grid.SetColumn(_month, 1);
        head.Children.Add(_month);
        Grid.SetColumn(next, 2);
        head.Children.Add(next);
        prev.Click += (_, _) => { _display = _display.AddMonths(-1); Repaint(); };
        next.Click += (_, _) => { _display = _display.AddMonths(1); Repaint(); };

        var week = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*"), Margin = new Thickness(0, 0, 0, 3) };
        var names = new[] { "一", "二", "三", "四", "五", "六", "日" };
        for (var i = 0; i < 7; i++)
        {
            var w = Ui.Txt(names[i], 9.5, Palette.Text3);
            w.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(w, i);
            week.Children.Add(w);
        }

        _days = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*"),
            RowDefinitions = new RowDefinitions("24,24,24,24,24,24"),
        };

        var body = new StackPanel { Spacing = 2, Width = Palette.F(210) };
        body.Children.Add(head);
        body.Children.Add(week);
        body.Children.Add(_days);
        if (_time != null)
            body.Children.Add(BuildTimeRow());

        Pop = new Popup
        {
            PlacementTarget = date,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            IsLightDismissEnabled = true,
            Topmost = true,
            Child = new Border
            {
                Background = Palette.B(Palette.Bg),
                BorderBrush = Palette.B(Palette.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 7),
                BoxShadow = new BoxShadows(new BoxShadow
                {
                    OffsetX = 0,
                    OffsetY = 6,
                    Blur = 16,
                    Color = Palette.A(Colors.Black, Palette.IsDark ? 0.25 : 0.16),
                }),
                Child = body,
            },
        };
        // Pop 创建完成后再订阅，避免构造过程中的 TextChanged 访问未初始化字段。
        date.TextChanged += (_, _) => { if (!_filling && !_writingDate) Pop.IsOpen = false; };
        // TextBox 会吞掉 PointerPressed，用隧道事件保证点击输入框即弹出悬浮日历。
        date.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Open(), RoutingStrategies.Tunnel);
        // 时间框与日期框行为完全一致：点它同样弹出同一个悬浮日历（仍锚在日期框下方，
        // 不会因为点了哪个框而跳位置），手输时间时也一样收起浮层。
        if (time != null)
        {
            time.TextChanged += (_, _) =>
            {
                if (_filling || _writingTime)
                    return;
                // 拨时/分由 ApplyTime 写回输入框（TextChanged 会异步触发，此时 _filling 已复位），
                // 不能因此收起浮层；只有用户手输时间才收起。
                if (string.Equals(time.Text, _appliedTime, StringComparison.Ordinal))
                    return;
                Pop.IsOpen = false;
            };
            time.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Open(), RoutingStrategies.Tunnel);
        }
    }

    private Control BuildTimeRow()
    {
        _hourText = Ui.Txt(_hour.ToString("00"), 11.5, Palette.Text);
        _hourText.Width = Palette.F(18);
        _hourText.TextAlignment = TextAlignment.Center;
        _minuteText = Ui.Txt(_minute.ToString("00"), 11.5, Palette.Text);
        _minuteText.Width = Palette.F(18);
        _minuteText.TextAlignment = TextAlignment.Center;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(6, 6, 0, 0) };
        row.Children.Add(Ui.Txt("时间", 10.5, Palette.Text3));
        row.Children.Add(_hourText);
        row.Children.Add(Arrows(() => StepHour(1), () => StepHour(-1)));
        row.Children.Add(Ui.Txt(":", 11.5, Palette.Text3));
        row.Children.Add(_minuteText);
        row.Children.Add(Arrows(() => StepMinute(5), () => StepMinute(-5)));
        return row;
    }

    private void StepHour(int d)
    {
        _hour = (_hour + d + 24) % 24;
        if (_hourText != null)
            _hourText.Text = _hour.ToString("00");
        ApplyTime();
    }

    private void StepMinute(int d)
    {
        var total = _hour * 60 + _minute + d;
        total = (total + 24 * 60) % (24 * 60);
        _hour = total / 60;
        _minute = total % 60;
        if (_hourText != null)
            _hourText.Text = _hour.ToString("00");
        if (_minuteText != null)
            _minuteText.Text = _minute.ToString("00");
        ApplyTime();
    }

    /// <summary>
    /// 把悬浮日历里调好的时/分立刻写回时间输入框。
    /// 以前只有点某一天（Pick）时才落盘，用户只拨时/分就关掉浮层时改动会被丢掉。
    /// </summary>
    private void ApplyTime()
    {
        if (_time == null)
            return;
        var text = $"{_hour:00}:{_minute:00}";
        if (string.Equals(_time.Text, text, StringComparison.Ordinal))
            return;
        _writingTime = true;
        _appliedTime = text;
        _filling = true;
        _time.Text = text;
        _filling = false;
        _writingTime = false;
    }

    private static Control Arrows(Action up, Action down)
    {
        var sp = new StackPanel { Spacing = 1 };
        sp.Children.Add(Arrow("▲", up));
        sp.Children.Add(Arrow("▼", down));
        return sp;
    }

    private static Button NavBtn(string s) => new()
    {
        Content = Ui.Txt(s, 12, Palette.Text2),
        Width = 20,
        Height = 20,
        Padding = new Thickness(0),
        Background = Brushes.Transparent,
        CornerRadius = new CornerRadius(4),
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    private static Button Arrow(string s, Action act)
    {
        var b = new Button
        {
            Content = Ui.Txt(s, 8.5, Palette.Text2),
            Width = 15,
            Height = 12,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(3),
        };
        b.Click += (_, _) => act();
        return b;
    }

    public void Open()
    {
        if (TaskEditorParse.TryDate(_date.Text, out var d0))
        { _picked = d0.Date; _display = _picked; }
        else
        { _display = DateTime.Today; }
        if (_time != null && TaskEditorParse.TryTime(_time.Text, out var t0))
        { _hour = t0.Hours; _minute = t0.Minutes; }
        if (_hourText != null)
            _hourText.Text = _hour.ToString("00");
        if (_minuteText != null)
            _minuteText.Text = _minute.ToString("00");
        Repaint();
        Pop.IsOpen = true;
    }

    private void Repaint()
    {
        _month.Text = $"{_display:yyyy年M月}";
        _days.Children.Clear();
        var first = new DateTime(_display.Year, _display.Month, 1);
        var offset = ((int)first.DayOfWeek + 6) % 7;
        var count = DateTime.DaysInMonth(_display.Year, _display.Month);
        for (var i = 0; i < 42; i++)
        {
            var n = i - offset + 1;
            var cell = new Button
            {
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(5),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Transitions = new Transitions
                {
                    new BrushTransition { Property = TemplatedControl.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
                },
            };
            if (n >= 1 && n <= count)
            {
                var d = new DateTime(_display.Year, _display.Month, n);
                var sel = d.Date == _picked.Date;
                cell.Content = Ui.Txt(n.ToString(), 11, sel ? Palette.OnScheme : Palette.Text);
                if (sel)
                    cell.Background = Palette.B(Palette.Scheme);
                else if (d.Date == DateTime.Today)
                {
                    cell.BorderBrush = Palette.B(Palette.Scheme);
                    cell.BorderThickness = new Thickness(1);
                }
                if (!sel)
                {
                    cell.PointerEntered += (_, _) => cell.Background = Palette.BA(Palette.Text3, 0.14);
                    cell.PointerExited += (_, _) => cell.Background = Brushes.Transparent;
                }
                cell.Click += (_, _) => Pick(d);
            }
            else
                cell.IsHitTestVisible = false;
            Grid.SetColumn(cell, i % 7);
            Grid.SetRow(cell, i / 7);
            _days.Children.Add(cell);
        }
    }

    private void Pick(DateTime d)
    {
        var when = d.Date.AddHours(_hour).AddMinutes(_minute);
        _writingDate = true;
        _writingTime = true;
        _filling = true;
        _date.Text = when.ToString("yyyy-MM-dd");
        if (_time != null)
            _time.Text = when.ToString("HH:mm");
        _filling = false;
        _writingDate = false;
        _writingTime = false;
        _picked = d.Date;
        _display = d.Date;
        Repaint();
    }
}
