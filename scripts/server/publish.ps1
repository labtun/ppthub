# 服务端 release 打包：复用 ppt-server\scripts\build.ps1
# 该流程会先构建管理端并复制到 web\dist，再交叉编译 Windows / Linux 产物。
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "go" "请安装 Go 1.25+ 并加入 PATH。"
Assert-Command "npm.cmd" "请安装 Node.js 20+ 并加入 PATH。"

$target = Join-Path $ServerDir "scripts\build.ps1"
Write-Step "打包服务端（含管理端，交叉编译 Windows / Linux）"
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $target
if ($LASTEXITCODE -ne 0) {
    Fail "服务端打包失败（退出码 $LASTEXITCODE）"
}

Write-Ok "产物目录 $(Join-Path $ServerDir "dist")"
exit 0
