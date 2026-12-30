using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 设置页（对齐 macOS SettingsView）：
/// 滚动页 padding 20 → 标题 22 bold + 副标题 → 卡片分组
/// （外观 / 常驻条 / 提醒与日历共享 / 云同步 / 冲突归档 / 数据与退出 / 关于）。
/// 卡片 = Kit.Panel（card 填充 + 1px line 描边 + 圆角 12，内边距 14）；
/// 按钮/开关/色块全部走 Kit 的 Border+Tapped 自绘，不吃 Fluent 主题态。
/// 面板上只留能操作的东西和一行说明，其余解释一律收进 <see cref="Info"/> 的悬停提示。
/// </summary>
public static class SettingsView
{
    /// <summary>冲突 id 用等宽字体（macOS 的 .monospaced）。</summary>
    private static readonly FontFamily Mono = new("Consolas, Microsoft YaHei UI");

    public static Control Build(WorkbenchContext ctx)
    {
        var vm = ctx.Vm;
        var root = new StackPanel { Spacing = Palette.F(14) };
        root.Children.Add(Kit.Text("设置", 22, Palette.Title, FontWeight.Bold));
        root.Children.Add(Kit.Text("所有修改自动保存。", 11.5, Palette.Text3));

        root.Children.Add(AppearanceCard(vm));
        root.Children.Add(SidebarCard(vm));
        root.Children.Add(ReminderCard(vm, root));
        if (vm.Sync is { } cloud)
        {
            root.Children.Add(SyncCard(vm, cloud, root));
            if (cloud.ConflictsCount() > 0)
                root.Children.Add(ConflictCard(vm, cloud));
        }
        root.Children.Add(DataCard(vm));
        root.Children.Add(AboutCard(vm));

        var page = new Border
        {
            Padding = new Thickness(Palette.F(20)),
            Background = Palette.B(Palette.Bg),
            Child = root,
        };
        return new ScrollViewer
        {
            Content = page,
            Background = Palette.B(Palette.Bg),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    // ── 外观 ────────────────────────────────────────────────────────────

    private static Control AppearanceCard(MainViewModel vm)
    {
        var body = new StackPanel { Spacing = Palette.F(10) };

        var mode = vm.Settings.ThemeMode;
        var themeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(8) };
        themeRow.Children.Add(SettingLabel("主题", 72));
        themeRow.Children.Add(ThemeButton("跟随系统", string.IsNullOrEmpty(mode) || mode == "system", () => SetTheme(vm, "system")));
        themeRow.Children.Add(ThemeButton("浅色", mode == "light", () => SetTheme(vm, "light")));
        themeRow.Children.Add(ThemeButton("深色", mode == "dark", () => SetTheme(vm, "dark")));
        body.Children.Add(themeRow);

        var sizeVal = Kit.Text(ScaleText(vm.Settings.FontScale), 12, Palette.Scheme, FontWeight.SemiBold);
        var size = new Kit.Slider
        {
            Minimum = 0.85,
            Maximum = 1.5,
            TickFrequency = 0.01,
            IsSnapToTickEnabled = false,
            Value = vm.Settings.FontScale,
        };
        size.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.FontScale = Math.Round(size.Value, 2);
            sizeVal.Text = ScaleText(vm.Settings.FontScale);
        };
        WireSlider(vm, size);
        body.Children.Add(SliderRow("字体大小", size, sizeVal));

        var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(10) };
        colorRow.Children.Add(SettingLabel("配色方案", 72));
        for (int i = 0; i < Palette.TextChoiceCount; i++)
            colorRow.Children.Add(ColorSwatch(vm, i));
        body.Children.Add(colorRow);

        return Card("外观", null, body);
    }

    /// <summary>字体颜色色块：26 圆 + 选中 3px accent 描边 / 未选中 1px line 描边。</summary>
    private static Control ColorSwatch(MainViewModel vm, int index)
    {
        var d = Palette.F(26);
        var selected = vm.Settings.TextColorIndex == index;
        var cell = new Grid { Width = d, Height = d };
        cell.Children.Add(new Ellipse
        {
            Width = d,
            Height = d,
            Fill = Palette.B(Palette.TextChoiceColor(index, Palette.IsDark)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        cell.Children.Add(new Ellipse
        {
            Width = d,
            Height = d,
            Fill = Brushes.Transparent,
            Stroke = Palette.B(selected ? Palette.Accent : Palette.Line),
            StrokeThickness = selected ? 3 : 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var b = Kit.Plain(cell, () =>
        {
            vm.Settings.TextColorIndex = index;
            vm.SaveSettings();
        }, bg: Colors.Transparent, hoverBg: Palette.A(Palette.Text3, 0.12), radius: 999, help: Palette.TextChoiceNames[index]);
        b.Width = Palette.F(30);
        b.Height = Palette.F(30);
        return b;
    }

    // ── 常驻条（Windows 专有）───────────────────────────────────────────

    private static Control SidebarCard(MainViewModel vm)
    {
        var body = new StackPanel { Spacing = Palette.F(10) };

        var gapVal = Kit.Text($"{vm.Settings.SidebarRowGap:0}", 12, Palette.Scheme, FontWeight.SemiBold);
        var gap = new Kit.Slider
        {
            Minimum = 0,
            Maximum = 12,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Value = vm.Settings.SidebarRowGap,
        };
        gap.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.SidebarRowGap = Math.Round(gap.Value);
            gapVal.Text = $"{vm.Settings.SidebarRowGap:0}";
        };
        WireSlider(vm, gap);
        body.Children.Add(SliderRow("行距", gap, gapVal));

        var opVal = Kit.Text($"{vm.Settings.SidebarOpacity * 100:0}%", 12, Palette.Scheme, FontWeight.SemiBold);
        var op = new Kit.Slider
        {
            Minimum = 0.10,
            Maximum = 1.0,
            TickFrequency = 0.01,
            IsSnapToTickEnabled = false,
            Value = vm.Settings.SidebarOpacity,
        };
        op.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.SidebarOpacity = Math.Round(op.Value, 2);
            opVal.Text = $"{vm.Settings.SidebarOpacity * 100:0}%";
        };
        WireSlider(vm, op);
        body.Children.Add(SliderRow("不透明度", op, opVal));

        var blurVal = Kit.Text($"{vm.Settings.SidebarBlur:0}", 12, Palette.Scheme, FontWeight.SemiBold);
        var blur = new Kit.Slider
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 1,
            IsSnapToTickEnabled = false,
            Value = vm.Settings.SidebarBlur,
        };
        blur.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.SidebarBlur = Math.Round(blur.Value);
            blurVal.Text = $"{vm.Settings.SidebarBlur:0}";
        };
        WireSlider(vm, blur);
        body.Children.Add(SliderRow("模糊度", blur, blurVal));

        var tintRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(8) };
        tintRow.Children.Add(SettingLabel("底色", 72));
        tintRow.Children.Add(ThemeButton("跟随主题", vm.Settings.SidebarTintMode == 0, () => SetBarTint(vm, 0)));
        tintRow.Children.Add(ThemeButton("亮底", vm.Settings.SidebarTintMode == 1, () => SetBarTint(vm, 1)));
        tintRow.Children.Add(ThemeButton("暗底", vm.Settings.SidebarTintMode == 2, () => SetBarTint(vm, 2)));
        body.Children.Add(tintRow);

        body.Children.Add(SwitchRow("锁定位置", vm.Settings.SidebarLocked, on =>
        {
            vm.Settings.SidebarLocked = on;
            vm.SaveSettings();
        }));

        return Card("常驻条", null, body);
    }

    // ── 提醒与日历共享 ──────────────────────────────────────────────────

    private static Control ReminderCard(MainViewModel vm, Control anchor)
    {
        var body = new StackPanel { Spacing = Palette.F(10) };

        body.Children.Add(SwitchRow("到期提醒", vm.Settings.RemindEnabled, on =>
        {
            vm.Settings.RemindEnabled = on;
            vm.SaveSettings();
        }, "仅起始时间的任务：每天 9:00 提醒一次，直到完成（当天 9:00 后创建从次日 9:00 开始）。设定结束时间的任务：提前 1 天、1 小时、15 分钟、到期各提醒一次；逾期后每小时再提醒一次，共 5 次。"));
        body.Children.Add(SwitchRow("开机自动启动", Startup.IsEnabled, on =>
        {
            // 写注册表失败时重建设置页，让开关回到真实状态。
            if (!Startup.SetEnabled(on))
                vm.NotifySettings();
        }));

        var icsHint = Hint();
        var backupHint = Hint();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(10) };
        var icsButton = Kit.AsyncButton("导出日历 .ics", () => ExportIcsAsync(vm, anchor, icsHint), Kit.BtnKind.Normal, 11.5, 14, 5, 7);
        AttachTip(icsButton, "Outlook：文件 → 打开 → 导入 .ics。想双向同步就订阅这个文件，之后重新导出覆盖即可。");
        buttons.Children.Add(icsButton);
        var backupButton = Kit.Button("备份数据", () => Backup(vm, backupHint), Kit.BtnKind.Normal, 11.5, 14, 5, 7);
        AttachTip(backupButton, "备份写在数据目录里。恢复时先退出 DayBar，用备份文件覆盖 daybar.db 再打开。");
        buttons.Children.Add(backupButton);
        buttons.Children.Add(Kit.Button("打开数据目录", () => OpenDataDir(vm), Kit.BtnKind.Normal, 11.5, 14, 5, 7));
        body.Children.Add(buttons);
        body.Children.Add(icsHint);
        body.Children.Add(backupHint);

        return Card("提醒与日历共享", "到期提醒、开机自启和日历导出。", body);
    }

    private static async Task ExportIcsAsync(MainViewModel vm, Control anchor, TextBlock hint)
    {
        try
        {
            var top = TopLevel.GetTopLevel(anchor);
            if (top == null)
                return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "导出 DayBar 日历",
                SuggestedFileName = $"DayBar-{DateTime.Now:yyyyMMdd}.ics",
                FileTypeChoices = new[]
                {
                    new Avalonia.Platform.Storage.FilePickerFileType("iCalendar") { Patterns = new[] { "*.ics" } },
                },
            });
            if (file == null)
                return;
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(Ics.Build(vm.Tasks));
            SetHint(hint, "已导出：" + file.Path.LocalPath, true);
        }
        catch (Exception ex)
        {
            Log.Err("Ics", ex);
            SetHint(hint, "导出失败，详见 error.log", false);
        }
    }

    private static void Backup(MainViewModel vm, TextBlock hint)
    {
        try
        {
            var file = System.IO.Path.Combine(vm.Store.DataDir, $"backup-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
            vm.Store.Backup(file);
            SetHint(hint, "已备份：" + file, true);
        }
        catch (Exception ex)
        {
            Log.Err("Backup", ex);
            SetHint(hint, "备份失败，详见 error.log", false);
        }
    }

    private static void OpenDataDir(MainViewModel vm)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", vm.Store.DataDir) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Err("OpenDataDir", ex); }
    }

    // ── 云同步 ──────────────────────────────────────────────────────────

    private static Control SyncCard(MainViewModel vm, SyncService cloud, Control anchor)
    {
        var body = new StackPanel { Spacing = Palette.F(10) };
        // 登录已过期单独说：token 被服务器拒了，必须重新登录才能继续同步，
        // 只写「出错」会让人以为是程序坏了。
        var statusLabel = cloud.AuthExpired ? "登录已过期" : StatusLabel(cloud.Status);
        var statusTint = cloud.AuthExpired ? Palette.Orange : StatusTint(cloud.Status);
        body.Children.Add(KvRow("状态", statusLabel, statusTint));
        body.Children.Add(KvRow("服务器", Blank(cloud.SavedServerUrl())));
        body.Children.Add(KvRow("账号", Blank(cloud.AccountEmail)));
        body.Children.Add(KvRow("待推送", $"{cloud.PendingOps()} 条"));
        if (cloud.LastSyncAt is { } at)
            body.Children.Add(KvRow("上次同步", at.ToString("MM-dd HH:mm")));
        if (!string.IsNullOrWhiteSpace(cloud.LastError))
            body.Children.Add(Kit.Text(cloud.LastError!, 10.5, Palette.Red, wrap: true));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(8) };
        if (cloud.AuthExpired)
        {
            // 给「重新登录」：让用户去点「立即同步」只会再失败一次。
            buttons.Children.Add(Kit.AsyncButton("重新登录", () => LoginAsync(vm, cloud, anchor), Kit.BtnKind.Primary, 11.5, 14, 5, 7));
        }
        else if (cloud.IsLoggedIn)
        {
            buttons.Children.Add(Kit.AsyncButton("立即同步", () => cloud.SyncNowAsync(), Kit.BtnKind.Normal, 11.5, 14, 5, 7));
            buttons.Children.Add(Kit.AsyncButton("退出登录", async () =>
            {
                await cloud.LogoutAsync();
                vm.NotifySettings();
            }, Kit.BtnKind.Danger, 11.5, 14, 5, 7));
        }
        else
        {
            buttons.Children.Add(Kit.AsyncButton("登录", () => LoginAsync(vm, cloud, anchor), Kit.BtnKind.Primary, 11.5, 14, 5, 7));
        }
        body.Children.Add(buttons);

        return Card("云同步", "多台电脑之间同步任务。", body,
            info: "登录你自己部署的 DayBar 服务器，凭据只存在本机。不登录就完全本地使用，数据不上传。");
    }

    private static async Task LoginAsync(MainViewModel vm, SyncService cloud, Control anchor)
    {
        var owner = TopLevel.GetTopLevel(anchor) as Window;
        var dlg = new LoginWindow(cloud);
        if (owner?.IsVisible == true)
            await dlg.ShowDialog(owner);
        else
            dlg.Show();
        if (cloud.IsLoggedIn)
            vm.NotifySettings(); // 重建设置页，显示已登录状态
    }

    // ── 冲突归档 ────────────────────────────────────────────────────────

    private static Control ConflictCard(MainViewModel vm, SyncService cloud)
    {
        var total = cloud.ConflictsCount();
        var rows = cloud.ListConflicts();
        var body = new StackPanel { Spacing = Palette.F(6) };
        foreach (var r in rows)
            body.Children.Add(ConflictRow(r));
        if (total > rows.Count)
            body.Children.Add(Kit.Text($"只显示最近 {rows.Count} 条，导出可查看全部 {total} 条。", 10.5, Palette.Text3, wrap: true));

        var hint = Hint();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(8) };
        buttons.Children.Add(Kit.Button("导出", () => ExportConflicts(vm, cloud, hint), Kit.BtnKind.Normal, 11.5, 14, 5, 7));
        buttons.Children.Add(Kit.Button("清空归档", () => ClearConflicts(vm, cloud), Kit.BtnKind.Normal, 11.5, 14, 5, 7));
        body.Children.Add(buttons);
        body.Children.Add(hint);

        return Card("冲突归档", $"冲突时以服务器为准，本地改动留在这里，共 {total} 条。", body);
    }

    private static Control ConflictRow(SyncConflictRow r)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = Palette.F(8) };

        var icon = Ui.Icon("警告", Palette.Orange, 11, 1.6);
        icon.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(icon, 0);

        var mid = new StackPanel { Spacing = Palette.F(2) };
        mid.Children.Add(Kit.Text($"{r.Entity} · {r.Reason}", 11.5, Palette.Text, wrap: true));
        mid.Children.Add(Kit.Text(r.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"), 10, Palette.Text3));
        Grid.SetColumn(mid, 1);

        var id = new TextBlock
        {
            Text = r.EntityId,
            FontFamily = Mono,
            FontSize = Palette.F(10),
            Foreground = Palette.B(Palette.Text3),
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = Palette.F(180),
            VerticalAlignment = VerticalAlignment.Top,
        };
        Grid.SetColumn(id, 2);

        grid.Children.Add(icon);
        grid.Children.Add(mid);
        grid.Children.Add(id);
        return grid;
    }

    private static void ExportConflicts(MainViewModel vm, SyncService cloud, TextBlock hint)
    {
        try
        {
            var file = System.IO.Path.Combine(vm.Store.DataDir, $"sync-conflicts-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            var sb = new StringBuilder();
            foreach (var r in cloud.ListConflicts())
            {
                sb.AppendLine($"[{r.CreatedAt:yyyy-MM-dd HH:mm:ss}] {r.Entity} {r.EntityId} · {r.Reason}");
                sb.AppendLine("  本地版本: " + (r.LocalPayload ?? "(无)"));
                sb.AppendLine("  服务器版本: " + (r.ServerSnapshot ?? "(无)"));
                sb.AppendLine();
            }
            File.WriteAllText(file, sb.ToString());
            SetHint(hint, "已导出：" + file, true);
        }
        catch (Exception ex)
        {
            Log.Err("ConflictExport", ex);
            SetHint(hint, "导出失败，详见 error.log", false);
        }
    }

    private static void ClearConflicts(MainViewModel vm, SyncService cloud)
    {
        try
        {
            cloud.ClearConflicts();
            vm.NotifySettings(); // 重建设置页，冲突卡随之消失
        }
        catch (Exception ex) { Log.Err("ConflictClear", ex); }
    }

    // ── 数据与退出（Windows 专有）───────────────────────────────────────

    private static Control DataCard(MainViewModel vm)
    {
        var body = new StackPanel { Spacing = Palette.F(10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(8) };
        buttons.Children.Add(Kit.Button("退出 DayBar", () => vm.Quit?.Invoke(), Kit.BtnKind.Danger, 11.5, 14, 5, 7));
        body.Children.Add(buttons);

        return Card("数据与退出", "退出后常驻条也会关闭。", body,
            info: "数据存在本机的 SQLite 库里，离线可用。登录云同步后任务经你自己的服务器传输，请用 HTTPS。数据库和备份没有加密，能读到文件的人就能读到任务内容。");
    }

    // ── 关于 ────────────────────────────────────────────────────────────

    /// <summary>最底部「关于」：软件版本 / 运行环境 / 数据目录，一眼看清装的是哪一版。</summary>
    private static Control AboutCard(MainViewModel vm)
    {
        var ver = typeof(App).Assembly.GetName().Version;
        var version = ver == null ? "未知" : $"{ver.Major}.{ver.Minor}.{ver.Build}";

        var body = new StackPanel { Spacing = Palette.F(8) };
        body.Children.Add(KvRow("版本", $"DayBar {version} (Windows)"));
        body.Children.Add(KvRow("运行环境", $"Windows · .NET {Environment.Version}"));
        body.Children.Add(KvRow("数据目录", vm.Store.DataDir));

        return Card("关于", null, body);
    }

    // ── 积木 ────────────────────────────────────────────────────────────

    /// <summary>macOS SettingsCard：标题 14 semibold（可带一个悬停说明的小图标）+ 副标题 11 text3 + 内容。</summary>
    private static Control Card(string title, string? subtitle, Control content, string? info = null)
    {
        var sp = new StackPanel { Spacing = Palette.F(8) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Palette.F(4) };
        head.Children.Add(Kit.Text(title, 14, Palette.Title, FontWeight.SemiBold));
        if (!string.IsNullOrEmpty(info))
            head.Children.Add(Info(info!));
        sp.Children.Add(head);
        if (!string.IsNullOrEmpty(subtitle))
            sp.Children.Add(Kit.Text(subtitle!, 11, Palette.Text3, wrap: true));
        sp.Children.Add(content);
        var panel = Kit.Panel(sp, 14, 12);
        panel.HorizontalAlignment = HorizontalAlignment.Stretch;
        return panel;
    }

    /// <summary>小问号图标：解释性文字收进悬停提示，面板上只留操作项。</summary>
    private static Control Info(string text)
    {
        var b = new Border
        {
            Child = Ui.Icon("信息", Palette.Text3, 10, 1.5),
            Padding = new Thickness(Palette.F(3)),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AttachTip(b, text);
        return b;
    }

    /// <summary>把解释文字直接挂到控件本身的悬停提示上（按钮旁不再放小图标）。</summary>
    private static void AttachTip(Control control, string text)
    {
        var tip = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = Palette.F(300),
            FontSize = Palette.F(11.5),
        };
        ToolTip.SetTip(control, tip);
    }

    /// <summary>设置项标题：12pt 主文字 Medium，与 11pt 说明文字区分开；所有设置行共用同一规格。</summary>
    private static TextBlock SettingLabel(string text, double width = 0)
    {
        var t = Kit.Text(text, 12, Palette.Text, FontWeight.Medium);
        if (width > 0)
            t.Width = Palette.F(width);
        return t;
    }

    /// <summary>表单标签列：11pt text3，宽 72（macOS 的 frame(width:72)）。</summary>
    private static TextBlock Label(string text)
    {
        var t = Kit.Text(text, 11, Palette.Text3);
        t.Width = Palette.F(72);
        return t;
    }

    /// <summary>macOS sliderRow：标签（+说明图标）固定 72 宽，再接 260 宽滑块 + 56 宽 accent 读数。</summary>
    private static Control SliderRow(string label, Kit.Slider slider, TextBlock display, string? info = null)
    {
        slider.Width = Palette.F(260);
        slider.VerticalAlignment = VerticalAlignment.Center;
        display.Width = Palette.F(56);
        display.HorizontalAlignment = HorizontalAlignment.Left;
        // 标签与说明图标合成固定 72 宽的一格，避免图标被挤到标签同一列造成重叠。
        var labelBox = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.F(4),
            Width = Palette.F(72),
            VerticalAlignment = VerticalAlignment.Center,
        };
        labelBox.Children.Add(SettingLabel(label));
        if (!string.IsNullOrEmpty(info))
        {
            var icon = Info(info!);
            icon.VerticalAlignment = VerticalAlignment.Center;
            labelBox.Children.Add(icon);
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"), ColumnSpacing = Palette.F(12) };
        Grid.SetColumn(labelBox, 0);
        grid.Children.Add(labelBox);
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);
        Grid.SetColumn(display, 2);
        grid.Children.Add(display);
        return grid;
    }

    /// <summary>macOS Toggle(.switch)：左侧 12pt text2 文案（可带说明图标），右侧开关。</summary>
    private static Control SwitchRow(string label, bool on, Action<bool> toggle, string? info = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var text = SettingLabel(label);
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);
        if (!string.IsNullOrEmpty(info))
        {
            var tip = Info(info!);
            tip.HorizontalAlignment = HorizontalAlignment.Left;
            tip.Margin = new Thickness(Palette.F(4), 0, 0, 0);
            Grid.SetColumn(tip, 1);
            grid.Children.Add(tip);
        }
        var sw = Kit.Switch(on, toggle);
        sw.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(sw, 2);
        grid.Children.Add(sw);
        return grid;
    }

    /// <summary>macOS kvRow：键 11pt text3 宽 72，值 12pt 单行截断。</summary>
    private static Control KvRow(string key, string value, Color? tint = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = Palette.F(8) };
        var k = Label(key);
        Grid.SetColumn(k, 0);
        var v = Kit.Text(value, 12, tint ?? Palette.Text2, maxLines: 1);
        Grid.SetColumn(v, 1);
        grid.Children.Add(k);
        grid.Children.Add(v);
        return grid;
    }

    /// <summary>macOS themeButton：12pt，h18/v6，圆角 8；选中使用当前配色方案、文字用对比色，未选中 grayLight 底 text2。</summary>
    private static Border ThemeButton(string label, bool active, Action click)
        => Kit.Plain(
            Kit.Text(label, 12, active ? Palette.OnScheme : Palette.Text2, active ? FontWeight.SemiBold : null),
            click,
            bg: active ? Palette.Scheme : Palette.GrayLight,
            hoverBg: active ? Palette.Blend(Palette.Scheme, Colors.Black, 0.08) : Palette.Hover,
            padX: 18, padY: 6, radius: 8);

    /// <summary>结果提示行：默认隐藏，出结果时才出现（成功 green，失败 text3）。</summary>
    private static TextBlock Hint()
    {
        var t = Kit.Text("", 10.5, Palette.Text3, wrap: true);
        t.IsVisible = false;
        return t;
    }

    private static void SetHint(TextBlock t, string text, bool ok)
    {
        t.Text = text;
        t.Foreground = Palette.B(ok ? Palette.Green : Palette.Text3);
        t.IsVisible = true;
    }

    private static string ScaleText(double v) => $"{v:0.00}×";

    private static string Blank(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s!;

    private static string StatusLabel(SyncStatus s) => s switch
    {
        SyncStatus.Idle => "已同步",
        SyncStatus.Syncing => "同步中",
        SyncStatus.Offline => "离线",
        SyncStatus.Error => "出错",
        _ => "未登录",
    };

    private static Color StatusTint(SyncStatus s) => s switch
    {
        SyncStatus.Idle => Palette.Green,
        SyncStatus.Syncing => Palette.Accent,
        SyncStatus.Offline => Palette.Orange,
        SyncStatus.Error => Palette.Red,
        _ => Palette.Text3,
    };

    private static void SetTheme(MainViewModel vm, string mode)
    {
        vm.Settings.ThemeMode = mode;
        vm.Settings.DarkTheme = mode == "dark";
        vm.SaveSettings(); // 内部 Apply + SettingsChanged → 工作台与常驻条一起换肤并重建设置页
    }

    private static void SetBarTint(MainViewModel vm, int mode)
    {
        vm.Settings.SidebarTintMode = mode;
        vm.SaveSettings(); // 常驻条主色跟着一起换，并重建设置页让选中态同步
    }

    /// <summary>拖动滑块：拖动中只做轻量预览，松手才落盘并重建设置页。
    /// 若每个 tick 都 SaveSettings() 就会触发 SettingsChanged → 工作台 Render() 重建整个设置页，
    /// 正在拖的 Slider 被移出视觉树、Thumb 收到 PointerCaptureLost，拖动因此在第一下之后失效
    /// （表现：只能点轨道，拖不动滑块）。</summary>
    private static void WireSlider(MainViewModel vm, Kit.Slider s)
    {
        var armed = false;
        void Commit()
        {
            if (!armed)
                return;
            armed = false;
            vm.SaveSettings();
        }

        s.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            armed = true;
            vm.PreviewSettings();
        };
        // Tunnel：Thumb / 模板里的 Track 按钮会在冒泡阶段把 PointerReleased 标 Handled。
        s.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Commit(), RoutingStrategies.Tunnel);
        // 指针在窗口外松开、或捕获被抢走时也要落盘，否则关窗口前最后一次修改会丢。
        s.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Commit(), RoutingStrategies.Tunnel);
        // 键盘方向键改值没有指针事件，补一条。
        s.AddHandler(InputElement.KeyUpEvent, (_, _) => Commit(), RoutingStrategies.Tunnel);
    }
}
