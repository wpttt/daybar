#!/bin/bash
# DayBar macOS 版：编译 + 组装 .app + 免签名。
#
# 不用 xcodebuild，直接用 swiftc 编译、再手工摆出 .app / .appex 的目录结构。
# 流程见 docs/macOS开发计划.md 第 4.1 节。
#
# 产物：
#   dist/macos/DayBar.app
#     Contents/MacOS/DayBar              主程序（SwiftUI 工作台）
#     Contents/MacOS/daybar-agent/       后台常驻进程（.NET self-contained）
#     Contents/PlugIns/DayBarWidget.appex WidgetKit 小组件
#     Contents/Resources/AppIcon.icns

set -euo pipefail

# SwiftUI 的属性包装器（@State/@Environment…）是宏实现，编译期需要加载
# libSwiftUIMacros 插件——它只随完整 Xcode 分发，CommandLineTools 里没有。
# 因此这里显式指向完整 Xcode（不需要 sudo 改 xcode-select）。
if [ -d "/Applications/Xcode.app/Contents/Developer" ]; then
  export DEVELOPER_DIR="/Applications/Xcode.app/Contents/Developer"
fi

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MACOS_DIR="${ROOT}/macos"
OUT="${1:-${ROOT}/dist/macos}"
APP="${OUT}/DayBar.app"

APP_ID="top.daybar.app"
WIDGET_ID="top.daybar.app.widget"
VERSION="${DAYBAR_VERSION:-4.1.0}"
MIN_MACOS="${DAYBAR_MIN_MACOS:-14.0}"
ARCH="$(uname -m)"
TARGET="${ARCH}-apple-macosx${MIN_MACOS}"
RID="osx-${ARCH}"

say() { printf "\033[1;34m==>\033[0m %s\n" "$1"; }
die() { printf "\033[1;31m!!!\033[0m %s\n" "$1" >&2; exit 1; }

# ── 1. 清空输出目录 ──────────────────────────────────────────────
# 必须在发布 agent 之前清：agent 直接发布到 .app 内部，晚清会把刚发布的东西删掉。
rm -rf "${OUT}"
mkdir -p "${APP}/Contents/MacOS" "${APP}/Contents/Resources" "${APP}/Contents/PlugIns"

# ── 2. 发布 daybar-agent（self-contained）───────────────────────
# agent 是 .NET 程序，必须自带运行时：本机的 .NET 装在非标准路径（~/.dotnet），
# 打进 .app 才能做到「拖到 Applications 就能用」。
AGENT_DIR="${APP}/Contents/MacOS/daybar-agent"
say "发布 daybar-agent（self-contained, ${RID}）"
if [ "${DAYBAR_SKIP_AGENT:-0}" = "1" ] && [ -x "${AGENT_DIR}/daybar-agent" ]; then
  say "  跳过（DAYBAR_SKIP_AGENT=1，沿用已有产物）"
else
  export PATH="${HOME}/.dotnet:${PATH}"
  export DOTNET_ROOT="${DOTNET_ROOT:-${HOME}/.dotnet}"
  command -v dotnet > /dev/null || die "找不到 dotnet，请先安装 .NET 10 SDK"
  rm -rf "${AGENT_DIR}"
  dotnet publish "${ROOT}/src/DayBar.Agent/DayBar.Agent.csproj" \
    -c Release -r "${RID}" --self-contained true \
    -p:PublishSingleFile=false -p:DebugType=none \
    -o "${AGENT_DIR}" 2>&1 | tail -5 | sed 's/^/  /'
fi

# ── 3. 编译主程序 ────────────────────────────────────────────────
say "编译主程序 DayBar（${TARGET}）"

APP_SRCS=("${MACOS_DIR}"/Sources/App/*.swift)
if compgen -G "${MACOS_DIR}/Sources/Shared/*.swift" > /dev/null; then
  APP_SRCS+=("${MACOS_DIR}"/Sources/Shared/*.swift)
fi

swiftc \
  -parse-as-library \
  -swift-version 5 \
  -O \
  -target "${TARGET}" \
  -o "${APP}/Contents/MacOS/DayBar" \
  -framework SwiftUI -framework AppKit \
  -framework UserNotifications -framework Carbon \
  "${APP_SRCS[@]}"

# ── 4. 编译小组件扩展 ────────────────────────────────────────────
say "编译小组件扩展 DayBarWidget"
WIDGET="${APP}/Contents/PlugIns/DayBarWidget.appex"
mkdir -p "${WIDGET}/Contents/MacOS" "${WIDGET}/Contents/Resources"

swiftc \
  -parse-as-library -swift-version 5 -O -target "${TARGET}" \
  -o "${WIDGET}/Contents/MacOS/DayBarWidget" \
  -framework SwiftUI -framework WidgetKit -framework AppIntents \
  "${MACOS_DIR}/Sources/Widget"/*.swift

# ── 5. 组装 Info.plist ───────────────────────────────────────────
say "写入 Info.plist"
cat > "${APP}/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>CFBundleDevelopmentRegion</key><string>zh_CN</string>
	<key>CFBundleExecutable</key><string>DayBar</string>
	<key>CFBundleIdentifier</key><string>${APP_ID}</string>
	<key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
	<key>CFBundleName</key><string>DayBar</string>
	<key>CFBundleDisplayName</key><string>DayBar 桌面日历</string>
	<key>CFBundlePackageType</key><string>APPL</string>
	<key>CFBundleShortVersionString</key><string>${VERSION}</string>
	<key>CFBundleVersion</key><string>${VERSION}</string>
	<key>CFBundleIconFile</key><string>AppIcon</string>
	<key>LSMinimumSystemVersion</key><string>${MIN_MACOS}</string>
	<key>NSHighResolutionCapable</key><true/>
	<key>NSHumanReadableCopyright</key><string>MIT License</string>
	<key>CFBundleURLTypes</key>
	<array>
		<dict>
			<key>CFBundleURLName</key><string>${APP_ID}</string>
			<key>CFBundleTypeRole</key><string>Editor</string>
			<key>CFBundleURLSchemes</key>
			<array><string>daybar</string></array>
		</dict>
	</array>
</dict>
</plist>
PLIST

cat > "${WIDGET}/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>CFBundleDevelopmentRegion</key><string>zh_CN</string>
	<key>CFBundleExecutable</key><string>DayBarWidget</string>
	<key>CFBundleIdentifier</key><string>${WIDGET_ID}</string>
	<key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
	<key>CFBundleName</key><string>DayBarWidget</string>
	<!-- 画廊里显示的名字：没有这一项时「编辑小组件」面板只显示 DayBarWidget -->
	<key>CFBundleDisplayName</key><string>DayBar</string>
	<key>CFBundlePackageType</key><string>XPC!</string>
	<key>CFBundleShortVersionString</key><string>${VERSION}</string>
	<key>CFBundleVersion</key><string>${VERSION}</string>
	<key>LSMinimumSystemVersion</key><string>${MIN_MACOS}</string>
	<key>NSExtension</key>
	<dict>
		<key>NSExtensionPointIdentifier</key>
		<string>com.apple.widgetkit-extension</string>
	</dict>
</dict>
</plist>
PLIST

# ── 6. 资源 ──────────────────────────────────────────────────────
say "拷贝资源"
if [ -d "${MACOS_DIR}/Resources" ]; then
  # entitlements 只用于签名，不进 bundle
  find "${MACOS_DIR}/Resources" -type f ! -name '*.entitlements' -exec cp {} "${APP}/Contents/Resources/" \;
fi

# ── 7. 图标 ──────────────────────────────────────────────────────
say "生成 AppIcon.icns"
ICONSET="${OUT}/AppIcon.iconset"
rm -rf "${ICONSET}" && mkdir -p "${ICONSET}"
SRC_PNG="${ROOT}/src/DayBar/Assets/logo.png"
if [ -f "${SRC_PNG}" ]; then
  for size in 16 32 64 128 256 512; do
    sips -s format png -z ${size} ${size} "${SRC_PNG}" --out "${ICONSET}/icon_${size}x${size}.png" >/dev/null 2>&1
    double=$((size * 2))
    sips -s format png -z ${double} ${double} "${SRC_PNG}" --out "${ICONSET}/icon_${size}x${size}@2x.png" >/dev/null 2>&1
  done
  iconutil -c icns "${ICONSET}" -o "${APP}/Contents/Resources/AppIcon.icns"
  rm -rf "${ICONSET}"
fi

# ── 8. 签名 ──────────────────────────────────────────────────────
# 顺序很关键：先签嵌套代码，再签外层 app。
#
# 不能用 `codesign --deep "$APP"`：--deep 会用外层 app 的参数重新签嵌套代码，
# 把 appex 的 sandbox entitlements 抹掉（codesign -d --entitlements 会显示为空），
# 结果 PlugInKit 以 "plug-ins must be sandboxed" 拒绝加载小组件。
say "ad-hoc 签名"

# 1) 自带的 .NET agent（含 libcoreclr 等 dylib）——Contents/MacOS 是代码位置，
#    里面的每个文件都算「嵌套代码」，必须逐个签名，否则 verify --strict 报
#    "code object is not signed at all"。托管程序集也能签（Format=generic）。
if [ -d "${AGENT_DIR}" ]; then
  find "${AGENT_DIR}" -type f -exec codesign --force --sign - --timestamp=none {} \; 2>/dev/null || true
fi

# 2) 小组件扩展必须带 App Sandbox entitlement，否则 PlugInKit 会直接拒绝：
#    "rejecting; Ignoring mis-configured plugin at [...appex]: plug-ins must be sandboxed"
#    ExtensionKit 还会再查一次 "Extension is not entitled to run in the App Sandbox"。
codesign --force --sign - --timestamp=none \
  --entitlements "${MACOS_DIR}/Resources/DayBarWidget.entitlements" "${WIDGET}" 2>&1 | sed 's/^/  /'

# 3) 最后签外层 app（不带 --deep，嵌套代码的签名保持上面签好的状态）
codesign --force --sign - --timestamp=none "${APP}" 2>&1 | sed 's/^/  /'

say "注册到 LaunchServices"
LSREG="/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister"
[ -x "${LSREG}" ] && "${LSREG}" -f "${APP}" 2>/dev/null || true

# 清掉 macOS 的窗口恢复状态：它记着旧版本的场景标识（比如 spike 阶段的
# SwiftUI.WindowGroup<SpikeView>），系统会尝试恢复一个不存在的窗口，
# 结果新应用一个窗口都开不出来。
rm -rf "${HOME}/Library/Saved Application State/${APP_ID}.savedState" 2>/dev/null || true

# ── 9. 校验 ──────────────────────────────────────────────────────
say "校验"
codesign --verify --deep --strict --verbose=2 "${APP}" 2>&1 | sed 's/^/  /' || true
plutil -lint "${APP}/Contents/Info.plist" "${WIDGET}/Contents/Info.plist" | sed 's/^/  /'

say "完成：${APP}"
du -sh "${APP}" | sed 's/^/  体积 /'
