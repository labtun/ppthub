# 客户端 release 打包：复用 ppt-client\scripts\publish.ps1。
# 一次生成框架依赖版与自包含版，并在仓库根目录 dist\ 下生成 zip。
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "dotnet" "请安装 .NET 9 SDK 并加入 PATH。"

$target = Join-Path $ClientDir "scripts\publish.ps1"
Write-Step "打包客户端（框架依赖 + 自包含）"
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $target
if ($LASTEXITCODE -ne 0) {
    Fail "客户端打包失败（退出码 $LASTEXITCODE）"
}

Write-Ok "产物目录 $DistDir"
exit 0
