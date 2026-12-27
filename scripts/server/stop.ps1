# 停止由 scripts\server\start.ps1 启动的服务端；也会按端口识别手工启动的服务端进程。
[CmdletBinding()]
param(
    [string]$Addr = ":8080"
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

$port = Get-PortFromAddr $Addr
$runDir = Get-RunDir "server"
$pidFile = Join-Path $runDir "server.pid"
$stopped = $false

$target = Read-PidFile $pidFile
if (Test-Alive $target) {
    Write-Step "停止服务端 PID $target"
    Stop-Tree $target
    $stopped = $true
}
Remove-Item $pidFile -Force -ErrorAction SilentlyContinue

$otherOwner = 0
$owner = Get-PortOwnerPid $port
if ($owner -gt 0) {
    $name = Get-ProcNameSafe $owner
    if ($name -like "ppt-server*") {
        Write-Step "停止占用端口 $port 的服务端 PID $owner（$name）"
        Stop-Tree $owner
        $stopped = $true
    } else {
        $otherOwner = $owner
        Write-Warn "端口 $port 被其他进程占用：PID $owner（$name），未处理"
    }
}

if (-not $stopped) {
    if ($otherOwner -gt 0) {
        Fail "端口 $port 被 PID $otherOwner 占用，但该进程不是服务端"
    }
    Write-Ok "未发现运行中的服务端"
    exit 0
}

if (Wait-PortFree $port 8) {
    Write-Ok "服务端已停止"
    exit 0
}

Fail "服务端进程已结束，但端口 $port 仍被占用"
