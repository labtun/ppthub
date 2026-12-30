#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
MANAGER="$ROOT/../ppt-manager"

echo "==> 构建管理端"
cd "$MANAGER"
if [ ! -d node_modules ]; then
  npm install
fi
npm run build

echo "==> 复制管理端静态资源"
rm -rf "$ROOT/web/dist"
cp -r "$MANAGER/dist" "$ROOT/web/dist"

echo "==> 交叉编译服务端"
cd "$ROOT"
mkdir -p dist
export CGO_ENABLED=0
build() {
  local goos="$1" goarch="$2" goarm="${3:-}" out="$4"
  echo "    $goos/$goarch$goarm -> $out"
  if [ -n "$goarm" ]; then
    GOOS="$goos" GOARCH="$goarch" GOARM="$goarm" go build -trimpath -ldflags "-s -w" -o "$out" .
  else
    GOOS="$goos" GOARCH="$goarch" go build -trimpath -ldflags "-s -w" -o "$out" .
  fi
}
build linux amd64 "" dist/ppt-server-linux-amd64
build linux arm64 "" dist/ppt-server-linux-arm64
build linux arm 7 dist/ppt-server-linux-armv7
build windows amd64 "" dist/ppt-server-windows-amd64.exe

echo "==> 生成服务端压缩包"
# 压缩包统一输出到仓库根目录 dist，与管理端、客户端打包产物放在一起。
RELEASE="$ROOT/../dist"
mkdir -p "$RELEASE"
zip_one() {
  local src="$1" arc="$2" out="$RELEASE/$3.zip"
  rm -f "$out"
  if command -v zip >/dev/null 2>&1; then
    zip -jq "$out" "$src"
  elif command -v python3 >/dev/null 2>&1 || command -v python >/dev/null 2>&1; then
    local py; py="$(command -v python3 || command -v python)"
    "$py" -c 'import sys, zipfile; z = zipfile.ZipFile(sys.argv[1], "w", zipfile.ZIP_DEFLATED); z.write(sys.argv[2], sys.argv[3]); z.close()' "$out" "$src" "$arc"
  else
    echo "    ! 未找到 zip 或 python，跳过 $out"
    return 0
  fi
  echo "    $out"
}
zip_one dist/ppt-server-linux-amd64 ppt-server-linux-amd64 ppt-server-linux-amd64
zip_one dist/ppt-server-linux-arm64 ppt-server-linux-arm64 ppt-server-linux-arm64
zip_one dist/ppt-server-linux-armv7 ppt-server-linux-armv7 ppt-server-linux-armv7
zip_one dist/ppt-server-windows-amd64.exe ppt-server-windows-amd64.exe ppt-server-windows-amd64

echo "==> 更新解压目录"
mkdir -p "$RELEASE/ppt-server-linux-amd64"
cp -f "$ROOT/dist/ppt-server-linux-amd64" "$RELEASE/ppt-server-linux-amd64/ppt-server-linux-amd64"

echo "==> 完成，产物在 $ROOT/dist 与 $RELEASE"
ls -lh "$ROOT/dist"
