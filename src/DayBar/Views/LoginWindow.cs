using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DayBar.Services;

namespace DayBar.Views;

/// <summary>
/// 4.0 云同步：登录 / 注册窗口。成功后 SyncService 自动开始同步并关闭本窗；
/// 失败保持窗口打开并显示原因（网络异常返回友好文案，不弹错误对话框）。
/// </summary>
public class LoginWindow : Window
{
    private readonly SyncService _sync;
    private readonly TextBox _server;
    private readonly TextBox _email;
    private readonly TextBox _password;
    private readonly StackPanel _registerOnly;
    private readonly TextBox _name;
    private readonly TextBox _invite;
    private readonly TextBlock _error;
    private readonly Button _submit;
    private readonly Button _switchMode;
    private bool _register;

    public LoginWindow(SyncService sync)
    {
        _sync = sync;
        Title = "云同步账号";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 560;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = Logo.Icon;
        FontFamily = Ui.Font;
        Background = Palette.B(Palette.Bg);

        var card = new Border
        {
            Background = Palette.B(Palette.Card),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = Palette.BA(Palette.Line, 0.9),
            Padding = new Thickness(20, 16, 20, 16),
        };

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(Ui.Txt("登录云同步", 16, Palette.Text, FontWeight.SemiBold));
        root.Children.Add(Ui.Txt("任务与账号级偏好将通过你的 DayBar 服务器在多台电脑间同步；本地始终保留完整数据。", 11, Palette.Text3));

        _server = new TextBox { PlaceholderText = "https://你的服务器地址", FontSize = Palette.F(12.5), FontFamily = Ui.Font };
        var saved = sync.SavedServerUrl();
        if (!string.IsNullOrEmpty(saved))
            _server.Text = saved;
        root.Children.Add(Labeled("服务器地址", _server));

        _email = new TextBox { PlaceholderText = "you@example.com", FontSize = Palette.F(12.5), FontFamily = Ui.Font };
        root.Children.Add(Labeled("邮箱", _email));

        _password = new TextBox { PlaceholderText = "至少 8 位", FontSize = Palette.F(12.5), FontFamily = Ui.Font, PasswordChar = '●' };
        root.Children.Add(Labeled("密码（至少 8 位）", _password));

        _registerOnly = new StackPanel { Spacing = 10, IsVisible = false };
        _name = new TextBox { PlaceholderText = "昵称（可选）", FontSize = Palette.F(12.5), FontFamily = Ui.Font };
        _registerOnly.Children.Add(Labeled("昵称（可选）", _name));
        _invite = new TextBox { PlaceholderText = "如服务器开启了邀请码", FontSize = Palette.F(12.5), FontFamily = Ui.Font };
        _registerOnly.Children.Add(Labeled("邀请码（可选）", _invite));
        root.Children.Add(_registerOnly);

        _error = Ui.Txt("", 11, Palette.Red);
        _error.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(_error);

        var btns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        _switchMode = Ui.Btn("注册新账号", () => ToggleMode(), false, 11.5);
        _submit = Ui.Btn("登录", () => _ = SubmitAsync(), true, 12);
        btns.Children.Add(_switchMode);
        btns.Children.Add(_submit);
        root.Children.Add(btns);

        card.Child = root;
        Content = new Border { Padding = new Thickness(10), Child = card };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            { _ = SubmitAsync(); e.Handled = true; }
            else if (e.Key == Key.Escape)
                Close();
        };
        Opened += (_, _) => _email.Focus();
    }

    private static Control Labeled(string text, Control input)
    {
        var sp = new StackPanel { Spacing = 4 };
        sp.Children.Add(Ui.Txt(text, 11, Palette.Text2));
        sp.Children.Add(input);
        return sp;
    }

    private void ToggleMode()
    {
        _register = !_register;
        _registerOnly.IsVisible = _register;
        _submit.Content = Ui.Txt(_register ? "注册并登录" : "登录", 12, Colors.White, FontWeight.SemiBold);
        _switchMode.Content = Ui.Txt(_register ? "已有账号？去登录" : "注册新账号", 11.5, Palette.Text2);
        _error.Text = "";
    }

    private async Task SubmitAsync()
    {
        if (!_submit.IsEnabled)
            return;
        var server = _server.Text?.Trim() ?? "";
        var email = _email.Text?.Trim() ?? "";
        var pw = _password.Text ?? "";
        if (server.Length == 0 || !email.Contains('@'))
        {
            _error.Text = "请填写服务器地址和邮箱。";
            return;
        }
        if (pw.Length < 8)
        {
            _error.Text = "密码至少 8 位。";
            return;
        }

        _submit.IsEnabled = false;
        _error.Text = "";
        try
        {
            var res = _register
                ? await _sync.RegisterAsync(server, email, pw, _name.Text, _invite.Text)
                : await _sync.LoginAsync(server, email, pw);
            if (!res.Success)
            {
                _error.Text = res.Error;
                _submit.IsEnabled = true;
                return;
            }
            Close(); // 成功：SyncService 已 StartLoop，首次同步在后台进行
        }
        catch (Exception ex)
        {
            Log.Err("Login", ex);
            _error.Text = "登录失败，详见 error.log";
            _submit.IsEnabled = true;
        }
    }
}
