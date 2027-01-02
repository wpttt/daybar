import AppKit
import SwiftUI

// 工作台窗口的顶栏（标题栏）外观。
//
// 用户口径（2027-01-02 第二轮复核）：
//   · 顶栏背景只保留在右侧主界面顶部，不贯穿侧边栏（参考原生窗口：侧栏有自己的材质）；
//   · 「DayBar」标题始终显示；
//   · 顶栏背景默认隐藏；光标进入顶栏、或页面内容向上滚动离开顶部时，
//     顶栏以渐变方式显示（带半透明磨砂质感）；光标离开且页面回到顶部时渐变消失。
//
// 做法：
//   1. `titlebarAppearsTransparent = true` + `backgroundColor = Palette.bg`：
//      顶栏系统背景不画，露出与内容区相同的底色；标题保持可见。
//   2. 在主题框架里、标题栏容器下方放一层 `TitlebarBarView`（`NSVisualEffectView`
//      `.headerView` + `.withinWindow` 模糊 + 一层浅色叠色），水平范围从侧栏右缘到窗口右缘。
//      alpha 在 0 ↔ 1 间用 `NSAnimationContext` 渐变。
//   3. 顶栏区域上盖一个 `HoverSensorView`（`hitTest` 返回 nil，不拦点击）：只负责 hover。
//   4. 监听详情列里顶到标题栏下方的 `NSScrollView`：滚离顶部时也显示顶栏，
//      滚回顶部且鼠标不在顶栏时隐藏。
//
// 侧栏展开时右上角闪现 `»` 溢出按钮的根因不在顶栏写法：
//   `AppMain` 里把 `.frame(minWidth: 980)` 加在了整个 NavigationSplitView 上，
//   SwiftUI 把最小宽度压给了详情列；侧栏 176pt 展开时就需要 980 + 176 = 1156pt，
//   窗口 980 宽时布局约束冲突 → 工具栏条目全部被清空（visibleItems = 0），
//   AppKit 补一个 `NSToolbarClippedItemsIndicator` 并打断侧栏展开动画。
//   修复：去掉根视图的 minWidth，改为窗口 `contentMinSize`（980×640），
//   详情列不再自带 980 最小宽度，任何宽度下都不会再有溢出按钮。
//   这里负责把 `contentMinSize` 重新断言（SwiftUI 会在建窗后重置窗口属性）。
@MainActor
final class WorkbenchChrome {
    static let shared = WorkbenchChrome()

    /// 统一工具栏的顶栏高度。
    private static let barHeight: CGFloat = 52
    /// 工作台窗口的最小尺寸（整个窗口内容区，含侧栏）。
    private static let minSize = NSSize(width: 980, height: 640)
    /// 常驻兜底定时器的周期。
    private static let keeperInterval: TimeInterval = 0.2
    /// 顶栏显示 / 隐藏渐变的时长。
    private static let fadeDuration: TimeInterval = 0.18
    /// 页面滚动离开顶部的判定阈值（pt）：超过才算「滚上去了」。
    private static let scrolledThreshold: CGFloat = 2

    private weak var window: NSWindow?
    private var bar: TitlebarBarView?
    private var sensor: HoverSensorView?
    private var hovering = false
    private var contentScrolled = false
    private var keeper: Timer?
    private var observers: [NSObjectProtocol] = []
    /// 侧栏折叠动画期间的高频跟随定时器（追踪侧栏右缘）。
    private var followTimer: Timer?

    /// 正在观察滚动位置的详情列滚动视图。
    private struct ScrollWatch {
        weak var scrollView: NSScrollView?
        weak var clip: NSView?
        var token: NSObjectProtocol
    }
    private var scrollWatches: [ObjectIdentifier: ScrollWatch] = [:]

    private init() {}

    /// 把顶栏外观贴到窗口上；重复调用安全（不会重复挂观察者）。
    func apply(to window: NSWindow?) {
        guard let window else { return }
        let first = self.window !== window
        self.window = window

        window.titlebarAppearsTransparent = true
        window.backgroundColor = NSColor(Palette.bg)
        window.titleVisibility = .visible
        if window.contentMinSize != Self.minSize { window.contentMinSize = Self.minSize }

        if first {
            installBar(on: window)
            installSensor(on: window)
            observeWindow(of: window)
            observeSplitIfNeeded()
            startKeeper()
        }
        sweep()
    }

    /// 常驻低频兜底：把窗口属性、顶栏层、标题可见性重新断言一遍，
    /// 并重新对齐侧栏边界与滚动监听。
    ///
    /// 单靠 `apply` 里设一次不够：SwiftUI 会在窗口建好之后（实测约 2.5s）
    /// 按 scene 配置把 `titlebarAppearsTransparent` / `backgroundColor` / minSize 重置回默认。
    /// 只在探测到被重置时才写，平时 0.2s 一轮几乎没有开销。
    private func startKeeper() {
        keeper?.invalidate()
        let timer = Timer(timeInterval: Self.keeperInterval, repeats: true) { [weak self] _ in
            guard let self else { return }
            MainActor.assumeIsolated { self.sweep() }
        }
        RunLoop.main.add(timer, forMode: .common)
        keeper = timer
    }

    private func sweep() {
        guard let w = window else { return }
        if !w.titlebarAppearsTransparent {
            w.titlebarAppearsTransparent = true
            w.backgroundColor = NSColor(Palette.bg)
        }
        if w.contentMinSize != Self.minSize { w.contentMinSize = Self.minSize }
        if w.titleVisibility != .visible { w.titleVisibility = .visible }
        // 顶栏层可能随标题栏容器重建被移除，丢了就补回来。
        if bar?.superview == nil { installBar(on: w) }
        layoutBar()
        syncScrollWatchers()
        // 不在这里直接写 alpha：refreshVisibility(animated: false) 会把正在进行的
        // 渐变动画瞬间掐断（0.2s 一轮，而渐变 0.18s，几乎每轮都会跳一下）。
        ensureTitleVisible()
    }

    // MARK: - 顶栏层（磨砂 + 叠色）

    /// 顶栏背景层：磨砂材质 + 浅色叠色，默认 alpha 0。
    ///
    /// 挂在主题框架里、标题栏容器的下面：既盖住顶栏区域的底色并模糊下面的内容，
    /// 又不会挡住红绿灯、标题和侧栏开关。
    private func installBar(on window: NSWindow) {
        guard let theme = window.contentView?.superview else { return }
        if let old = bar, old.superview != nil { old.removeFromSuperview() }
        let frame = barFrame(in: theme)
        let v = TitlebarBarView(frame: frame)
        v.autoresizingMask = [.width, .minYMargin]
        v.alphaValue = (hovering || contentScrolled) ? 1 : 0
        if let container = findTitlebarContainer(in: theme) {
            theme.addSubview(v, positioned: .below, relativeTo: container)
        } else {
            theme.addSubview(v)
        }
        bar = v
    }

    /// 顶栏背景层在主题框架坐标系里的位置：只覆盖右侧主界面（不含侧栏）。
    ///
    /// 纵向范围优先取标题栏容器自己的 frame（统一工具栏的高度由系统决定，
    /// 全屏 / 改样式时可能不是 52）；拿不到才退回固定 52pt。
    private func barFrame(in theme: NSView) -> NSRect {
        let left = sidebarRightEdge(in: theme)
        let width = max(0, theme.bounds.width - left)
        if let container = findTitlebarContainer(in: theme), container.frame.height > 0 {
            return NSRect(x: left, y: container.frame.minY,
                          width: width, height: container.frame.height)
        }
        return NSRect(x: left,
                      y: theme.bounds.height - Self.barHeight,
                      width: width,
                      height: Self.barHeight)
    }

    private func layoutBar() {
        guard let theme = window?.contentView?.superview else { return }
        let frame = barFrame(in: theme)
        if let bar, bar.frame != frame { bar.frame = frame }
        if let sensor, sensor.frame != frame { sensor.frame = frame }
    }

    private func findTitlebarContainer(in theme: NSView) -> NSView? {
        for v in theme.subviews where String(describing: type(of: v)).contains("NSTitlebarContainerView") {
            return v
        }
        return nil
    }

    // MARK: - 侧栏边界

    private func findSplitView(in root: NSView) -> NSSplitView? {
        if let split = root as? NSSplitView { return split }
        for s in root.subviews {
            if s is NSTableView { continue }
            if let found = findSplitView(in: s) { return found }
        }
        return nil
    }

    /// 侧栏在工作台窗口里的右缘（主题框架坐标）；侧栏收起时返回 0。
    ///
    /// 优先按侧栏独有的 `NSGlassEffectView` 找侧栏那个 split item（并要求它
    /// 宽度不到整窗 3/4，避免详情列里如果有玻璃材质被误认成侧栏）；
    /// 找不到时退回「靠左且宽度不到一半的可视 split item」。
    private func sidebarRightEdge(in theme: NSView) -> CGFloat {
        guard let split = findSplitView(in: theme) else { return 0 }
        let wrappers = split.subviews.filter {
            String(describing: type(of: $0)).contains("_NSSplitViewItemViewWrapper")
        }
        for v in wrappers where containsGlassEffect(v) {
            let f = v.convert(v.bounds, to: theme)
            if v.isHidden { return 0 }
            if f.width > 0, f.width < split.bounds.width * 0.75 {
                return min(max(0, f.maxX), theme.bounds.width)
            }
        }
        for v in wrappers where !v.isHidden {
            let f = v.convert(v.bounds, to: theme)
            if f.minX <= 1, f.width > 0, f.width < split.bounds.width * 0.5 {
                return min(max(0, f.maxX), theme.bounds.width)
            }
        }
        return 0
    }

    /// 只认侧栏的玻璃层（`NSGlassEffectView`），不把普通 `NSVisualEffectView` 算进来——
    /// 后者在详情列里也可能出现（例如带材质背景的卡片）。
    private func containsGlassEffect(_ v: NSView) -> Bool {
        if String(describing: type(of: v)).contains("GlassEffectView") { return true }
        for s in v.subviews where containsGlassEffect(s) { return true }
        return false
    }

    /// 侧栏宽度变化（展开 / 收起 / 拖动分隔条）时跟着对齐顶栏层。
    private func observeSplitIfNeeded() {
        guard let theme = window?.contentView?.superview, let split = findSplitView(in: theme) else { return }
        if split === observedSplit { return }
        observedSplit = split
        let nc = NotificationCenter.default
        observers.append(nc.addObserver(
            forName: NSSplitView.didResizeSubviewsNotification,
            object: split,
            queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self else { return }
                    self.layoutBar()
                    self.followSidebarAnimation()
                }
            })
    }
    private weak var observedSplit: NSSplitView?

    /// 侧栏折叠动画期间高频跟随几帧，避免顶栏层短暂盖到侧栏区域。
    private func followSidebarAnimation() {
        followTimer?.invalidate()
        let start = Date()
        let timer = Timer(timeInterval: 1.0 / 60.0, repeats: true) { [weak self] _ in
            guard let self else { return }
            MainActor.assumeIsolated {
                self.layoutBar()
                if Date().timeIntervalSince(start) > 0.6 {
                    self.followTimer?.invalidate()
                    self.followTimer = nil
                }
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        followTimer = timer
    }

    // MARK: - 页面滚动监听

    /// 同步正在观察的滚动视图：详情列里宽度过半、且顶边顶到标题栏下方的那些。
    private func syncScrollWatchers() {
        guard let theme = window?.contentView?.superview else { return }
        var live: [ObjectIdentifier: (NSScrollView, NSView)] = [:]
        func walk(_ v: NSView) {
            if v is NSTableView { return }
            if let sv = v as? NSScrollView {
                let clip = sv.contentView
                let f = sv.convert(sv.bounds, to: theme)
                let wideEnough = f.width >= max(300, theme.bounds.width * 0.5)
                let reachesTop = f.maxY >= theme.bounds.height - 2
                if wideEnough && reachesTop {
                    live[ObjectIdentifier(clip)] = (sv, clip)
                }
                // 看过的滚动区都不再往里走：里面的行视图（LazyVStack）可能很多，
                // 0.2s 一轮全树遍历不值得；被它包着的嵌套滚动区也不可能顶到标题栏。
                return
            }
            for s in v.subviews { walk(s) }
        }
        walk(theme)

        var stale: [ObjectIdentifier] = []
        for (key, watch) in scrollWatches where live[key] == nil {
            NotificationCenter.default.removeObserver(watch.token)
            stale.append(key)
        }
        for key in stale { scrollWatches.removeValue(forKey: key) }

        for (key, pair) in live where scrollWatches[key] == nil {
            let (sv, clip) = pair
            clip.postsBoundsChangedNotifications = true
            let token = NotificationCenter.default.addObserver(
                forName: NSView.boundsDidChangeNotification,
                object: clip,
                queue: .main) { [weak self] _ in
                    MainActor.assumeIsolated { self?.refreshScrollState() }
                }
            scrollWatches[key] = ScrollWatch(scrollView: sv, clip: clip, token: token)
        }
        refreshScrollState()
    }

    /// 根据被观察的滚动视图重算「页面是否滚离顶部」。
    private func refreshScrollState() {
        var scrolled = false
        for watch in scrollWatches.values {
            guard let sv = watch.scrollView, let clip = watch.clip, sv.window != nil else { continue }
            let offset = clip.bounds.origin.y + sv.contentInsets.top
            if offset > Self.scrolledThreshold { scrolled = true; break }
        }
        guard scrolled != contentScrolled else { return }
        contentScrolled = scrolled
        refreshVisibility(animated: true)
    }

    // MARK: - 光标进入顶栏

    /// 盖在顶栏上的透明感应层：只收进出事件，不拦点击。
    private func installSensor(on window: NSWindow) {
        guard let theme = window.contentView?.superview else { return }
        let sensor = HoverSensorView(frame: barFrame(in: theme))
        // 窗口变宽变高都跟着顶栏走：宽度可伸缩 + 下方留白可伸缩（把它钉在顶上）。
        sensor.autoresizingMask = [.width, .minYMargin]
        sensor.onChange = { [weak self] inside in
            guard let self else { return }
            self.hovering = inside
            self.refreshVisibility(animated: true)
        }
        theme.addSubview(sensor)
        self.sensor = sensor
        // ⚠️ 必须显式装一次 tracking area：AppKit 并不保证会自动调 `updateTrackingAreas()`。
        // 实测刚加进视图树后 `trackingAreas` 一直是 0，感应层等于没接线。
        sensor.installTrackingArea()
    }

    /// 顶栏可见条件：光标停在顶栏上，或页面内容滚离了顶部。
    private func refreshVisibility(animated: Bool) {
        guard let bar else { return }
        let visible = hovering || contentScrolled
        let target: CGFloat = visible ? 1 : 0
        if abs(bar.alphaValue - target) < 0.001 { return }
        if animated {
            NSAnimationContext.runAnimationGroup { ctx in
                ctx.duration = Self.fadeDuration
                ctx.timingFunction = CAMediaTimingFunction(name: .easeOut)
                bar.animator().alphaValue = target
            }
        } else {
            bar.alphaValue = target
        }
    }

    private func ensureTitleVisible() {
        guard let theme = window?.contentView?.superview else { return }
        func walk(_ v: NSView) {
            if String(describing: type(of: v)) == "NSToolbarTitleView", v.alphaValue != 1 {
                v.alphaValue = 1
            }
            for s in v.subviews { walk(s) }
        }
        walk(theme)
    }

    private func observeWindow(of window: NSWindow) {
        let nc = NotificationCenter.default
        // 窗口失去焦点后不再收进出事件：把 hover 状态收回去，别停在一个「鼠标不在却亮着」的状态。
        observers.append(nc.addObserver(
            forName: NSWindow.didResignKeyNotification,
            object: window,
            queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self else { return }
                    self.hovering = false
                    self.refreshVisibility(animated: true)
                }
            })
        // 窗口缩放时跟着对齐顶栏层。
        observers.append(nc.addObserver(
            forName: NSWindow.didResizeNotification,
            object: window,
            queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self else { return }
                    self.layoutBar()
                    self.observeSplitIfNeeded()
                }
            })
        // 主题框架尺寸变化（进入全屏等）时也重新对齐 / 重新扫描滚动视图。
        if let theme = window.contentView?.superview {
            theme.postsFrameChangedNotifications = true
            observers.append(nc.addObserver(
                forName: NSView.frameDidChangeNotification,
                object: theme,
                queue: .main) { [weak self] _ in
                    MainActor.assumeIsolated { self?.sweep() }
                })
        }
    }
}

/// 顶栏背景：半透明磨砂材质 + 一层浅色叠色（跟随主题）。
private final class TitlebarBarView: NSView {
    private let blur = NSVisualEffectView()
    private let tint = TitlebarTintView()

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        blur.material = .headerView
        blur.blendingMode = .withinWindow
        blur.state = .followsWindowActiveState
        blur.autoresizingMask = [.width, .height]
        addSubview(blur)
        tint.autoresizingMask = [.width, .height]
        addSubview(tint)
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func layout() {
        super.layout()
        blur.frame = bounds
        tint.frame = bounds
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override var acceptsFirstResponder: Bool { false }
}

/// 磨砂层之上的浅色叠色：让着色跟应用底色一致，同时保留模糊透出来的内容。
/// 叠色透明度取 0.30（用户反馈 0.45 略厚，希望更通透一点）。
private final class TitlebarTintView: NSView {
    override func draw(_ dirtyRect: NSRect) {
        NSColor(Palette.card).withAlphaComponent(0.30).setFill()
        bounds.fill()
        // 底边一条很淡的分隔线，与原生工具栏一致。
        NSColor(Palette.line).withAlphaComponent(0.7).setFill()
        NSRect(x: 0, y: 0, width: bounds.width, height: 1).fill()
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override var acceptsFirstResponder: Bool { false }
}

/// 顶栏上的透明感应层。
///
/// `hitTest` 返回 nil：鼠标事件照常落到下面的红绿灯、侧栏开关上，
/// 这层只负责告诉外面「光标进没进顶栏」。
private final class HoverSensorView: NSView {
    var onChange: ((Bool) -> Void)?
    private var area: NSTrackingArea?

    /// 装上感应区（幂等：已有的先移除）。
    /// 不依赖 AppKit 调 `updateTrackingAreas()`：实测它不会为这个手动加进去的
    /// 透明层自动触发（`trackingAreas` 一直是 0）。
    func installTrackingArea() {
        if let area { removeTrackingArea(area) }
        let area = NSTrackingArea(rect: .zero,
                                  options: [.mouseEnteredAndExited, .activeInKeyWindow, .inVisibleRect],
                                  owner: self,
                                  userInfo: nil)
        addTrackingArea(area)
        self.area = area
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        installTrackingArea()
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override var acceptsFirstResponder: Bool { false }

    override func mouseEntered(with event: NSEvent) { onChange?(true) }

    override func mouseExited(with event: NSEvent) { onChange?(false) }
}

/// 取自己所在窗口的桥接视图。
///
/// 顶栏外观要贴到**承载工作台的那个窗口**上。按标题 / identifier 去 `NSApp.windows` 里找
/// 不可靠（实测 SwiftUI 给的 identifier 是 `main-AppWindow-1`，不等于 `"main"`），
/// 所以让视图自己上报——它一定在对的窗口里。
struct WindowAccessor: NSViewRepresentable {
    let onWindow: (NSWindow) -> Void

    func makeNSView(context: Context) -> NSView {
        let v = AccessorView()
        v.onWindow = onWindow
        return v
    }

    func updateNSView(_ nsView: NSView, context: Context) {}

    private final class AccessorView: NSView {
        var onWindow: ((NSWindow) -> Void)?
        private var reported = false

        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            guard !reported, let w = window else { return }
            reported = true
            onWindow?(w)
        }
    }
}
