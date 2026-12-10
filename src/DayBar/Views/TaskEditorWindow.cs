using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views;

public class TaskEditorWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly TaskItem? _task;
    private readonly TextBox _title;
    private readonly TextBox _notes;
    private readonly ComboBox _category;
    private readonly ComboBox _priority;
    private readonly RadioButton _rbDeadline;
    private readonly RadioButton _rbNoDeadline;
    private readonly TextBox _startDate;
    private readonly TextBox _startTime;
    private readonly TextBox _dueDate;
    private readonly TextBox _dueTime;
    private readonly CheckBox _softOn;
    private readonly TextBox _softDate;
    private readonly TextBlock _dateHint;
    private readonly TextBox _project;
    private readonly StackPanel _subList;
    private readonly TextBox _subInput;
    private readonly List<Subtask> _subs = new();
    private readonly Border _subBox;
    private bool _saved;

    public TaskEditorWindow(MainViewModel vm, TaskItem? task, DateTime? defaultDate)
    {
        _vm = vm;
        _task = task;
        Title = task == null ? "新建任务" : "编辑任务";
        Width = 576;
        // 高度贴合内容：内容少就不留空白，太多才在屏幕可用高度内滚动
        var scr = Screens.Primary;
        var usable = scr == null ? 720 : scr.WorkingArea.Height / scr.Scaling;
        SizeToContent = Avalonia.Controls.SizeToContent.Height;
        MaxHeight = Math.Min(788, usable - 56);
        MinWidth = 480;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        ShowInTaskbar = false;
        Background = Palette.B(Palette.Bg);
        Icon = Logo.Icon;
        FontFamily = Ui.Font;

        // 新建：起始日期 = 双击的那一天（没指定就是今天）09:00；结束留空 = 无截止，可自行改
        var defDate = defaultDate ?? DateTime.Today;
        var startDefault = defDate.Date.AddHours(9);
        // 若默认的 09:00 已经过去（比如下午新建任务），推迟到「现在往后取整到 15 分钟」，避免一保存就是逾期
        if (defaultDate == null && defDate.Date == DateTime.Today && startDefault < DateTime.Now)
        {
            var now = DateTime.Now;
            startDefault = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute / 15 * 15, 0);
            if (startDefault < now)
                startDefault = startDefault.AddMinutes(15);
        }

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(20, 16, 20, 16),
        };

        // ── 标题区 ──
        var head = new StackPanel { Spacing = 4 };
        head.Children.Add(Ui.Txt(task == null ? "新建任务" : "编辑任务", 18, Palette.Text, FontWeight.Bold));
        head.Children.Add(Ui.Txt("任务会进入日历，并在常驻条上实时显示。", 11, Palette.Text3));
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        // ── 表单 ──
        var form = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 10, 4) };

        _title = new TextBox { Watermark = "任务标题（必填）", FontSize = Palette.F(14), FontFamily = Ui.Font };
        form.Children.Add(Field("标题", _title));

        _notes = new TextBox
        {
            Watermark = "备注（可选）",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = Palette.F(46),
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
        };
        form.Children.Add(Field("备注", _notes));

        _category = Combo(new ComboBox { SelectedIndex = 0, FontSize = Palette.F(12), FontFamily = Ui.Font },
            Palette.Categories.Select(c => new ComboOpt(c, Palette.CategoryColor(c), true)).ToArray());
        _priority = Combo(new ComboBox { SelectedIndex = 1, FontSize = Palette.F(12), FontFamily = Ui.Font },
            new[]
            {
                new ComboOpt(Palette.PriorityLabel(0), Palette.PriorityColor(0), false),
                new ComboOpt(Palette.PriorityLabel(1), Palette.PriorityColor(1), false),
                new ComboOpt(Palette.PriorityLabel(2), Palette.PriorityColor(2), false),
            }, colorText: true);
        _project = new TextBox { Watermark = "项目标签（可选）", FontSize = Palette.F(12), FontFamily = Ui.Font, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var two = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*,10,*") };
        var fc = Field("分类", _category);
        var p2 = Field("优先级", _priority);
        var pj = Field("项目", _project);
        Grid.SetColumn(fc, 0);
        Grid.SetColumn(p2, 2);
        Grid.SetColumn(pj, 4);
        two.Children.Add(fc);
        two.Children.Add(p2);
        two.Children.Add(pj);
        form.Children.Add(two);

        // ── 时间 ──
        _rbDeadline = new RadioButton { Content = Ui.Txt("设定结束时间", 12), GroupName = "due", IsChecked = true };
        _rbNoDeadline = new RadioButton { Content = Ui.Txt("最近完成即可（无期限）", 12), GroupName = "due" };
        var rbRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        rbRow.Children.Add(_rbDeadline);
        rbRow.Children.Add(_rbNoDeadline);
        form.Children.Add(rbRow);

        _dueDate = new TextBox
        {
            Text = "",
            Watermark = "选择日期",
            Width = Palette.F(108),
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        _dueTime = new TextBox
        {
            Text = "",
            Watermark = "18:00",
            Width = Palette.F(70),
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        _startDate = new TextBox
        {
            Text = startDefault.ToString("yyyy-MM-dd"),
            Watermark = "yyyy-MM-dd",
            Width = Palette.F(108),
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        _startTime = new TextBox
        {
            Text = startDefault.ToString("HH:mm"),
            Watermark = "09:00",
            Width = Palette.F(70),
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        var st = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,6,Auto") };
        var s1 = DateField("起始日期", _startDate, _startTime);
        Grid.SetColumn(s1, 0);
        var s2 = Field("时间", _startTime);
        Grid.SetColumn(s2, 2);
        st.Children.Add(s1);
        st.Children.Add(s2);
        form.Children.Add(st);

        var dtRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,6,Auto,10,Auto,Auto") };
        var c1 = DateField("结束日期", _dueDate, _dueTime, "18:00");
        Grid.SetColumn(c1, 0);
        var c2 = Field("时间", _dueTime);
        Grid.SetColumn(c2, 2);
        dtRow.Children.Add(c1);
        dtRow.Children.Add(c2);
        // 一天/一周 = 起始日期 +1 / +7 天
        var oneDay = Ui.Btn("一天", () =>
        {
            var b = TryDate(_startDate.Text, out var sd0) ? sd0 : DateTime.Today;
            _dueDate.Text = b.AddDays(1).ToString("yyyy-MM-dd");
        }, false, 11);
        var oneWeek = Ui.Btn("一周", () =>
        {
            var b = TryDate(_startDate.Text, out var sd0) ? sd0 : DateTime.Today;
            _dueDate.Text = b.AddDays(7).ToString("yyyy-MM-dd");
        }, false, 11);
        var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom };
        quick.Children.Add(oneDay);
        quick.Children.Add(oneWeek);
        Grid.SetColumn(quick, 4);
        dtRow.Children.Add(quick);
        form.Children.Add(dtRow);
        _dateHint = Ui.Txt("", 10.5, Palette.Red);
        form.Children.Add(_dateHint);

        _softOn = new CheckBox { Content = Ui.Txt("设软期限（本周内，仅轻提示）", 11.5), IsChecked = false };
        _softDate = new TextBox
        {
            Text = DateTime.Today.AddDays(3).ToString("yyyy-MM-dd"),
            Watermark = "选择日期",
            IsEnabled = false,
            Width = Palette.F(108),
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        _softOn.IsCheckedChanged += (_, _) => _softDate.IsEnabled = _softOn.IsChecked == true;
        var softRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto") };
        _softOn.VerticalAlignment = VerticalAlignment.Center;
        softRow.Children.Add(_softOn);
        var softField = DateField("", _softDate, null);
        softField.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(softField, 1);
        softRow.Children.Add(softField);
        form.Children.Add(softRow);

        // ── 结束时间的启用状态 ──
        void ToggleDue()
        {
            var on = _rbDeadline.IsChecked == true;
            _dueDate.Opacity = on ? 1 : 0.45;
            _dueTime.Opacity = on ? 1 : 0.45;
            _dueDate.IsEnabled = on;
            _dueTime.IsEnabled = on;
        }
        _rbDeadline.IsCheckedChanged += (_, _) => ToggleDue();
        _rbNoDeadline.IsCheckedChanged += (_, _) => ToggleDue();
        ToggleDue();

        // ── 子任务 ──
        var subHead = Ui.Txt("子任务", 12, Palette.Text2);
        form.Children.Add(subHead);
        _subList = new StackPanel { Spacing = 4 };
        _subBox = new Border
        {
            IsVisible = false,
            Child = new ScrollViewer { Content = _subList, MaxHeight = Palette.F(72) },
            Background = Palette.B(Palette.Card),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.B(Palette.Line),
            MinHeight = 44,
        };
        form.Children.Add(_subBox);

        _subInput = new TextBox { Watermark = "输入子任务后回车（或点 + 添加）", FontSize = Palette.F(12), FontFamily = Ui.Font };
        _subInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddSub(); e.Handled = true; } };
        var addSub = Ui.Btn("+ 添加", AddSub, false, 11);
        var subRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        subRow.Children.Add(_subInput);
        Grid.SetColumn(addSub, 2);
        subRow.Children.Add(addSub);
        form.Children.Add(subRow);

        var scroll = new ScrollViewer
        {
            Content = form,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 4, 0),
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        // ── 底部按钮 ──
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(0, 12, 0, 0) };
        if (task != null)
        {
            var del = new Button
            {
                Content = Ui.Txt("删除", 12, Palette.Red),
                Background = Palette.B(Palette.Card),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 6),
                BorderThickness = new Thickness(1),
                BorderBrush = Palette.B(Palette.Line),
            };
            del.Click += async (_, _) =>
            {
                if (_task is not { } existing)
                    return;
                try
                {
                    _vm.Remove(existing);
                    Close(true);
                }
                catch (Exception ex)
                {
                    Log.Err("TaskEditor.Delete", ex);
                    await Ui.ShowError(this, "删除任务", ex);
                }
            };
            Grid.SetColumn(del, 0);
            foot.Children.Add(del);
        }
        var cancel = Ui.Btn("取消", () => Close(false), false, 12);
        Grid.SetColumn(cancel, 2);
        cancel.Margin = new Thickness(0, 0, 8, 0);
        foot.Children.Add(cancel);
        var ok = Ui.Btn(task == null ? "创建任务" : "保存修改", Save, true, 12);
        Grid.SetColumn(ok, 3);
        foot.Children.Add(ok);
        Grid.SetRow(foot, 2);
        root.Children.Add(foot);

        Content = root;

        if (task != null)
            Fill(task);
        foreach (var s in _subs)
            _subList.Children.Add(SubRow(s));
        _subBox.IsVisible = _subs.Count > 0;
        Opened += (_, _) =>
        {
            _title.Focus();
            if (Environment.GetEnvironmentVariable("DAYBAR_DEBUG") == "1")
            {
                var p = _subInput.TranslatePoint(new Point(0, 0), this);
                Log.Err("EditorGeom", new Exception(
                    $"win={Position} client={ClientSize} subIn={_subInput.Bounds} atWin={p}"));
            }
        };
    }

    private static Control Field(string label, Control c)
    {
        var sp = new StackPanel { Spacing = 4 };
        if (!string.IsNullOrEmpty(label))
            sp.Children.Add(Ui.Txt(label, 11, Palette.Text3));
        sp.Children.Add(c);
        return sp;
    }

    /// <summary>下拉项：文字 + 可选的颜色小方块（分类用），优先级则直接给文字上色。</summary>
    private sealed record ComboOpt(string Text, Color Color, bool Swatch);

    private static ComboBox Combo(ComboBox box, ComboOpt[] items, bool colorText = false)
    {
        box.ItemsSource = items;
        box.ItemTemplate = new FuncDataTemplate<ComboOpt>((opt, _) =>
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (opt.Swatch)
            {
                row.Children.Add(new Border
                {
                    Width = Palette.F(9),
                    Height = Palette.F(9),
                    CornerRadius = new CornerRadius(3),
                    Background = new SolidColorBrush(opt.Color),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            row.Children.Add(Ui.Txt(opt.Text, 12, colorText ? opt.Color : Palette.Text));
            return row;
        }, true);
        return box;
    }

    /// <summary>日期输入框：点击即弹出悬浮日历（可同时选时间）；文本框仍可手输 yyyy-MM-dd。</summary>
    private Control DateField(string label, TextBox box, TextBox? timeBox, string? defTime = null)
    {
        var sp = new StackPanel { Spacing = 4 };
        if (!string.IsNullOrEmpty(label))
            sp.Children.Add(Ui.Txt(label, 11, Palette.Text3));
        sp.Children.Add(box);

        var picker = new DatePicker(box, timeBox, defTime);
        sp.Children.Add(picker.Pop);
        // TextBox 会吞掉 PointerPressed，用隧道事件保证点击输入框即弹出悬浮日历
        box.AddHandler(InputElement.PointerReleasedEvent, (_, _) => picker.Open(), RoutingStrategies.Tunnel);
        return sp;
    }

    /// <summary>与月历同一视觉语言的小号悬浮日历：‹ 月份 ›、日格、可选时间。</summary>
    private sealed class DatePicker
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

        public DatePicker(TextBox date, TextBox? time, string? defTime)
        {
            _date = date;
            _time = time;
            if (!string.IsNullOrEmpty(defTime) && TryTime(defTime, out var ts))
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
                        Color = Palette.IsDark ? Color.FromArgb(64, 0, 0, 0) : Color.FromArgb(40, 0, 0, 0),
                    }),
                    Child = body,
                },
            };
            // Pop 创建完成后再订阅，避免构造过程中的 TextChanged 访问未初始化字段。
            date.TextChanged += (_, _) => { if (!_filling) Pop.IsOpen = false; };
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
            if (TryDate(_date.Text, out var d0))
            { _picked = d0.Date; _display = _picked; }
            else
            { _display = DateTime.Today; }
            if (_time != null && TryTime(_time.Text, out var t0))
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
                };
                if (n >= 1 && n <= count)
                {
                    var d = new DateTime(_display.Year, _display.Month, n);
                    var sel = d.Date == _picked.Date;
                    cell.Content = Ui.Txt(n.ToString(), 11, sel ? Colors.White : Palette.Text);
                    if (sel)
                        cell.Background = Palette.B(Palette.Accent);
                    else if (d.Date == DateTime.Today)
                    {
                        cell.BorderBrush = Palette.B(Palette.Accent);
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
            _filling = true;
            _date.Text = when.ToString("yyyy-MM-dd");
            if (_time != null)
                _time.Text = when.ToString("HH:mm");
            _filling = false;
            Pop.IsOpen = false;
        }
    }

    private void Fill(TaskItem t)
    {
        _title.Text = t.Title;
        _notes.Text = t.Notes;
        _category.SelectedIndex = Math.Max(0, Array.IndexOf(Palette.Categories, t.Category));
        _priority.SelectedIndex = t.Priority;
        _rbDeadline.IsChecked = t.HasDeadline;
        _rbNoDeadline.IsChecked = !t.HasDeadline;
        if (t.HasDeadline && t.DueAt.HasValue)
        {
            _dueDate.Text = t.DueAt.Value.ToString("yyyy-MM-dd");
            _dueTime.Text = t.DueAt.Value.ToString("HH:mm");
        }
        if (t.StartAt.HasValue)
        {
            _startDate.Text = t.StartAt.Value.ToString("yyyy-MM-dd");
            _startTime.Text = t.StartAt.Value.ToString("HH:mm");
        }
        else if (t.HasDeadline && t.DueAt.HasValue)
        {
            _startDate.Text = t.DueAt.Value.ToString("yyyy-MM-dd");
            _startTime.Text = "09:00";
        }
        if (!t.HasDeadline && t.SoftDue.HasValue)
        {
            _softOn.IsChecked = true;
            _softDate.Text = t.SoftDue.Value.ToString("yyyy-MM-dd");
        }
        _project.Text = t.Project;
        _subs.Clear();
        _subs.AddRange(t.Subtasks.Select(s => new Subtask { Id = s.Id, Title = s.Title, IsDone = s.IsDone }));
    }

    private Control SubRow(Subtask s)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var cb = new CheckBox { IsChecked = s.IsDone, VerticalAlignment = VerticalAlignment.Center };
        cb.IsCheckedChanged += (_, _) => s.IsDone = cb.IsChecked == true;
        g.Children.Add(cb);

        var tb = new TextBox { Text = s.Title, FontSize = Palette.F(11.5), FontFamily = Ui.Font, Margin = new Thickness(4, 0, 0, 0) };
        tb.TextChanged += (_, _) => s.Title = tb.Text ?? "";
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);

        var del = new Button { Content = Ui.Txt("×", 12, Palette.Text3), Background = Brushes.Transparent, Padding = new Thickness(6, 0), CornerRadius = new CornerRadius(4) };
        del.Click += (_, _) =>
        {
            _subs.Remove(s);
            _subList.Children.Remove(g);
            _subBox.IsVisible = _subs.Count > 0;
        };
        Grid.SetColumn(del, 2);
        g.Children.Add(del);
        return g;
    }

    private void AddSub()
    {
        var text = _subInput.Text?.Trim();
        if (string.IsNullOrEmpty(text))
            return;
        var s = new Subtask { Title = text };
        _subs.Add(s);
        _subList.Children.Add(SubRow(s));
        _subInput.Text = "";
        _subBox.IsVisible = true;
    }

    private void Save()
    {
        var title = _title.Text?.Trim();
        if (string.IsNullOrEmpty(title))
        {
            _title.Focus();
            _dateHint.Text = "任务标题不能为空。";
            return;
        }

        // 所有输入只写入草稿；数据库提交成功后 MainViewModel 才替换共享对象。
        var t = _task?.Clone() ?? new TaskItem();
        t.Title = title;
        t.Notes = _notes.Text ?? "";
        t.Category = Palette.Categories[Math.Max(0, _category.SelectedIndex)];
        t.Priority = Math.Max(0, _priority.SelectedIndex);
        t.Project = string.IsNullOrWhiteSpace(_project.Text) ? null : _project.Text.Trim();
        t.HasDeadline = _rbDeadline.IsChecked == true;

        if (!TryDate(_startDate.Text, out var sd))
        {
            if (!string.IsNullOrWhiteSpace(_startDate.Text))
            {
                _dateHint.Text = "起始日期格式不对，应写成 2026-12-08。";
                _startDate.Focus();
                return;
            }
            sd = DateTime.Today;
        }
        TimeSpan stm;
        if (string.IsNullOrWhiteSpace(_startTime.Text))
            stm = new TimeSpan(9, 0, 0);
        else if (!TryTime(_startTime.Text, out stm))
        {
            _dateHint.Text = "起始时间格式不对，应写成 09:00（00:00–23:59）。";
            _startTime.Focus();
            return;
        }
        t.StartAt = sd.Date.Add(stm);

        if (t.HasDeadline && string.IsNullOrWhiteSpace(_dueDate.Text) && string.IsNullOrWhiteSpace(_dueTime.Text))
        {
            t.HasDeadline = false;
            t.DueAt = null;
            t.SoftDue = null;
        }
        else if (t.HasDeadline)
        {
            TimeSpan dtm;
            if (string.IsNullOrWhiteSpace(_dueTime.Text))
                dtm = new TimeSpan(18, 0, 0);
            else if (!TryTime(_dueTime.Text, out dtm))
            {
                _dateHint.Text = "结束时间格式不对，应写成 18:00（00:00–23:59）。";
                _dueTime.Focus();
                return;
            }
            DateTime due;
            if (TryDate(_dueDate.Text, out var dd))
                due = dd.Date.Add(dtm);
            else if (!string.IsNullOrWhiteSpace(_dueDate.Text))
            {
                _dateHint.Text = "结束日期格式不对，应写成 2026-12-15。";
                _dueDate.Focus();
                return;
            }
            else
                due = t.StartAt.Value.Date.Add(dtm);

            if (due < t.StartAt.Value)
            {
                _dateHint.Text = $"结束时间不能早于起始时间（起始 {t.StartAt.Value:M月d日 HH:mm}）。";
                _dueDate.Focus();
                return;
            }
            t.DueAt = due;
            t.SoftDue = null;
        }
        else
        {
            t.DueAt = null;
            if (_softOn.IsChecked == true)
            {
                if (!TryDate(_softDate.Text, out var sd3))
                {
                    _dateHint.Text = "软期限格式不对，应写成 2026-12-08。";
                    _softDate.Focus();
                    return;
                }
                if (sd3.Date < t.StartAt.Value.Date)
                {
                    _dateHint.Text = "软期限不能早于起始日期。";
                    _softDate.Focus();
                    return;
                }
                t.SoftDue = sd3.Date;
            }
            else
                t.SoftDue = null;
        }
        _dateHint.Text = "";

        t.Subtasks.Clear();
        foreach (var s in _subs.Where(x => !string.IsNullOrWhiteSpace(x.Title)))
            t.Subtasks.Add(new Subtask { Id = s.Id, TaskId = t.Id, Title = s.Title.Trim(), IsDone = s.IsDone, DoneAt = s.DoneAt });

        try
        {
            if (_task == null)
                _vm.Add(t);
            else
                _vm.Update(t);
        }
        catch (Exception ex)
        {
            Log.Err("TaskEditor.Save", ex);
            _dateHint.Text = "保存失败，原任务未被修改。请查看日志后重试。";
            return;
        }
        _saved = true;
        Close(true);
    }

    private static bool TryDate(string? text, out DateTime d)
    {
        d = DateTime.Today;
        var s = (text ?? "").Trim().Replace('/', '-').Replace('.', '-');
        return DateTime.TryParseExact(s, new[] { "yyyy-M-d", "yyyy-MM-dd", "M-d" },
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d);
    }

    private static bool TryTime(string? text, out TimeSpan t)
    {
        t = default;
        var s = (text ?? "").Trim().Replace('：', ':');
        if (s.Length == 0)
            return false;
        if (!s.Contains(':') && s.Length <= 2)
            s += ":00";
        return TimeSpan.TryParseExact(s, new[] { "h\\:mm", "hh\\:mm" },
                   System.Globalization.CultureInfo.InvariantCulture, out t)
               && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1);
    }

    public bool Saved => _saved;
}
