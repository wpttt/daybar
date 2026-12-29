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
VERSION="${DAYBAR_VERSION:-4.2.0}"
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
  # 单文件 + 压缩 + 裁剪发布。
  #
  # 三件事一起做，每件省一块：
  #   目录形式（PublishSingleFile=false）会把整个 .NET 运行时摊成 196 个文件、85MB，
  #   绝大部分是根本用不到的框架程序集；
  #   裁剪（PublishTrimmed）把用不到的框架代码去掉；
  #   单文件 + 压缩把剩下的打成一个文件。
  # 结果：85MB → 14MB（.app 整体 88MB → 18MB）。
  #
  # ⚠️ 裁剪有两个坑，都已经踩过并修掉（见 src/DayBar.Agent/linker.xml）：
  #   1. 一开 PublishTrimmed，SDK 会把 System.Text.Json 的**反射解析器整个删掉**，
  #      运行时报 "Reflection-based serialization has been disabled"——
  #      而 IPC 与同步协议全是反射序列化 DTO 的，一开就全线崩。
  #      解法：linker.xml 里保留 STJ 整个程序集（TrimmerRootDescriptor）。
  #   2. 保留程序集还不够：**DTO 的无参构造**也会被裁掉（ILLink 看不见反射调用），
  #      运行时报 "Deserialization of types without a parameterless constructor"。
  #      同一个 linker.xml 解决：把我们两个程序集的全部类型也保留。
  #      ⚠️ 程序集名要写**发布时的真名**：DayBar.Agent 的 csproj 里
  #      <AssemblyName>daybar-agent</AssemblyName>，所以是 `daybar-agent`。
  #   3. 描述文件的 item 名是 `TrimmerRootDescriptor`——写成 `TrimmerDescriptor`
  #      不会报错，只是静默不生效（我在这上面绕了一圈）。
  if ! dotnet publish "${ROOT}/src/DayBar.Agent/DayBar.Agent.csproj" \
    -c Release -r "${RID}" --self-contained true \
    -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true \
    -p:PublishTrimmed=true \
    -p:DebugType=none \
    -o "${AGENT_DIR}" 2>&1 | tail -5 | sed 's/^/  /'; then
    die "agent 发布失败"
  fi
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

# ── 5. SDK 标记（新外观开关）─────────────────────────────────────
# macOS 画哪一套外观，看的是二进制 LC_BUILD_VERSION 里记的 **SDK 版本**，
# 不是「跑在哪个系统上」。sdk >= 26 → macOS 26 (Tahoe) 起的 Liquid Glass 新外观；
# sdk < 26 → 一律老外观（哪怕系统是 macOS 27）。
#
# CI 在 macos-15 runner（Xcode 16 / SDK 15.5）上编译，这套符号最老，
# 装到 macOS 14/15/16/25 都不会缺符号。但标记只有 15.5 →
# macOS 26/27 的用户拿到的还是老外观。
#
# 这里把标记抬到 26.0：系统按标记画新外观，而二进制里引用的符号仍全是
# SDK 15.5 时代的 → 老系统照样能启动（它们本来就没有新外观可画，会自动退回旧样式）。
#
# 为什么不用 Info.plist 开关：Apple 只给了「退出新外观」的
# UIDesignRequiresCompatibility，没有「进入新外观」的开关，能改的只有标记本身。
#
# ⚠️ 标记只影响**外观**。用新 SDK 编译的包（CI 若换到 macos-latest，SDK 26.5）
# 会引用 macOS 14/15/16 上根本不存在的 SwiftUI / stdlib 符号，装到那些系统上
# 直接起不来 —— 那种包不能发给老用户。所以下面会把「编译时 SDK」记下来，
# 由 CI 断言它确实够老（见 .github/workflows/ci.yml）。
say "处理 SDK 标记（决定系统给不给新外观）"

# 读 Mach-O 的 LC_BUILD_VERSION 里记的 SDK 版本
sdk_of() {
  otool -l "$1" | awk '/LC_BUILD_VERSION/{seen=1} seen && $1=="sdk"{print $2; exit}'
}

MAIN_BIN="${APP}/Contents/MacOS/DayBar"
WIDGET_BIN="${WIDGET}/Contents/MacOS/DayBarWidget"

COMPILED_SDK="$(sdk_of "${MAIN_BIN}")"
[ -n "${COMPILED_SDK}" ] || die "读不出 LC_BUILD_VERSION 里的 SDK 版本"

# 目标标记：新外观的门槛是 26。已经是 26+ 的（新 SDK 编译）保持原样，
# 那种包本来就只支持 macOS 26+，抬不抬都一样。
STAMP_SDK="${DAYBAR_STAMP_SDK:-26.0}"
STAMPED_SDK="${COMPILED_SDK}"

if awk -v a="${COMPILED_SDK}" -v b="${STAMP_SDK}" 'BEGIN{exit !(a+0 < b+0)}'; then
  VTOOL="$(xcrun -f vtool 2>/dev/null || true)"
  [ -n "${VTOOL}" ] || die "找不到 vtool（xcrun -f vtool），改不了 SDK 标记"
  for bin in "${MAIN_BIN}" "${WIDGET_BIN}"; do
    # vtool 会重写二进制，签名因此失效 —— 所以这一步必须在后面「签名」那步之前做。
    "${VTOOL}" -set-build-version macos "${MIN_MACOS}" "${STAMP_SDK}" -replace \
      -output "${bin}.new" "${bin}" 2>&1 | sed 's/^/  /'
    mv "${bin}.new" "${bin}"
    chmod +x "${bin}"
  done
  STAMPED_SDK="${STAMP_SDK}"
fi

# 改完必须读回来核对：标记没写进去 = 外观没生效，而且**不会报任何错**，
# 症状就是「用户说界面还是老的」，从哪查都查不出来。
for bin in "${MAIN_BIN}" "${WIDGET_BIN}"; do
  got="$(sdk_of "${bin}")"
  [ "${got}" = "${STAMPED_SDK}" ] || die "SDK 标记改写失败：期望 ${STAMPED_SDK}，实际 ${got}"
done

say "  编译时 SDK=${COMPILED_SDK} → 标记 ${STAMPED_SDK}"

# 能不能发给别人：看**编译时**的 SDK，不是标记。
#
# 标记只管外观；能不能在 macOS 14/15/16 上启动，看的是二进制引用了哪些符号——
# 那些符号来自编译时的 SDK。用 SDK 26+ 编出来的包引用了老系统上根本不存在的
# SwiftUI / stdlib 符号，装到 macOS 14/15/16 上**直接起不来**（不是报错，是闪退）。
#
# 所以发布版必须用**够老的 SDK** 编译（CI 的 macos-15 runner 是 SDK 15.5），
# 再把标记抬到 26.0 —— 这样同一份二进制在 14/15/16 上能跑，在最新系统上又画新外观。
#
# 本机如果只有新 SDK（比如装了 Xcode 27 的开发机），编出来的东西只能自己本地用，
# 不能发出去：build.sh 照样把它构建出来（本地开发要用），但会明确标记出来，
# package-dmg.sh 会拒绝拿它出包。
DISTRIBUTABLE="yes"
if awk -v a="${COMPILED_SDK}" -v b="26" 'BEGIN{exit !(a+0 >= b+0)}'; then
  DISTRIBUTABLE="no"
fi

# 记在 .app 外面（不进包），供 CI 与 package-dmg.sh 断言用
printf 'compiled_sdk=%s\nstamped_sdk=%s\ndistributable=%s\n' \
  "${COMPILED_SDK}" "${STAMPED_SDK}" "${DISTRIBUTABLE}" > "${OUT}/build-info.txt"

if [ "${DISTRIBUTABLE}" = "no" ]; then
  printf '\033[1;33m[!]\033[0m %s\n' \
    "本次是用 SDK ${COMPILED_SDK} 编译的，只能在 macOS 26+ 上启动，不能发给 macOS 14/15/16 的用户。" >&2
  printf '\033[1;33m[!]\033[0m %s\n' \
    "要出发布版，用 SDK < 26 的工具链编（CI 的 macos-15 runner 是 SDK 15.5）。" >&2
  printf '\033[1;33m[!]\033[0m %s\n' \
    "本地产物仍可用于本机自测；package-dmg.sh 会拒绝拿它出包。" >&2
fi

# ── 6. 组装 Info.plist ───────────────────────────────────────────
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
	<key>NSHumanReadableCopyright</key><string>MIT + NO CLAUDE License (MITNC-1.0)</string>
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

# ── 7. 资源 ──────────────────────────────────────────────────────
say "拷贝资源"
if [ -d "${MACOS_DIR}/Resources" ]; then
  # entitlements 只用于签名，不进 bundle
  find "${MACOS_DIR}/Resources" -type f ! -name '*.entitlements' -exec cp {} "${APP}/Contents/Resources/" \;
fi

# ── 8. 图标 ──────────────────────────────────────────────────────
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

# ── 9. 签名 ──────────────────────────────────────────────────────
# 顺序很关键：先签嵌套代码，再签外层 app。
#
# 不能用 `codesign --deep "$APP"`：--deep 会用外层 app 的参数重新签嵌套代码，
# 把 appex 的 sandbox entitlements 抹掉（codesign -d --entitlements 会显示为空），
# 结果 PlugInKit 以 "plug-ins must be sandboxed" 拒绝加载小组件。
say "ad-hoc 签名"

# ⚠️ 签名失败必须让构建失败。
# 以前这里把 codesign 的错误吞掉（`2>/dev/null || true`）：
# 签不上的包照样出包、照样装到 /Applications，用户第一次启动才报
# "damaged"——排查成本远高于构建时红一次。
# 现在任何一个文件签不上都直接 die。

# 1) 自带的 .NET agent —— Contents/MacOS 是代码位置，
#    里面的每个文件都算「嵌套代码」，必须逐个签名，否则 verify --strict 报
#    "code object is not signed at all"。托管程序集也能签（Format=generic）。
#    单文件发布后这里只剩可执行文件 + sqlite 的原生库两个。
if [ -d "${AGENT_DIR}" ]; then
  while IFS= read -r -d '' f; do
    codesign --force --sign - --timestamp=none "$f" 2>&1 | sed 's/^/  /' \
      || die "签名失败：${f}"
  done < <(find "${AGENT_DIR}" -type f -print0)
fi

# 2) 小组件扩展必须带 App Sandbox entitlement，否则 PlugInKit 会直接拒绝：
#    "rejecting; Ignoring mis-configured plugin at [...appex]: plug-ins must be sandboxed"
#    ExtensionKit 还会再查一次 "Extension is not entitled to run in the App Sandbox"。
codesign --force --sign - --timestamp=none \
  --entitlements "${MACOS_DIR}/Resources/DayBarWidget.entitlements" "${WIDGET}" 2>&1 | sed 's/^/  /' \
  || die "小组件扩展签名失败"

# 3) 最后签外层 app（不带 --deep，嵌套代码的签名保持上面签好的状态）
#    --options runtime = hardened runtime：禁掉 DYLD 注入、开启库校验，
#    是 App Store 分发的最低要求。配合 DayBar.entitlements 里的
#    disable-library-validation，ad-hoc 签名的小组件才能正常加载。
codesign --force --sign - --timestamp=none \
  --entitlements "${MACOS_DIR}/Resources/DayBar.entitlements" \
  --options runtime "${APP}" 2>&1 | sed 's/^/  /' \
  || die "主程序签名失败"

say "注册到 LaunchServices"
LSREG="/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister"
[ -x "${LSREG}" ] && "${LSREG}" -f "${APP}" 2>/dev/null || true

# ⚠️ 这里**不再**删除 Saved Application State。
# 以前每次构建都 `rm -rf ~/Library/Saved Application State/top.daybar.app.savedState`，
# 为的是绕开「系统尝试恢复一个已经不存在的场景 → 新版一个窗口都开不出来」。
# 那是在拿用户的数据当临时文件使——构建脚本没这个权力。
# 现在改成根上不写窗口状态（见 AppMain 的 NSQuitAlwaysKeepsWindows），
# 没有陈旧状态可恢复，也就不需要删。

# ── 10. 校验 ─────────────────────────────────────────────────────
say "校验"
codesign --verify --deep --strict --verbose=2 "${APP}" 2>&1 | sed 's/^/  /' \
  || die "签名校验没过"
plutil -lint "${APP}/Contents/Info.plist" "${WIDGET}/Contents/Info.plist" | sed 's/^/  /' \
  || die "Info.plist 不合法"

say "完成：${APP}"
du -sh "${APP}" | sed 's/^/  体积 /'
