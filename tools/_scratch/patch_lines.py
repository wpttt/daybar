import os

p = r"src\DayBar\Views\SidebarWindow.cs"
lines = open(p, encoding="utf-8").read().split("\n")

fixes = {
    18: "/// 桌面常驻条：扁平、半透明、圆角与工作台一致，始终沉在桌面最底层（不置顶）。",
    19: "/// 顶栏只有简短 logo + 新建；锁定开关在右下角；右键唤出 Win11 风菜单。",
    64: "        Topmost = false;              // 不置顶：始终在底层",
    152: "            if (!IsVisible || _kind != PressKind.None) return;   // 拖动/缩放中别去重新压底层，否则会卡顿",
    160: "    /// <summary>常驻条压在桌面最底层（不遮挡任何窗口）——只在用户回到桌面时才露出来。</summary>",
    189: "    /// 自绘毛玻璃：裁桌面壁纸对应区块 + 模糊，铺在卡片最底层；模糊强度来自设置里的「模糊度」。",
    190: "    /// 拿不到壁纸时退回纯色（此时模糊度会稍微改一下底色浓淡，保证滑块始终有反馈）。",
    240: "    /// <summary>文字颜色：用户选的色；若与卡片底色对比度太低（比如亮底选了浅色字）则自动取反，保证可读性。</summary>",
    291: "        // 尺寸/位置刚变，等布局算完再重裁壁纸（否则会用到旧窗口矩形）",
    317: "        // 只有待办一种形态：左上角一个极简标题，右侧新建。",
    341: "        // 左下角：解锁时提示可以拖动 / 缩放（锁定状态下不显示任何文字）",
    344: "            var hint = Ui.Flat(\"拖顶栏移动 · 拖右下角缩放\", 9.5, Palette.SidebarText3);",
    350: "        // 右下角小锁：点一下切换锁定；解锁后这块区域按住拖动就是缩放",
    353: "            Child = Ui.Icon(Locked ? \"锁\" : \"锁开\", Palette.SidebarText3, 13),",
    368: "    /// 拖动 / 缩放 / 点小锁都靠窗口级指针事件处理：子控件（按钮）不再抢，逻辑只此一处。",
    397: "        if (InCorner(p)) _kind = PressKind.Resize;                                  // 锁定时点一下 = 解锁",
    427: "            // 直接 SetWindowPos（不走 Avalonia 的异步位置回写）——拖起来才跟手、不闪。",
    438: "            if (Locked) return;   // 锁定状态下右下角只用于“点击解锁”，拖动不改变尺寸",
    465: "        if (kind == PressKind.Move) Position = _lastMove;   // 同步给 Avalonia 的位置状态",
    485: "        AddGroup(\"今日到期\", _vm.Today, Palette.Accent, \"今天没有到期的任务\");",
    486: "        AddGroup(\"本周\", _vm.ThisWeek, Palette.Orange, null);",
    489: "        AddGroup(\"已完成\", _vm.Done, Palette.Text3, null);",
    533: "    /// <summary>悬停气泡：标题 / 时间 / 状态（+ 优先级、项目、子任务进度）。</summary>",
    536: "        var lines = new List<string> { t.Title, \"时间：\" + t.RangeText, \"状态：\" + t.StatusText };",
    539: "        if (!string.IsNullOrWhiteSpace(t.Notes)) lines.Add(\"备注：\" + (t.Notes.Length > 60 ? t.Notes.Substring(0, 60) + \"…\" : t.Notes));",
    546: "        panel.Children.Add(MenuRow(\"新建任务\", \"＋\", () => EditFromMenu(() => _ = Edit(null))));",
    547: "        panel.Children.Add(MenuRow(\"打开工作台\", \"全部\", OpenMain));",
    548: "        panel.Children.Add(MenuRow(\"设置\", \"设置\", OpenSettings));",
    550: "        panel.Children.Add(MenuRow(Locked ? \"解锁：拖动 / 缩放\" : \"锁定位置\", Locked ? \"锁开\" : \"锁\", () => EditFromMenu(() =>",
    573: "        // 不激活的常驻窗没有键盘指针焦点，Popup 打开后主动把焦点送进去。",
    586: "    /// <summary>先关菜单再执行动作：之前边关菜单边开窗口/激活窗口会导致重入并闪退。</summary>",
    597: "            // 常驻条是「不激活」窗口，如果不能让出激活权，主窗/对话框无法被激活；",
    598: "            // 菜单动作都发生在点击之后的下一帧，这里临时恢复可激活，动作结束后再恢复。",
    607: "            // 动作完成后再恢复「不抢焦点」，延后一帧避免和对话框/主窗激活打架。",
    637: "            // 透明底色也参与命中测试：Popup 内悬停后的第一次点击不会丢。",
    641: "        // Tapped 比 PointerReleased 可靠：不依赖指针焦点，也不会被「鼠标已在别处按下」影响。",
    681: "    /// <summary>打开编辑窗（常驻条是不激活窗口，弹窗先临时允许激活，关闭后恢复）。</summary>",
}

for n, text in fixes.items():
    lines[n - 1] = text

tmp = p + ".tmp"
open(tmp, "w", encoding="utf-8", newline="").write("\n".join(lines))
os.replace(tmp, p)
print("patched", len(fixes), "lines")
