# 停止本机所有 PptClient / PptClient.Watchdog 进程。
# 先写入 stop.flag，确保守护进程不会在退出后把客户端重新拉起。
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot "..\common\common.ps1")

$clientDir = Join-Path $env:LOCALAPPDATA "PptClient"
New-Item -ItemType Directory -Force -Path $clientDir | Out-Null
$stopFlag = Join-Path $clientDir "stop.flag"
Set-Content -Path $stopFlag -Value "quit" -Encoding ASCII

$taskkill = Join-Path $env:SystemRoot "System32\taskkill.exe"
$stopped = $false

# 先停守护进程，避免主进程退出后被立即拉起。
$watchdogs = @(Get-Process -Name "PptClient.Watchdog" -ErrorAction SilentlyContinue)
if ($watchdogs.Count -gt 0) {
    Write-Step "停止守护进程 PptClient.Watchdog（PID $($watchdogs.Id -join ', ')）"
    $oldPref = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    & $taskkill /IM "PptClient.Watchdog.exe" /F /T 2>$null | Out-Null
    $ErrorActionPreference = $oldPref
    $stopped = $true
}

$mains = @(Get-Process -Name "PptClient" -ErrorAction SilentlyContinue)
if ($mains.Count -gt 0) {
    Write-Step "停止客户端 PptClient（PID $($mains.Id -join ', ')）"
    $oldPref = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    & $taskkill /IM "PptClient.exe" /F /T 2>$null | Out-Null
    $ErrorActionPreference = $oldPref
    $stopped = $true
}

if (-not $stopped) {
    Write-Ok "未发现运行中的客户端"
    exit 0
}

$deadline = (Get-Date).AddSeconds(8)
do {
    $left = @(Get-Process -Name "PptClient", "PptClient.Watchdog" -ErrorAction SilentlyContinue)
    if ($left.Count -eq 0) { break }
    Start-Sleep -Milliseconds 300
} while ((Get-Date) -lt $deadline)

$left = @(Get-Process -Name "PptClient", "PptClient.Watchdog" -ErrorAction SilentlyContinue)
if ($left.Count -gt 0) {
    Fail "仍有客户端进程未退出（PID $($left.Id -join ', ')），可能需要管理员权限"
}

Write-Ok "客户端已停止（stop.flag 已写入，守护进程不会自动拉起）"
exit 0
