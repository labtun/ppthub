# 后台启动已构建的服务端。默认使用 release 产物；-Debug 使用 bin\ppt-server-dev.exe。
# PID 与日志写入 scripts\.run\server\。
[CmdletBinding()]
param(
    [string]$Addr = ":8080",
    [string]$Data = "./data",
    [string]$WebDir = "",
    [switch]$DebugBuild,
    [int]$TimeoutSec = 20
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

$port = Get-PortFromAddr $Addr
$runDir = Get-RunDir "server"
$pidFile = Join-Path $runDir "server.pid"
$outLog = Join-Path $runDir "server.out.log"
$errLog = Join-Path $runDir "server.err.log"

$existing = Read-PidFile $pidFile
if (Test-Alive $existing) {
    Write-Warn "服务端已在运行（PID $existing）。如需重启请运行 scripts\server\restart.ps1"
    exit 0
}
Remove-Item $pidFile -Force -ErrorAction SilentlyContinue

if (Test-PortInUse $port) {
    $owner = Get-PortOwnerPid $port
    Fail "端口 $port 已被 PID $owner（$(Get-ProcNameSafe $owner)）占用。可先运行 scripts\server\stop.ps1，或修改 -Addr。"
}

if ($DebugBuild) {
    $exe = Join-Path $ServerDir "bin\ppt-server-dev.exe"
    if (-not (Test-Path $exe)) {
        Fail "未找到 debug 构建 $exe，请先运行 scripts\server\build.ps1"
    }
} else {
    $exe = Join-Path $ServerDir "dist\ppt-server-windows-amd64.exe"
    if (-not (Test-Path $exe)) {
        Fail "未找到 release 产物 $exe，请先运行 scripts\server\publish.ps1"
    }
}

$argLine = "-addr " + (Quote-Arg $Addr) + " -data " + (Quote-Arg $Data)
if ($WebDir) { $argLine += " -web-dir " + (Quote-Arg $WebDir) }

Write-Step "启动服务端（$exe）"
$proc = Start-Background -FilePath $exe -ArgumentList $argLine -WorkingDirectory $ServerDir `
    -StdOutPath $outLog -StdErrPath $errLog
Save-PidFile $pidFile $proc.Id

$url = "http://127.0.0.1:$port/"
if (-not (Wait-Http $url $TimeoutSec)) {
    Stop-Tree $proc.Id
    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
    Write-Fail "服务端在 ${TimeoutSec} 秒内未响应 $url"
    Write-Fail "输出日志："
    Show-LogTail $outLog 30
    Write-Fail "错误日志："
    Show-LogTail $errLog 30
    exit 1
}

Write-Ok "已启动，PID $($proc.Id)"
Write-Ok "地址 $url"
Write-Ok "日志 $outLog"
exit 0
