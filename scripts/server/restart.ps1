# 重启服务端：先停止，再按相同参数后台启动。
[CmdletBinding()]
param(
    [string]$Addr = ":8080",
    [string]$Data = "./data",
    [string]$WebDir = "",
    [switch]$DebugBuild,
    [int]$TimeoutSec = 20
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

& (Join-Path $PSScriptRoot "stop.ps1") -Addr $Addr
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$startArgs = @{
    Addr       = $Addr
    Data       = $Data
    TimeoutSec = $TimeoutSec
}
if ($WebDir) { $startArgs.WebDir = $WebDir }
if ($DebugBuild) { $startArgs.DebugBuild = $true }

& (Join-Path $PSScriptRoot "start.ps1") @startArgs
exit $LASTEXITCODE
