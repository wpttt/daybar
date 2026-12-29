#!/bin/bash
# DayBar macOS：打包 → 签名 → DMG 一条龙
#   macos/package-dmg.sh                     用 dist/macos/DayBar.app，ad-hoc 签名，产出 dist/DayBar-<版本>.dmg
#   macos/package-dmg.sh --build             先跑 macos/build.sh 再打包
#   macos/package-dmg.sh --identity "Developer ID Application: 名字 (TEAMID)"
#   macos/package-dmg.sh --notarize --keychain-profile daybar
#   macos/package-dmg.sh --no-sign           只打 DMG，不重签
#   macos/package-dmg.sh --allow-new-sdk     跳过「能不能发给 macOS 14/15/16」的检查（本机自测用）

set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SRC_APP="${SRC_APP:-$ROOT/dist/macos/DayBar.app}"
OUT_DIR="${OUT_DIR:-$ROOT/dist}"
VOL_NAME="${VOL_NAME:-DayBar}"
IDENTITY="${IDENTITY:--}"
NOTARY_PROFILE="${NOTARY_PROFILE:-daybar}"
DO_BUILD=0
DO_SIGN=1
DO_NOTARIZE=0
ALLOW_NEW_SDK=0

log()  { printf '\033[1;34m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[!]\033[0m %s\n' "$*" >&2; }
die()  { printf '\033[1;31m[x]\033[0m %s\n' "$*" >&2; exit 1; }
usage() { sed -n '2,8p' "$0"; }

while [ $# -gt 0 ]; do
  case "$1" in
    --build) DO_BUILD=1 ;;
    --no-sign) DO_SIGN=0 ;;
    --notarize) DO_NOTARIZE=1 ;;
    --allow-new-sdk) ALLOW_NEW_SDK=1 ;;
    --identity) IDENTITY="${2:-}"; shift ;;
    --keychain-profile) NOTARY_PROFILE="${2:-}"; shift ;;
    --app) SRC_APP="${2:-}"; shift ;;
    --out) OUT_DIR="${2:-}"; shift ;;
    -h|--help) usage; exit 0 ;;
    *) die "未知参数：$1（--help 看用法）" ;;
  esac
  shift
done

[ -n "$IDENTITY" ] || die "--identity 需要一个值（ad-hoc 用 -）"
[ -n "$SRC_APP" ] || die "--app 需要一个值"
[ -n "$OUT_DIR" ] || die "--out 需要一个值"

command -v hdiutil >/dev/null || die "缺少 hdiutil"
command -v codesign >/dev/null || die "缺少 codesign"
command -v ditto >/dev/null || die "缺少 ditto"

if [ "$DO_BUILD" -eq 1 ]; then
  [ -f "$ROOT/macos/build.sh" ] || die "找不到 macos/build.sh"
  log "执行 macos/build.sh"
  bash "$ROOT/macos/build.sh"
fi

[ -d "$SRC_APP" ] || die "找不到 App：$SRC_APP"
PLIST="$SRC_APP/Contents/Info.plist"
[ -f "$PLIST" ] || die "缺少 Info.plist"
BUNDLE_ID="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$PLIST" 2>/dev/null || true)"
VERSION="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$PLIST" 2>/dev/null || echo 0.0.0)"
[ -n "$BUNDLE_ID" ] || die "读不到 CFBundleIdentifier"

shopt -s nullglob
APPEXES=("$SRC_APP"/Contents/PlugIns/*.appex)
shopt -u nullglob
[ ${#APPEXES[@]} -gt 0 ] || die "Contents/PlugIns 下没有 .appex：桌面小组件不会被系统登记，先修打包流程"

for a in "${APPEXES[@]}"; do
  ep="$(/usr/libexec/PlistBuddy -c 'Print :NSExtension:NSExtensionPointIdentifier' "$a/Contents/Info.plist" 2>/dev/null || true)"
  [ "$ep" = "com.apple.widgetkit-extension" ] || die "$(basename "$a") 扩展点不是 com.apple.widgetkit-extension（当前：${ep:-无}）"
  wid="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$a/Contents/Info.plist" 2>/dev/null || true)"
  case "$wid" in "$BUNDLE_ID".*) ;; *) die "扩展 bundle id（${wid}）必须是宿主（${BUNDLE_ID}）的前缀延伸" ;; esac
done
log "产物检查通过：${BUNDLE_ID} ${VERSION}，内嵌扩展 ${#APPEXES[@]} 个"

# ── 发布前的适配性检查 ────────────────────────────────────────────
#
# 发布版必须**一套包适配所有受支持的 macOS**，两条同时成立：
#
#   1) 编译时的 SDK 够老（< 26）：二进制只引用老系统上就有的符号，
#      macOS 14/15/16 装上才能启动。用新 SDK 编的包在老系统上**直接闪退**。
#   2) SDK 标记 >= 26：最新一代 macOS（26/27）据此画 Liquid Glass 新外观，
#      装上去的那份就是「适配该系统的版本」，而不是退回老外观。
#
# 两条信息由 macos/build.sh 写在 .app 旁边的 build-info.txt 里。
# 查不到就当作不可发布 —— 出错的方向必须是「不发」，不是「发一个装不上的」。
BUILD_INFO="$(dirname "$SRC_APP")/build-info.txt"
if [ ! -f "$BUILD_INFO" ]; then
  if [ "$ALLOW_NEW_SDK" -eq 0 ]; then
    die "找不到 ${BUILD_INFO}，无法确认这个包能不能在 macOS 14/15/16 上启动。
     先用 macos/build.sh 构建（它会写 build-info.txt），或显式加 --allow-new-sdk 跳过检查。"
  fi
  warn "找不到 build-info.txt，跳过适配性检查（--allow-new-sdk）"
else
  COMPILED_SDK="$(awk -F= '/^compiled_sdk=/{print $2}' "$BUILD_INFO" | tail -1)"
  STAMPED_SDK="$(awk -F= '/^stamped_sdk=/{print $2}' "$BUILD_INFO" | tail -1)"
  DISTRIBUTABLE="$(awk -F= '/^distributable=/{print $2}' "$BUILD_INFO" | tail -1)"

  if [ "${DISTRIBUTABLE:-no}" != "yes" ] || awk -v a="${COMPILED_SDK:-99}" -v b="26" 'BEGIN{exit !(a+0 >= b+0)}'; then
    if [ "$ALLOW_NEW_SDK" -eq 0 ]; then
      die "这个包是用 SDK ${COMPILED_SDK:-未知} 编译的，引用了 macOS 14/15/16 上不存在的符号，
     装到那些系统上会直接起不来 —— 不能作为发布版。
     要出发布版：用 SDK < 26 的工具链编译（CI 的 macos-15 runner 是 SDK 15.5），
     或者直接用 CI 产出的 DayBar-macos-dmg artifact。
     确实只想在本机自测的话，加 --allow-new-sdk 跳过这个检查。"
    fi
    warn "编译 SDK=${COMPILED_SDK:-未知} >= 26，这个包在 macOS 14/15/16 上装完起不来（--allow-new-sdk 已跳过检查）"
  fi

  if awk -v a="${STAMPED_SDK:-0}" -v b="26" 'BEGIN{exit !(a+0 >= b+0)}'; then
    :
  else
    if [ "$ALLOW_NEW_SDK" -eq 0 ]; then
      die "SDK 标记是 ${STAMPED_SDK:-未知}（< 26），最新一代 macOS 会画**老外观**，
     装上去的不是「适配该系统的版本」。用 macos/build.sh 重新构建，它会把标记抬到 26.0。"
    fi
    warn "SDK 标记 ${STAMPED_SDK:-未知} < 26，最新一代 macOS 会画老外观（--allow-new-sdk 已跳过检查）"
  fi

  log "适配性检查通过：编译 SDK ${COMPILED_SDK}（可在 macOS 14/15/16 启动）、标记 ${STAMPED_SDK}（最新系统画新外观）"
fi

STAGE="$(mktemp -d "${TMPDIR:-/tmp}/daybar-dmg.XXXXXX")"
ENT_TMP="$(mktemp -d "${TMPDIR:-/tmp}/daybar-ent.XXXXXX")"
trap 'rm -rf "$STAGE" "$ENT_TMP"' EXIT

APP_NAME="$(basename "$SRC_APP")"
APP="$STAGE/$APP_NAME"
log "复制到暂存目录（不动 ${SRC_APP}）"
ditto "$SRC_APP" "$APP"

SIGN_ARGS=(--force --sign "$IDENTITY")
if [ "$IDENTITY" != "-" ]; then
  SIGN_ARGS+=(--options runtime --timestamp)
fi

sign_bundle() {
  target="$1"
  if codesign "${SIGN_ARGS[@]}" --preserve-metadata=entitlements,requirements,flags "$target" 2>/dev/null; then
    return 0
  fi
  ent="$ENT_TMP/$(basename "$target").entitlements.plist"
  if codesign -d --entitlements - --xml "$target" >"$ent" 2>/dev/null && [ -s "$ent" ]; then
    codesign "${SIGN_ARGS[@]}" --entitlements "$ent" "$target"
  else
    codesign "${SIGN_ARGS[@]}" "$target"
  fi
}

if [ "$DO_SIGN" -eq 1 ]; then
  for a in "$APP"/Contents/PlugIns/*.appex; do
    log "签名扩展 $(basename "$a")"
    sign_bundle "$a"
  done
  log "签名宿主 $APP_NAME"
  sign_bundle "$APP"
fi

log "校验签名"
codesign --verify --deep --strict --verbose=2 "$APP" || die "签名校验失败"
codesign -dv "$APP" 2>&1 | sed -n '1,12p'
if spctl -a -t exec -vv "$APP" >/dev/null 2>&1; then
  log "Gatekeeper 放行"
else
  warn "spctl 未放行（ad-hoc 签名必然如此）；发给别人需要 Developer ID + 公证"
fi

mkdir -p "$OUT_DIR"
DMG="$OUT_DIR/DayBar-$VERSION.dmg"
rm -f "$DMG"
ln -s /Applications "$STAGE/Applications"
log "生成 DMG：$DMG"
hdiutil create -srcfolder "$STAGE" -volname "$VOL_NAME" -fs HFS+ -format UDZO "$DMG"
hdiutil verify "$DMG" >/dev/null || die "DMG 校验失败"

if [ "$DO_NOTARIZE" -eq 1 ]; then
  [ "$IDENTITY" != "-" ] || die "公证需要 Developer ID 身份，不能用 ad-hoc"
  log "提交公证（profile：${NOTARY_PROFILE}）"
  xcrun notarytool submit "$DMG" --keychain-profile "$NOTARY_PROFILE" --wait || die "公证失败"
  xcrun stapler staple "$DMG" || die "staple 失败"
fi

log "完成"
ls -lh "$DMG"
printf '\n安装：双击 %s，把 DayBar 拖进 Applications。\n首次启动后右键桌面 → 编辑小组件 → 搜 DayBar，手动拖到桌面（系统不允许 App 自动摆放小组件）。\n' "$(basename "$DMG")"

# ── 收尾：把中间产物清掉 ────────────────────────────────────────
# dist/macos/DayBar.app 是打包用的中间产物。留着它会被聚焦搜索索引到，
# 于是用户的机器上出现两个 DayBar（/Applications 一个、项目目录里一个），
# 搜出来两个、点错的那个还是旧版本，看着就像装了两份。
# 交付物只有一个：dist/DayBar-<版本>.dmg。
if [ "${KEEP_APP:-0}" != "1" ]; then
  rm -rf "$SRC_APP"
  # 连空的 dist/macos/ 一起收掉，别留个空壳目录。
  rmdir "$(dirname "$SRC_APP")" 2>/dev/null || true
  log "已清理中间产物 $(basename "$SRC_APP")（KEEP_APP=1 可保留）"
else
  log "KEEP_APP=1：保留 $(basename "$SRC_APP")"
fi

# 旧版本安装包也清掉，dist/ 里只留当前这个。
for old in "$OUT_DIR"/DayBar-*.dmg; do
  [ -e "$old" ] || continue
  [ "$old" = "$DMG" ] && continue
  rm -f "$old"
  log "已删除旧安装包 $(basename "$old")"
done
