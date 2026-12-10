using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DayBar.Services;

namespace DayBar.Views;

public static class SettingsView
{
    private static readonly string[] TextNames = { "墨黑", "纯黑", "藏蓝", "暖褐", "纯白", "冷白", "浅绿白", "暖白" };

    public static Control Build(MainViewModel vm)
    {
        var root = new StackPanel { Spacing = 14, Margin = new Thickness(24, 18, 24, 24) };
        root.Children.Add(Ui.Txt("设置", 22, Palette.Text, FontWeight.Bold));
        root.Children.Add(Ui.Txt("个性化外观与常驻条行为，修改后立即生效并自动保存。", 11.5, Palette.Text3));

        var themeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        themeRow.Children.Add(ThemeBtn("浅色", !vm.Settings.DarkTheme, () => SetTheme(vm, false)));
        themeRow.Children.Add(ThemeBtn("深色", vm.Settings.DarkTheme, () => SetTheme(vm, true)));
        root.Children.Add(Card("主题", "深色主题会同时切换工作台与常驻条的底色。", themeRow));

        var sizeVal = Ui.Txt($"{vm.Settings.FontScale:0.00}×", 13, Palette.Accent, FontWeight.SemiBold);
        var size = new Slider { Minimum = 0.85, Maximum = 1.5, Value = vm.Settings.FontScale, TickFrequency = 0.01, IsSnapToTickEnabled = false, Width = 320 };
        // 拖动即生效：拖动中只改内存值并预览常驻条，松手再落盘、重建页面。
        size.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.FontScale = Math.Round(size.Value, 2);
            sizeVal.Text = $"{vm.Settings.FontScale:0.00}×";
        };
        WireSlider(vm, size);
        var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        sizeRow.Children.Add(size);
        sizeRow.Children.Add(sizeVal);
        root.Children.Add(Card("字体大小", "工作台与常驻条的所有字一起缩放；拖动滑块即可看到变化。", sizeRow));

        var gapVal = Ui.Txt($"{vm.Settings.SidebarRowGap:0}", 13, Palette.Accent, FontWeight.SemiBold);
        var gap = new Slider { Minimum = 0, Maximum = 12, TickFrequency = 1, IsSnapToTickEnabled = true, Value = vm.Settings.SidebarRowGap, Width = 320 };
        gap.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.SidebarRowGap = Math.Round(gap.Value);
            gapVal.Text = $"{vm.Settings.SidebarRowGap:0}";
        };
        WireSlider(vm, gap);
        var gapRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        gapRow.Children.Add(gap);
        gapRow.Children.Add(gapVal);
        root.Children.Add(Card("常驻条行距", "任务列表每行之间的留白，0–12；调大后密集待办看起来更透气。", gapRow));

        var opVal = Ui.Txt($"{vm.Settings.SidebarOpacity * 100:0}%", 13, Palette.Accent, FontWeight.SemiBold);
        var op = new Slider { Minimum = 0.10, Maximum = 1.0, TickFrequency = 0.01, IsSnapToTickEnabled = false, Value = vm.Settings.SidebarOpacity, Width = 320 };
        op.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.SidebarOpacity = Math.Round(op.Value, 2);
            opVal.Text = $"{vm.Settings.SidebarOpacity * 100:0}%";
        };
        WireSlider(vm, op);
        var opRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        opRow.Children.Add(op);
        opRow.Children.Add(opVal);
        root.Children.Add(Card("常驻条不透明度", "范围 10%–100%，默认 72%；配合下方的模糊度调整可读性。", opRow));

        var blurVal = Ui.Txt($"{vm.Settings.SidebarBlur:0}", 13, Palette.Accent, FontWeight.SemiBold);
        var blur = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = false, Value = vm.Settings.SidebarBlur, Width = 320 };
        blur.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            vm.Settings.SidebarBlur = Math.Round(blur.Value);
            blurVal.Text = $"{vm.Settings.SidebarBlur:0}";
        };
        WireSlider(vm, blur);
        var blurRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        blurRow.Children.Add(blur);
        blurRow.Children.Add(blurVal);
        root.Children.Add(Card("常驻条模糊度", "0 = 不糊（纯色半透明，直接透出桌面）；越大背后的桌面越糊，越像磨砂玻璃。建议 40～70。", blurRow));

        var tintRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        tintRow.Children.Add(ThemeBtn("跟随主题", vm.Settings.SidebarTintMode == 0, () => SetBarTint(vm, 0)));
        tintRow.Children.Add(ThemeBtn("亮底（浅色玻璃）", vm.Settings.SidebarTintMode == 1, () => SetBarTint(vm, 1)));
        tintRow.Children.Add(ThemeBtn("暗底（深色玻璃）", vm.Settings.SidebarTintMode == 2, () => SetBarTint(vm, 2)));
        root.Children.Add(Card("常驻条底色", "深色壁纸选亮底、浅色壁纸选暗底，文字对比度最好。工作台的主题不受影响。", tintRow));

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        for (int i = 0; i < Palette.TextChoices.Length; i++)
        {
            var idx = i;
            var c = Palette.TextChoices[i];
            var sel = vm.Settings.TextColorIndex == i;
            var sw = new Button
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Background = Palette.B(c),
                BorderThickness = new Thickness(sel ? 3 : 1),
                BorderBrush = Palette.B(sel ? Palette.Accent : (c.R > 200 && c.G > 200 && c.B > 200 ? Palette.A(Palette.Text3, 0.6) : Palette.Line)),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(sw, TextNames[i]);
            sw.Click += (_, _) =>
            {
                vm.Settings.TextColorIndex = idx;
                vm.SaveSettings();
                vm.Settings.Apply();
                vm.NotifySettings();
            };
            colors.Children.Add(sw);
        }
        root.Children.Add(Card("字体颜色", "8 色可选：深色系适合亮底常驻条，浅色系适合暗底/半透明常驻条；工作台文字同步跟随。", colors));

        var locked = new CheckBox { Content = Ui.Txt("锁定常驻条位置（点常驻条左下角小锁也可切换）", 12), IsChecked = vm.Settings.SidebarLocked };
        locked.IsCheckedChanged += (_, _) =>
        {
            vm.Settings.SidebarLocked = locked.IsChecked == true;
            vm.SaveSettings();
        };
        root.Children.Add(Card("常驻条位置", "锁定后不可拖动/缩放。解锁后可按住顶栏拖动、拖右下角改变大小；点左下角小锁也能切换。常驻条压在桌面最底层，不会盖住其他窗口。", locked));

        // M5/M6：提醒 + 开机自启 + 日历导出
        var remind = new CheckBox { Content = Ui.Txt("任务到期时在右下角弹提醒卡（可设 10 分钟后再提醒）", 12), IsChecked = vm.Settings.RemindEnabled };
        remind.IsCheckedChanged += (_, _) =>
        {
            vm.Settings.RemindEnabled = remind.IsChecked == true;
            vm.SaveSettings();
        };

        var autoStart = new CheckBox { Content = Ui.Txt("开机自动启动 DayBar（登录后常驻条自动出现）", 12), IsChecked = Startup.IsEnabled };
        autoStart.IsCheckedChanged += (_, _) =>
        {
            if (!Startup.SetEnabled(autoStart.IsChecked == true))
                autoStart.IsChecked = Startup.IsEnabled;
        };

        var icsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var icsHint = Ui.Txt("", 10.5, Palette.Green);
        var icsBtn = Ui.Btn("导出日历 .ics（给 Outlook / 系统日历）", () => { }, false, 11.5);
        icsBtn.Click += async (_, _) =>
        {
            try
            {
                var top = TopLevel.GetTopLevel(icsRow);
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
                using var writer = new System.IO.StreamWriter(stream, new System.Text.UTF8Encoding(false));
                writer.Write(Ics.Build(vm.Tasks));
                icsHint.Text = "已导出：双击该 .ics 可导入 Outlook，或让系统日历订阅它。";
            }
            catch (Exception ex) { Log.Err("Ics", ex); icsHint.Text = "导出失败，详见 error.log"; }
        };
        icsRow.Children.Add(icsBtn);
        var syncBody = new StackPanel { Spacing = 8 };
        syncBody.Children.Add(remind);
        syncBody.Children.Add(autoStart);
        syncBody.Children.Add(icsRow);
        syncBody.Children.Add(Ui.Txt("Outlook 用法：文件 → 打开 → 导入 .ics；想双向同步就用「添加到日历」订阅该文件（导出一次，之后再用本页重新导出覆盖即可）。", 10.5, Palette.Text3));
        syncBody.Children.Add(icsHint);
        root.Children.Add(Card("提醒与日历共享", "本地提醒默认开启；需要和 Outlook/手机日历时，导出 .ics 导入或订阅即可。", syncBody));

        // 4.0 云同步：未登录给出入口；已登录展示账号/状态/冲突归档。
        if (vm.Sync is { } cloud)
        {
            var cloudBody = new StackPanel { Spacing = 8 };
            if (cloud.IsLoggedIn)
            {
                cloudBody.Children.Add(Ui.Txt($"账号：{cloud.AccountEmail}    状态：{StatusText(cloud.Status)}", 11.5, Palette.Text2));
                var cloudRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var syncNow = Ui.AsyncBtn("立即同步", () => cloud.SyncNowAsync(), false, 11.5);
                var logout = Ui.AsyncBtn("退出登录", async () =>
                {
                    await cloud.LogoutAsync();
                    vm.NotifySettings();
                }, false, 11.5);
                cloudRow.Children.Add(syncNow);
                cloudRow.Children.Add(logout);
                cloudBody.Children.Add(cloudRow);

                var conflictHint = Ui.Txt("", 10.5, Palette.Green);
                var conflicts = cloud.ConflictsCount();
                if (conflicts > 0)
                {
                    cloudBody.Children.Add(Ui.Txt($"冲突归档：{conflicts} 条（服务器版本已生效，你的本地修改已存档）", 10.5, Palette.Red));
                    var conflictRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    var export = Ui.Btn("导出冲突详情", () =>
                    {
                        try
                        {
                            var file = System.IO.Path.Combine(vm.Store.DataDir, $"sync-conflicts-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                            var sb = new System.Text.StringBuilder();
                            foreach (var r in cloud.ListConflicts())
                            {
                                sb.AppendLine($"[{r.CreatedAt:yyyy-MM-dd HH:mm:ss}] {r.Entity} {r.EntityId} · {r.Reason}");
                                sb.AppendLine("  本地版本: " + (r.LocalPayload ?? "(无)"));
                                sb.AppendLine("  服务器版本: " + (r.ServerSnapshot ?? "(无)"));
                                sb.AppendLine();
                            }
                            System.IO.File.WriteAllText(file, sb.ToString());
                            conflictHint.Text = "已导出：" + file;
                        }
                        catch (Exception ex) { Log.Err("ConflictExport", ex); conflictHint.Text = "导出失败，详见 error.log"; }
                    }, false, 11.5);
                    var clear = Ui.Btn("清空归档", () =>
                    {
                        try
                        {
                            cloud.ClearConflicts();
                            vm.NotifySettings();
                        }
                        catch (Exception ex) { Log.Err("ConflictClear", ex); }
                    }, false, 11.5);
                    conflictRow.Children.Add(export);
                    conflictRow.Children.Add(clear);
                    cloudBody.Children.Add(conflictRow);
                }
                cloudBody.Children.Add(conflictHint);
                cloudBody.Children.Add(Ui.Txt("同步内容：任务与账号级偏好（主题、字体、常驻条外观等）；窗口位置等设备级设置不上传。冲突时以服务器版本为准，你的本地版本进归档，可导出找回。", 10.5, Palette.Text3));
            }
            else
            {
                var login = Ui.AsyncBtn("登录 / 注册云同步账号", async () =>
                {
                    var owner = TopLevel.GetTopLevel(root) as Window;
                    var dlg = new LoginWindow(cloud);
                    if (owner?.IsVisible == true)
                        await dlg.ShowDialog(owner);
                    else
                        dlg.Show();
                    if (cloud.IsLoggedIn)
                        vm.NotifySettings(); // 重建设置页，显示已登录状态
                }, false, 11.5);
                cloudBody.Children.Add(login);
                cloudBody.Children.Add(Ui.Txt("多台电脑同步任务与偏好：登录你自己部署的 DayBar 服务器（server/daybar-api.js）。不登录则完全本地使用，数据不上传。", 10.5, Palette.Text3));
            }
            root.Children.Add(Card("云同步", "4.0 多设备同步；服务器地址与账号凭据只保存在本机数据库。", cloudBody));
        }

        var dataRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var backupHint = Ui.Txt("", 10.5, Palette.Green);
        var open = Ui.Btn("打开数据目录", () =>
        {
            try
            { Process.Start(new ProcessStartInfo("explorer.exe", vm.Store.DataDir) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Err("OpenDataDir", ex); }
        }, false, 11.5);
        var backup = Ui.Btn("备份数据（生成快照）", () =>
        {
            try
            {
                var file = System.IO.Path.Combine(vm.Store.DataDir, $"backup-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
                vm.Store.Backup(file);
                backupHint.Text = "已备份：" + file;
            }
            catch (Exception ex) { Log.Err("Backup", ex); backupHint.Text = "备份失败，详见 error.log"; }
        }, false, 11.5);
        var quit = Ui.Btn("退出 DayBar", () => vm.Quit?.Invoke(), false, 11.5);
        dataRow.Children.Add(open);
        dataRow.Children.Add(backup);
        dataRow.Children.Add(quit);
        var dataBody = new StackPanel { Spacing = 8 };
        dataBody.Children.Add(dataRow);
        dataBody.Children.Add(Ui.Txt("恢复：退出 DayBar 后用备份文件覆盖数据目录里的 daybar.db，再重新打开即可。", 10.5, Palette.Text3));
        dataBody.Children.Add(Ui.Txt("隐私：默认纯本地存储、无上后台上传；登录云同步后任务经你自己的服务器传输（请用 HTTPS）。数据库与备份未加密，能读取这些文件的人也能读取任务内容。", 10.5, Palette.Text3));
        dataBody.Children.Add(backupHint);
        root.Children.Add(Card("数据与退出", "本地 SQLite 数据库，离线可用；退出后常驻条也会关闭。", dataBody));

        var ver = typeof(App).Assembly.GetName().Version;
        var verText = Ui.Txt($"DayBar v{ver?.Major}.{ver?.Minor}.{ver?.Build} · 本地 SQLite · 任务不丢", 10.5, Palette.Text3);
        verText.HorizontalAlignment = HorizontalAlignment.Center;
        root.Children.Add(verText);

        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static void SetTheme(MainViewModel vm, bool dark)
    {
        vm.Settings.DarkTheme = dark;
        var idx = vm.Settings.TextColorIndex;
        if (dark && idx < 4)
            vm.Settings.TextColorIndex = idx + 4;
        if (!dark && idx >= 4)
            vm.Settings.TextColorIndex = idx - 4;
        vm.SaveSettings();
        vm.Settings.Apply();
        vm.NotifySettings();
    }

    private static void SetBarTint(MainViewModel vm, int mode)
    {
        vm.Settings.SidebarTintMode = mode;
        vm.SaveSettings();
        // 常驻条的主色跟着一起换，并重建设置页让选中态同步
        vm.NotifySettings();
    }

    /// <summary>拖动滑块：拖动中只做轻量预览，松手才落盘并重建设置页。
    /// 若每个 tick 都 SaveSettings() 就会触发 SettingsChanged → 工作台 Render() 重建整个设置页，
    /// 正在拖的 Slider 被移出视觉树、Thumb 收到 PointerCaptureLost，拖动因此在第一下之后失效
    /// （表现：只能点轨道，拖不动滑块）。</summary>
    private static void WireSlider(MainViewModel vm, Slider s)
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

    private static string StatusText(SyncStatus s) => s switch
    {
        SyncStatus.Disabled => "未登录",
        SyncStatus.Idle => "已同步",
        SyncStatus.Syncing => "同步中",
        SyncStatus.Offline => "离线（稍后自动重试）",
        SyncStatus.Error => "出错（详见 error.log）",
        _ => s.ToString(),
    };

    private static Button ThemeBtn(string text, bool active, Action act)
    {
        var b = new Button
        {
            Content = Ui.Txt(text, 12, active ? Colors.White : Palette.Text2, active ? (FontWeight?)FontWeight.SemiBold : null),
            Background = active ? Palette.B(Palette.Accent) : Palette.B(Palette.GrayLight),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(18, 6),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        b.Click += (_, _) => act();
        return b;
    }

    private static Control Card(string title, string sub, Control body)
    {
        var sp = new StackPanel { Spacing = 8 };
        sp.Children.Add(Ui.Txt(title, 14, Palette.Text, FontWeight.SemiBold));
        sp.Children.Add(Ui.Txt(sub, 11, Palette.Text3));
        sp.Children.Add(body);
        var b = Ui.Card(sp, 16, 12);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        return b;
    }
}
