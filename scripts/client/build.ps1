# 客户端本地构建：编译 PptClient.sln（默认 Debug）。
[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "dotnet" "请安装 .NET 9 SDK 并加入 PATH。"

Write-Step "编译客户端解决方案（$Configuration）"
& dotnet build (Join-Path $ClientDir "PptClient.sln") -c $Configuration
if ($LASTEXITCODE -ne 0) { Fail "dotnet build 失败" }

Write-Ok "输出目录 ppt-client\*\bin\$Configuration\net9.0-windows\"
exit 0
