# 客户端 debug 快速启动：编译解决方案后运行 PptClient.exe。
#   -Diagnostics  只运行诊断（不启动界面），可配合 -Register
#   -Wait         等待客户端退出后返回
# 注意：Debug 输出目录中不带 PptClient.Watchdog.exe，因此不会启动守护进程，适合调界面。
[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$NoBuild,
    [switch]$Diagnostics,
    [switch]$Register,
    [switch]$Wait
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "dotnet" "请安装 .NET 9 SDK 并加入 PATH。"

if (-not $NoBuild) {
    Write-Step "编译客户端解决方案（$Configuration）"
    & dotnet build (Join-Path $ClientDir "PptClient.sln") -c $Configuration
    if ($LASTEXITCODE -ne 0) { Fail "dotnet build 失败" }
}

$exe = Join-Path $ClientDir "PptClient\bin\$Configuration\net9.0-windows\PptClient.exe"
if (-not (Test-Path $exe)) {
    Fail "未找到 $exe，请先运行 scripts\client\build.ps1 -Configuration $Configuration"
}

if ($Diagnostics) {
    $diagArgs = @("--diagnostics")
    if ($Register) { $diagArgs += "--register" }
    Write-Step "运行客户端诊断"
    & $exe @diagArgs
    exit $LASTEXITCODE
}

$running = @(Get-Process -Name "PptClient" -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    Write-Warn "客户端已在运行（PID $($running[0].Id)），新实例会因互斥锁直接退出"
    Write-Warn "需要重启请运行 scripts\client\restart.ps1，或先运行 scripts\client\stop.ps1"
    exit 0
}

$stopFlag = Join-Path $env:LOCALAPPDATA "PptClient\stop.flag"
if (Test-Path $stopFlag) { Remove-Item $stopFlag -Force }

Write-Step "启动客户端（$Configuration）"
$proc = Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe) -PassThru
Write-Ok "已启动，PID $($proc.Id)"
Write-Ok "配置目录 $(Join-Path $env:LOCALAPPDATA "PptClient")"
Write-Ok "日志目录 $(Join-Path $env:LOCALAPPDATA "PptClient\logs")"

$watchdog = Join-Path (Split-Path -Parent $exe) "PptClient.Watchdog.exe"
if (-not (Test-Path $watchdog)) {
    Write-Warn "同目录没有 PptClient.Watchdog.exe，本次运行不会启动守护进程（适合调试界面）"
}

if ($Wait) {
    $proc.WaitForExit()
    Write-Ok "客户端已退出，退出码 $($proc.ExitCode)"
}

exit 0
