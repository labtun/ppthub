# 重启客户端：停止后按相同变体重新启动。
[CmdletBinding()]
param(
    [ValidateSet("framework", "self-contained", "debug")]
    [string]$Variant = "framework",
    [switch]$Wait
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

& (Join-Path $PSScriptRoot "stop.ps1")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Start-Sleep -Milliseconds 500

& (Join-Path $PSScriptRoot "start.ps1") -Variant $Variant -Wait:$Wait
exit $LASTEXITCODE
