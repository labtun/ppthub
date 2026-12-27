# 重启后台管理端（dev 或 preview）。
[CmdletBinding()]
param(
    [ValidateSet("dev", "preview")]
    [string]$Mode = "dev",
    [int]$Port = 0,
    [int]$TimeoutSec = 30
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

$stopArgs = @{ Mode = $Mode }
if ($Port -gt 0) { $stopArgs.Port = $Port }

& (Join-Path $PSScriptRoot "stop.ps1") @stopArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$startArgs = @{ Mode = $Mode; TimeoutSec = $TimeoutSec }
if ($Port -gt 0) { $startArgs.Port = $Port }

& (Join-Path $PSScriptRoot "start.ps1") @startArgs
exit $LASTEXITCODE
