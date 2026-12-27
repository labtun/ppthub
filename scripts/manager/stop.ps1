# 停止后台管理端（dev 或 preview）。也会按端口识别手动启动的 vite 进程。
[CmdletBinding()]
param(
    [ValidateSet("dev", "preview")]
    [string]$Mode = "dev",
    [int]$Port = 0
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

if ($Port -le 0) {
    if ($Mode -eq "dev") { $Port = 5173 } else { $Port = 4173 }
}

$runDir = Get-RunDir "manager"
$pidFile = Join-Path $runDir "manager.pid"
$stopped = $false

$target = Read-PidFile $pidFile
if (Test-Alive $target) {
    Write-Step "停止管理端 PID $target"
    Stop-Tree $target
    $stopped = $true
}
Remove-Item $pidFile -Force -ErrorAction SilentlyContinue

$otherOwner = 0
$owner = Get-PortOwnerPid $Port
if ($owner -gt 0) {
    $name = Get-ProcNameSafe $owner
    $cmd = Get-ProcCommandLine $owner
    if ($name -eq "node" -and ($cmd -like "*vite*" -or $cmd -like "*$ManagerDir*")) {
        Write-Step "停止占用端口 $Port 的管理端 PID $owner"
        Stop-Tree $owner
        $stopped = $true
    } else {
        $otherOwner = $owner
        Write-Warn "端口 $Port 被其他进程占用：PID $owner（$name），未处理"
    }
}

if (-not $stopped) {
    if ($otherOwner -gt 0) {
        Fail "端口 $Port 被 PID $otherOwner 占用，但该进程不是本项目管理端"
    }
    Write-Ok "未发现运行中的管理端"
    exit 0
}

if (Wait-PortFree $Port 8) {
    Write-Ok "管理端已停止"
    exit 0
}

Fail "管理端进程已结束，但端口 $Port 仍被占用"
