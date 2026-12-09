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
            if (e.Property != RangeBase.ValueProperty) return;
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
            if (e.Property != RangeBase.ValueProperty) return;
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
            if (e.Property != RangeBase.ValueProperty) return;
            vm.Settings.SidebarOpacity = Math.Round(op.Value, 2);
            opVal.Text = $"{vm.Settings.SidebarOpacity * 100:0}%";
        };
        WireSlider(vm, op);
        var opRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        opRow.Children.Add(op);
        opRow.Children.Add(opVal);
        root.Children.Add(Card("常驻条不透明度", "默认 67%，配合下方的模糊度可以做到「几乎看不见但随时能扫一眼」。", opRow));

        var blurVal = Ui.Txt($"{vm.Settings.SidebarBlur:0}", 13, Palette.Accent, FontWeight.SemiBold);
        var blur = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = false, Value = vm.Settings.SidebarBlur, Width = 320 };
        blur.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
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

        var dataRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var open = Ui.Btn("打开数据目录", () =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", vm.Store.DataDir) { UseShellExecute = true }); }
            catch { }
        }, false, 11.5);
        var quit = Ui.Btn("退出 DayBar", () => vm.Quit?.Invoke(), false, 11.5);
        dataRow.Children.Add(open);
        dataRow.Children.Add(quit);
        root.Children.Add(Card("数据与退出", "本地 SQLite 数据库，离线可用；退出后常驻条也会关闭。", dataRow));

        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static void SetTheme(MainViewModel vm, bool dark)
    {
        vm.Settings.DarkTheme = dark;
        var idx = vm.Settings.TextColorIndex;
        if (dark && idx < 4) vm.Settings.TextColorIndex = idx + 4;
        if (!dark && idx >= 4) vm.Settings.TextColorIndex = idx - 4;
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
            if (!armed) return;
            armed = false;
            vm.SaveSettings();
        }

        s.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty) return;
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