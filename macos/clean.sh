#!/bin/bash
# 清理 macOS 版的构建产物。
#
# 用法：
#   bash macos/clean.sh          清理中间产物与旧版本安装包，保留最新的 DMG
#   bash macos/clean.sh --all    连最新的 DMG 一起清掉（dist/ 整个空掉）
#
# 为什么需要它：
#   dist/macos/DayBar.app 是打包用的**中间产物**，留在仓库里会被聚焦搜索索引到——
#   于是用户的机器上出现两个 DayBar（一个在 /Applications，一个在项目目录里），
#   搜出来两个、点错的那个还是旧版本，看着就像装了两份。
#   交付物只有一个：dist/DayBar-<版本>.dmg。

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST="${ROOT}/dist"

log()  { printf '\033[1;34m==>\033[0;1m %s\n' "$1"; }
warn() { printf '\033[1;33m[!]\033[0m %s\n' "$1" >&2; }

if [ ! -d "$DIST" ]; then
  log "dist/ 不存在，没什么可清的"
  exit 0
fi

# ── 1. 中间产物：打包用的 .app 与图标集 ──────────────────────────
if [ -d "${DIST}/macos" ]; then
  rm -rf "${DIST}/macos"
  log "已删除 dist/macos/（中间产物：DayBar.app、iconset）"
fi

# ── 2. 旧版本的安装包：只留最新的那个 ───────────────────────────
if [ "${1:-}" != "--all" ]; then
  LATEST="$(ls -1t "${DIST}"/DayBar-*.dmg 2>/dev/null | head -1 || true)"
  for f in "${DIST}"/DayBar-*.dmg; do
    [ -e "$f" ] || continue
    if [ "$f" != "$LATEST" ]; then
      rm -f "$f"
      log "已删除旧安装包 $(basename "$f")"
    fi
  done
  [ -n "$LATEST" ] && log "保留 $(basename "$LATEST")"
else
  rm -f "${DIST}"/DayBar-*.dmg
  log "已删除全部 DMG"
fi

# ── 3. 过期截图（早期版本的界面留档）────────────────────────────
if ls "${DIST}"/screenshot-*.png >/dev/null 2>&1; then
  rm -f "${DIST}"/screenshot-*.png
  log "已删除过期截图 dist/screenshot-*.png"
fi

log "清理完成，dist/ 现状："
ls -la "$DIST" | sed 's/^/  /'
