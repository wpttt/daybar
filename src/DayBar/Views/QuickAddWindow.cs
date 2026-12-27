using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// M5 快速录入窗：一句话建任务（全局热键 Ctrl+Alt+D 唤起）。
/// </summary>
public class QuickAddWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly TextBox _input;
    private readonly TextBlock _preview;

    public QuickAddWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = "快速录入";
        Width = 470;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 400;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Palette.B(Palette.Bg);
        Icon = Logo.Icon;
        FontFamily = Ui.Font;

        var card = new Border
        {
            Background = Palette.B(Palette.Card),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.BA(Palette.Line, 0.9),
            Padding = new Thickness(18, 16, 18, 14),
        };

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(Ui.Txt("快速录入", 16, Palette.Text, FontWeight.SemiBold));
        root.Children.Add(Ui.Txt("一句话就能建任务，回车保存，Esc 取消。", 11, Palette.Text3));

        _input = new TextBox
        {
            PlaceholderText = "例：明天 10:00 预算评审 90分钟 工作 高",
            FontSize = 14,
            FontFamily = Ui.Font,
            Height = 38,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        root.Children.Add(_input);

        _preview = Ui.Txt("", 11, Palette.Text3);
        root.Children.Add(_preview);

        root.Children.Add(Ui.Txt("可用写法：今天/明天/周三/12月20日 · 10:00 / 10点半 · 30分钟 / 1小时 · 工作 学习 生活 个人 · 高 中 低 · #项目", 10, Palette.Text3));

        var btns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var cancel = new Button { Content = Ui.Txt("取消", 12), Padding = new Thickness(16, 6, 16, 6), Background = Brushes.Transparent };
        cancel.Click += (_, _) => Close();
        var ok = new Button
        {
            Content = Ui.Txt("创建", 12, Colors.White, FontWeight.SemiBold),
            Background = Palette.B(Palette.Accent),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(18, 6, 18, 6),
        };
        ok.Click += (_, _) => Save();
        btns.Children.Add(cancel);
        btns.Children.Add(ok);
        root.Children.Add(btns);
        card.Child = root;
        Content = new Border { Padding = new Thickness(10), Child = card };

        _input.TextChanged += (_, _) => UpdatePreview();
        _input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            { Save(); e.Handled = true; }
            else if (e.Key == Key.Escape)
                Close();
        };
        Opened += (_, _) => _input.Focus();
    }

    private void UpdatePreview()
    {
        var r = QuickParse.Parse(_input.Text);
        if (r.Error != null)
        {
            _preview.Text = r.Error;
            _preview.Foreground = Palette.B(Palette.Red);
            return;
        }
        _preview.Text = r.Title.Length == 0 ? "（标题为空）" : $"{r.Title}   ·   {r.Summary}";
        _preview.Foreground = Palette.B(r.Title.Length == 0 ? Palette.Text3 : Palette.Accent);
    }

    private void Save()
    {
        var r = QuickParse.Parse(_input.Text);
        if (r.Error != null)
        { UpdatePreview(); _input.Focus(); return; }
        if (r.Title.Length == 0)
            return;
        var t = new TaskItem
        {
            Title = r.Title,
            Category = r.Category,
            Priority = r.Priority,
            Project = r.Project,
            HasDeadline = r.HasDeadline,
            StartAt = r.Start,
            DueAt = r.HasDeadline ? r.Due ?? r.Start : null,
            CreatedAt = DateTime.Now,
        };
        try
        {
            _vm.Add(t);
            Close();
        }
        catch (Exception ex)
        {
            Log.Err("QuickAdd", ex);
            _preview.Text = "保存失败，输入内容已保留。请查看日志后重试。";
            _preview.Foreground = Palette.B(Palette.Red);
        }
    }
}
