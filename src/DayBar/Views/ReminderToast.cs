using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>任务提醒：右下角小卡片，12 秒自动消失。</summary>
public class ReminderToast : Window
{
    public ReminderToast(TaskItem task, string headline, Action onDone, Action onSnooze, Action? onOpen = null)
    {
        Title = "任务提醒";
        Width = 340;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        Icon = Logo.Icon;
        FontFamily = Ui.Font;

        var card = new Border
        {
            Background = Palette.B(Palette.Card),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.BA(Palette.Accent, 0.55),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
        };

        var root = new StackPanel { Spacing = 6 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        head.Children.Add(new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = Palette.B(Palette.Red),
            VerticalAlignment = VerticalAlignment.Center,
        });
        head.Children.Add(Ui.Txt("任务提醒", 11, Palette.Text3));
        root.Children.Add(head);
        var title = Ui.Txt(task.Title, 14, Palette.Text, FontWeight.SemiBold);
        if (onOpen != null)
        {
            // 点标题直接打开任务（与 macOS 4.1.1「点通知打开任务」对齐）。
            var open = Ui.Ghost(title, () =>
            {
                try
                { onOpen(); Close(); }
                catch (Exception ex)
                {
                    Log.Err("ReminderOpen", ex);
                    _ = Ui.ShowError(this, "打开任务", ex);
                }
            }, padX: 0, padY: 0, hover: 0.06);
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.HorizontalContentAlignment = HorizontalAlignment.Left;
            ToolTip.SetTip(open, "打开任务");
            root.Children.Add(open);
        }
        else
        {
            root.Children.Add(title);
        }
        // 提醒档位说明（「还有 15 分钟到期」「已逾期 2 小时」…）
        if (!string.IsNullOrEmpty(headline))
            root.Children.Add(Ui.Txt(headline, 12, Palette.Accent, FontWeight.SemiBold));
        if (task.DueAt.HasValue)
            root.Children.Add(Ui.Txt(task.DueAt.Value.ToString("HH:mm") + " 到期 · " + task.Category, 11, Palette.Text3));

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var done = new Button { Content = Ui.Txt("完成", 11), Padding = new Thickness(10, 4, 10, 4) };
        done.Click += async (_, _) =>
        {
            try
            { onDone(); Close(); }
            catch (Exception ex)
            {
                Log.Err("ReminderDone", ex);
                await Ui.ShowError(this, "完成任务", ex);
            }
        };
        var snooze = new Button { Content = Ui.Txt("10 分钟后再提醒", 11), Padding = new Thickness(10, 4, 10, 4) };
        snooze.Click += async (_, _) =>
        {
            try
            { onSnooze(); Close(); }
            catch (Exception ex)
            {
                Log.Err("ReminderSnooze", ex);
                await Ui.ShowError(this, "稍后提醒", ex);
            }
        };
        var close = new Button { Content = Ui.Txt("忽略", 11), Padding = new Thickness(10, 4, 10, 4), Background = Brushes.Transparent };
        close.Click += (_, _) => Close();
        btns.Children.Add(close);
        btns.Children.Add(snooze);
        btns.Children.Add(done);
        root.Children.Add(btns);
        card.Child = root;
        Content = new Border { Padding = new Thickness(1), Child = card };

        Opened += (_, _) =>
        {
            var wa = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
            Position = new PixelPoint(wa.X + wa.Width - (int)Width - 16, wa.Y + wa.Height - (int)Height - 16 - 40);
            int secs = int.TryParse(Environment.GetEnvironmentVariable("DAYBAR_TOAST_SEC"), out var s) && s > 0 ? s : 12;
            var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(secs) };
            timer.Tick += (_, _) => { timer.Stop(); Close(); };
            timer.Start();
        };
    }
}
