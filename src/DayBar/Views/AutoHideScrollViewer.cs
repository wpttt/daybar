using System;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

namespace DayBar.Views;

/// <summary>滚动条默认隐藏，滚动（滚轮/拖动/键盘）时显示，停止约 0.9 秒后再次隐藏。用于概览页。</summary>
public sealed class AutoHideScrollViewer : ScrollViewer
{
    private ScrollBar? _verticalBar;
    private readonly DispatcherTimer _hideTimer;
    private double _lastOffsetY;

    /// <summary>沿用 ScrollViewer 的 Fluent 模板；不覆盖会退回 ContentControl 模板，内容能显示但不能滚动。</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public AutoHideScrollViewer()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            HideBar();
        };
        ScrollChanged += (_, _) =>
        {
            // 只在真正发生滚动（偏移量变化）时显示；布局重建等引起的 Extent 变化不显示。
            if (Math.Abs(Offset.Y - _lastOffsetY) > 0.01)
            {
                _lastOffsetY = Offset.Y;
                ShowBar();
            }
        };
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _verticalBar = e.NameScope.Find<ScrollBar>("PART_VerticalScrollBar");
        HideBar();
    }

    private void ShowBar()
    {
        if (_verticalBar == null)
            return;
        _verticalBar.Opacity = 1;
        _verticalBar.IsHitTestVisible = true;
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void HideBar()
    {
        if (_verticalBar == null)
            return;
        _verticalBar.Opacity = 0;
        _verticalBar.IsHitTestVisible = false;
    }
}
