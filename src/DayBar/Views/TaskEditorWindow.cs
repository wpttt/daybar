using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 任务编辑窗 —— 版式与 macOS 版 TaskEditorView 一致：
/// header / 1px 分隔线 / 滚动表单 / 1px 分隔线 / footer，
/// 标签列宽 44、备注框高 64、期限分段选择器宽 320、按钮 12pt + h16/v6 + 圆角 8。
///
/// 行为保持 Windows 端既有语义（mac 版没有的也不能丢）：
/// 草稿提交（全部校验通过才写回共享对象）、严格日期/时间解析、
/// 结束早于起始 / 软期限早于起始阻止保存、删除任务的异常对话框。
/// </summary>
public class TaskEditorWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly TaskItem? _task;

    private readonly TextBox _title;
    private readonly TextBox _notes;
    private readonly TextBox _project;
    private readonly TextBox _startDate;
    private readonly TextBox _startTime;
    private readonly TextBox _dueDate;
    private readonly TextBox _dueTime;
    private readonly TextBox _softDate;
    private readonly TextBox _subInput;
    private readonly StackPanel _subList;
    private readonly Border _subBox;
    private readonly TextBlock _error;

    // 选择态控件每次切换都整体重画（Kit 的分段/开关/勾选都是自绘的，状态写在控件里）。
    private ContentControl _categoryHost = new();
    private ContentControl _priorityHost = new();
    private ContentControl _modeHost = new();
    private ContentControl _softHost = new();
    private Control _dueRow = new StackPanel();
    private Control _softRow = new StackPanel();

    private readonly List<Subtask> _subs = new();
    private string _category = "工作";
    private int _priority = 1;
    private bool _hasDeadline;
    private bool _softOn;
    private bool _saved;

    public TaskEditorWindow(MainViewModel vm, TaskItem? task, DateTime? date)
    {
        _vm = vm;
        _task = task;
        Title = task == null ? "新建任务" : "编辑任务";

        // mac sheet：min 宽 520 / ideal 宽 560 / min 高 460。
        MinWidth = Palette.F(520);
        Width = Palette.F(560);
        MinHeight = Palette.F(460);
        // 高度贴合内容：内容少就不留空白，太多才在屏幕可用高度内滚动。
        var scr = Screens.Primary;
        var usable = scr == null ? 720 : scr.WorkingArea.Height / scr.Scaling;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Min(788, usable - 56);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        ShowInTaskbar = false;
        Background = Palette.B(Palette.Bg);
        Icon = Logo.Icon;
        FontFamily = Ui.Font;

        // 新建：起始 = 双击的那一天（没指定就是今天）09:00。
        var defDate = date ?? DateTime.Today;
        var startDefault = defDate.Date.AddHours(9);
        // 若默认的 09:00 已经过去（比如下午新建任务），推迟到「现在往后取整到 15 分钟」，避免一保存就是逾期。
        if (date == null && defDate.Date == DateTime.Today && startDefault < DateTime.Now)
        {
            var now = DateTime.Now;
            startDefault = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute / 15 * 15, 0);
            if (startDefault < now)
                startDefault = startDefault.AddMinutes(15);
        }

        _title = new TextBox
        {
            PlaceholderText = "任务标题（必填）",
            FontSize = Palette.F(13),
            FontFamily = Ui.Font,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        // 备注框：mac 是 64 高、Card 底 + 1px Line 描边的圆角 8 文本区。
        _notes = new TextBox
        {
            PlaceholderText = "备注（可选）",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = Palette.F(64),
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            Background = Palette.B(Palette.Card),
            BorderBrush = Palette.B(Palette.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Palette.F(8)),
            Padding = new Thickness(Palette.F(8), Palette.F(6)),
        };

        _project = new TextBox
        {
            PlaceholderText = "项目标签（可选）",
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        _startDate = DateBox(startDefault.ToString("yyyy-MM-dd"), "yyyy-MM-dd");
        _startTime = DateBox(startDefault.ToString("HH:mm"), "09:00");
        // mac：结束默认 = 起始次日 18:00；软期限默认 = 今天 +3 天。
        _dueDate = DateBox(startDefault.Date.AddDays(1).ToString("yyyy-MM-dd"), "选择日期");
        _dueTime = DateBox("18:00", "18:00");
        _softDate = DateBox(DateTime.Today.AddDays(3).ToString("yyyy-MM-dd"), "选择日期");

        // 新建默认「最近完成即可（无期限）」，与 mac 一致；编辑时由 Fill() 覆盖。
        _hasDeadline = false;
        _softOn = false;
        _category = Palette.Categories.Length > 0 ? Palette.Categories[0] : "工作";
        _priority = 1;

        _error = Kit.Text("", 11.5, Palette.Red, wrap: true);
        _error.IsVisible = false;

        _subList = new StackPanel { Spacing = Palette.F(4) };
        _subBox = new Border
        {
            IsVisible = false,
            Child = _subList,
            Background = Palette.B(Palette.Card),
            BorderBrush = Palette.B(Palette.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Palette.F(8)),
            Padding = new Thickness(Palette.F(8)),
        };
        _subInput = new TextBox
        {
            PlaceholderText = "输入子任务后回车（或点 + 添加）",
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        _subInput.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            AddSub();
            e.Handled = true;
        };

        // ── 表单（mac：ScrollView 里的 VStack，spacing 10、padding 20）──
        var form = new StackPanel { Spacing = Palette.F(10), Margin = new Thickness(Palette.F(20)) };
        form.Children.Add(Row("标题", _title));
        form.Children.Add(Row("备注", _notes));

        _categoryHost = new ContentControl { Content = BuildCategoryPicker(), HorizontalAlignment = HorizontalAlignment.Left };
        form.Children.Add(Row("分类", _categoryHost));

        _priorityHost = new ContentControl { Content = BuildPriorityPicker(), HorizontalAlignment = HorizontalAlignment.Left };
        form.Children.Add(Row("优先级", _priorityHost));

        form.Children.Add(Row("项目", _project));
        form.Children.Add(BuildDeadlineSection());
        form.Children.Add(Row("子任务", BuildSubtaskSection()));
        form.Children.Add(_error);

        var scroll = new ScrollViewer
        {
            Content = form,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        // ── 头部 ──
        var head = new StackPanel { Spacing = Palette.F(4), Margin = new Thickness(Palette.F(20), Palette.F(14)) };
        head.Children.Add(Kit.Text(task == null ? "新建任务" : "编辑任务", 18, Palette.Text, FontWeight.Bold));
        head.Children.Add(Kit.Text("任务会进入日历，并在常驻条上实时显示。", 11, Palette.Text3));

        // ── 底部按钮（mac：删除 | Spacer | 取消 | 创建任务/保存修改，h20/v12）──
        var foot = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = Palette.F(8),
        };
        if (task != null)
        {
            var del = Kit.AsyncButton("删除", DeleteAsync, Kit.BtnKind.Danger);
            Grid.SetColumn(del, 0);
            foot.Children.Add(del);
        }
        var cancel = Kit.Button("取消", () => Close(false), Kit.BtnKind.Normal);
        Grid.SetColumn(cancel, 2);
        foot.Children.Add(cancel);
        var ok = Kit.Button(task == null ? "创建任务" : "保存修改", Save, Kit.BtnKind.Primary);
        Grid.SetColumn(ok, 3);
        foot.Children.Add(ok);
        var footWrap = new Border { Padding = new Thickness(Palette.F(20), Palette.F(12)), Child = foot };

        // header / 1px 分隔线 / 滚动表单 / 1px 分隔线 / footer
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        Grid.SetRow(head, 0);
        root.Children.Add(head);
        var line1 = Kit.Hairline();
        Grid.SetRow(line1, 1);
        root.Children.Add(line1);
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);
        var line2 = Kit.Hairline();
        Grid.SetRow(line2, 3);
        root.Children.Add(line2);
        Grid.SetRow(footWrap, 4);
        root.Children.Add(footWrap);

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

    // ───────────────────────── 表单片段 ─────────────────────────

    /// <summary>
    /// 表单的一行：左边标签、右边内容。
    /// 标签列宽度固定 44 且左对齐，所有字段的内容都从同一条竖线开始。
    /// </summary>
    private static Control Row(string label, Control content)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var lab = Kit.Text(label, 11, Palette.Text3);
        lab.Width = Palette.F(44);
        lab.TextAlignment = TextAlignment.Left;
        lab.VerticalAlignment = VerticalAlignment.Top;
        lab.Margin = new Thickness(0, Palette.F(4), Palette.F(10), 0);
        g.Children.Add(lab);
        Grid.SetColumn(content, 1);
        g.Children.Add(content);
        return g;
    }

    private static TextBox DateBox(string text, string watermark) => new()
    {
        Text = text,
        PlaceholderText = watermark,
        Width = Palette.F(108),
        FontSize = Palette.F(12),
        FontFamily = Ui.Font,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    /// <summary>分类选择：四个带色点的按钮（mac 用自绘按钮组，保证圆点一定是分类色）。</summary>
    private Control BuildCategoryPicker()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(6) };
        foreach (var name in Palette.Categories)
        {
            var n = name;
            row.Children.Add(DotButton(n, Palette.CategoryColor(n), _category == n, () =>
            {
                _category = n;
                _categoryHost.Content = BuildCategoryPicker();
            }));
        }
        return row;
    }

    /// <summary>优先级选择：高 / 中 / 低，同样是带色圆点的按钮组。</summary>
    private Control BuildPriorityPicker()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(6) };
        for (var p = 0; p < 3; p++)
        {
            var p0 = p;
            row.Children.Add(DotButton(Palette.PriorityLabel(p0), Palette.PriorityColor(p0), _priority == p0, () =>
            {
                _priority = p0;
                _priorityHost.Content = BuildPriorityPicker();
            }));
        }
        return row;
    }

    /// <summary>一个「色点 + 文字」的分类/优先级按钮：选中态 = 分类色 14% 底 + 55% 描边 + 半粗体。</summary>
    private static Border DotButton(string name, Color color, bool active, Action click)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(5),
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(Kit.Dot(color, 9));
        content.Children.Add(Kit.Text(name, 12, active ? Palette.Text : Palette.Text2,
            active ? FontWeight.SemiBold : null));

        var b = Kit.Plain(content, click,
            bg: active ? Palette.A(color, 0.14) : Palette.Card,
            hoverBg: active ? Palette.A(color, 0.20) : Palette.A(Palette.Text3, 0.10),
            padX: 10, padY: 5, radius: 7);
        b.BorderBrush = Palette.B(active ? Palette.A(color, 0.55) : Palette.Line);
        b.BorderThickness = new Thickness(1);
        return b;
    }

    /// <summary>mac 的 smallButton：11pt 次级文字、h10/v4、圆角 6、GrayLight 底。</summary>
    private static Border SmallButton(string text, Action click) =>
        Kit.Plain(Kit.Text(text, 11, Palette.Text2), click,
            bg: Palette.GrayLight, hoverBg: Palette.A(Palette.Text3, 0.12),
            padX: 10, padY: 4, radius: 6);

    private Control BuildDeadlineSection()
    {
        var sp = new StackPanel { Spacing = Palette.F(10) };

        _modeHost = new ContentControl { Content = BuildModeSegmented(), HorizontalAlignment = HorizontalAlignment.Left };
        sp.Children.Add(Row("期限", _modeHost));

        // 起始在两种模式下都要能改（Windows 端既有能力；mac 只在「设定结束时间」时显示）。
        sp.Children.Add(Row("起始", BuildDateTimeRow(_startDate, _startTime, null)));

        _dueRow = Row("结束", BuildDueRow());
        _dueRow.IsVisible = _hasDeadline;
        sp.Children.Add(_dueRow);

        _softRow = Row("软期限", BuildSoftRow());
        _softRow.IsVisible = !_hasDeadline;
        sp.Children.Add(_softRow);

        return sp;
    }

    private Control BuildModeSegmented()
    {
        var seg = Kit.Segmented(new (string, bool, Action, string?)[]
        {
            ("设定结束时间", _hasDeadline, () => SetMode(true), null),
            ("最近完成即可（无期限）", !_hasDeadline, () => SetMode(false), null),
        });
        seg.Width = Palette.F(320);
        return seg;
    }

    private void SetMode(bool hasDeadline)
    {
        if (_hasDeadline == hasDeadline)
            return;
        _hasDeadline = hasDeadline;
        _modeHost.Content = BuildModeSegmented();
        _dueRow.IsVisible = _hasDeadline;
        _softRow.IsVisible = !_hasDeadline;
        // 切回「设定结束时间」时若结束为空，按 mac 规格补上「起始次日 18:00」。
        if (_hasDeadline && string.IsNullOrWhiteSpace(_dueDate.Text) && string.IsNullOrWhiteSpace(_dueTime.Text))
            ApplyQuickDue(1);
    }

    private Control BuildDateTimeRow(TextBox date, TextBox time, string? defTime)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(8) };
        sp.Children.Add(date);
        sp.Children.Add(time);
        sp.Children.Add(PopHost(date, time, defTime));
        return sp;
    }

    /// <summary>
    /// 悬浮日历挂在输入框所在的面板里，点输入框即弹出。
    /// 用零尺寸容器包一层，保证 Popup 不占表单布局空间（它自己在浮层里排版）。
    /// </summary>
    private static Control PopHost(TextBox date, TextBox? time, string? defTime) => new Border
    {
        Width = 0,
        Height = 0,
        Child = new TaskEditorDatePicker(date, time, defTime).Pop,
    };

    private Control BuildDueRow()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        g.Children.Add(BuildDateTimeRow(_dueDate, _dueTime, "18:00"));

        // 一天 / 一周 = 起始 +1 / +7 天，并带 18:00
        var quick = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        quick.Children.Add(SmallButton("一天", () => ApplyQuickDue(1)));
        quick.Children.Add(SmallButton("一周", () => ApplyQuickDue(7)));
        Grid.SetColumn(quick, 2);
        g.Children.Add(quick);
        return g;
    }

    private void ApplyQuickDue(int days)
    {
        var baseDay = TaskEditorParse.TryDate(_startDate.Text, out var sd0) ? sd0.Date : DateTime.Today;
        _dueDate.Text = baseDay.AddDays(days).ToString("yyyy-MM-dd");
        _dueTime.Text = "18:00";
    }

    private Control BuildSoftRow()
    {
        var sp = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(10),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _softHost = new ContentControl { Content = BuildSoftSwitch(), VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(_softHost);
        sp.Children.Add(Kit.Text("设软期限（仅轻提示）", 11.5, Palette.Text2));
        sp.Children.Add(_softDate);
        sp.Children.Add(PopHost(_softDate, null, null));
        ApplySoftState();
        return sp;
    }

    private Control BuildSoftSwitch() => Kit.Switch(_softOn, on =>
    {
        _softOn = on;
        _softHost.Content = BuildSoftSwitch();
        ApplySoftState();
    });

    private void ApplySoftState()
    {
        _softDate.IsEnabled = _softOn;
        _softDate.Opacity = _softOn ? 1 : 0.45;
    }

    private Control BuildSubtaskSection()
    {
        var sp = new StackPanel { Spacing = Palette.F(6) };
        sp.Children.Add(_subBox);

        var inputRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        inputRow.Children.Add(_subInput);
        var add = SmallButton("+ 添加", AddSub);
        add.Margin = new Thickness(Palette.F(8), 0, 0, 0);
        Grid.SetColumn(add, 1);
        inputRow.Children.Add(add);
        sp.Children.Add(inputRow);
        return sp;
    }

    // ───────────────────────── 子任务 ─────────────────────────

    private Control SubRow(Subtask s)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        TextBox? tb = null;
        var checkHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center };

        void Refresh()
        {
            checkHost.Content = Kit.DoneCheck(s.IsDone, Toggle);
            if (tb != null)
                tb.Foreground = Palette.B(s.IsDone ? Palette.Text3 : Palette.Text);
        }

        void Toggle()
        {
            s.IsDone = !s.IsDone;
            Refresh();
        }

        g.Children.Add(checkHost);

        tb = new TextBox
        {
            Text = s.Title,
            FontSize = Palette.F(12),
            FontFamily = Ui.Font,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(Palette.F(4), 0, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        tb.TextChanged += (_, _) => s.Title = tb.Text ?? "";
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);

        var del = Kit.IconButton("关", () => RemoveSub(s, g), 10, "删除这条子任务", Palette.Text3);
        Grid.SetColumn(del, 2);
        g.Children.Add(del);

        Refresh();
        return g;
    }

    private void RemoveSub(Subtask s, Control row)
    {
        _subs.Remove(s);
        _subList.Children.Remove(row);
        _subBox.IsVisible = _subs.Count > 0;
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

    // ───────────────────────── 初始化表单 ─────────────────────────

    private void Fill(TaskItem t)
    {
        _title.Text = t.Title;
        _notes.Text = t.Notes ?? "";
        _project.Text = t.Project ?? "";

        _category = Palette.Categories.Contains(t.Category) ? t.Category : Palette.Categories[0];
        _categoryHost.Content = BuildCategoryPicker();
        _priority = Math.Clamp(t.Priority, 0, 2);
        _priorityHost.Content = BuildPriorityPicker();

        _hasDeadline = t.HasDeadline;
        _modeHost.Content = BuildModeSegmented();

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

        if (t.HasDeadline && t.DueAt.HasValue)
        {
            _dueDate.Text = t.DueAt.Value.ToString("yyyy-MM-dd");
            _dueTime.Text = t.DueAt.Value.ToString("HH:mm");
        }

        _softOn = !t.HasDeadline && t.SoftDue.HasValue;
        if (t.SoftDue.HasValue)
            _softDate.Text = t.SoftDue.Value.ToString("yyyy-MM-dd");
        _softHost.Content = BuildSoftSwitch();
        ApplySoftState();

        _dueRow.IsVisible = _hasDeadline;
        _softRow.IsVisible = !_hasDeadline;

        _subs.Clear();
        foreach (var s in t.Subtasks)
            _subs.Add(new Subtask
            {
                Id = s.Id,
                Uid = s.Uid,
                TaskId = s.TaskId,
                Title = s.Title,
                IsDone = s.IsDone,
                DoneAt = s.DoneAt,
            });
    }

    // ───────────────────────── 校验与保存 ─────────────────────────

    private bool Fail(string message, Control? focus = null)
    {
        _error.Text = message;
        _error.IsVisible = true;
        focus?.Focus();
        return false;
    }

    private async Task DeleteAsync()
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
    }

    private void Save()
    {
        var title = _title.Text?.Trim();
        if (string.IsNullOrEmpty(title))
        {
            Fail("任务标题不能为空。", _title);
            return;
        }

        // 所有输入只写入草稿；全部校验通过并提交成功后 MainViewModel 才替换共享对象。
        var t = _task?.Clone() ?? new TaskItem();
        t.Title = title;
        t.Notes = _notes.Text ?? "";
        t.Category = _category;
        t.Priority = _priority;
        t.Project = string.IsNullOrWhiteSpace(_project.Text) ? null : _project.Text.Trim();
        t.HasDeadline = _hasDeadline;

        if (!TaskEditorParse.TryDate(_startDate.Text, out var sd))
        {
            if (!string.IsNullOrWhiteSpace(_startDate.Text))
            {
                Fail("起始日期格式不对，应写成 2026-12-08。", _startDate);
                return;
            }
            sd = DateTime.Today;
        }
        TimeSpan stm;
        if (string.IsNullOrWhiteSpace(_startTime.Text))
            stm = new TimeSpan(9, 0, 0);
        else if (!TaskEditorParse.TryTime(_startTime.Text, out stm))
        {
            Fail("起始时间格式不对，应写成 09:00（00:00–23:59）。", _startTime);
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
            else if (!TaskEditorParse.TryTime(_dueTime.Text, out dtm))
            {
                Fail("结束时间格式不对，应写成 18:00（00:00–23:59）。", _dueTime);
                return;
            }
            DateTime due;
            if (TaskEditorParse.TryDate(_dueDate.Text, out var dd))
                due = dd.Date.Add(dtm);
            else if (!string.IsNullOrWhiteSpace(_dueDate.Text))
            {
                Fail("结束日期格式不对，应写成 2026-12-15。", _dueDate);
                return;
            }
            else
                due = t.StartAt.Value.Date.Add(dtm);

            if (due < t.StartAt.Value)
            {
                Fail($"结束时间不能早于起始时间（起始 {t.StartAt.Value:M月d日 HH:mm}）。", _dueDate);
                return;
            }
            t.DueAt = due;
            t.SoftDue = null;
        }
        else
        {
            t.DueAt = null;
            if (_softOn)
            {
                if (!TaskEditorParse.TryDate(_softDate.Text, out var sd3))
                {
                    Fail("软期限格式不对，应写成 2026-12-08。", _softDate);
                    return;
                }
                if (sd3.Date < t.StartAt.Value.Date)
                {
                    Fail("软期限不能早于起始日期。", _softDate);
                    return;
                }
                t.SoftDue = sd3.Date;
            }
            else
                t.SoftDue = null;
        }

        _error.Text = "";
        _error.IsVisible = false;

        t.Subtasks.Clear();
        foreach (var s in _subs.Where(x => !string.IsNullOrWhiteSpace(x.Title)))
            t.Subtasks.Add(new Subtask
            {
                Id = s.Id,
                Uid = s.Uid,
                TaskId = t.Id,
                Title = s.Title.Trim(),
                IsDone = s.IsDone,
                DoneAt = s.DoneAt,
            });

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
            Fail("保存失败，原任务未被修改。请查看日志后重试。");
            return;
        }
        _saved = true;
        Close(true);
    }

    public bool Saved => _saved;
}
