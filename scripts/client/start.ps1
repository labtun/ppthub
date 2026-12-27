# 启动已打包的客户端。
#   -Variant framework         dist\client\PptClient.exe（需 .NET 9 Desktop Runtime）
#   -Variant self-contained   dist\client-self-contained\PptClient.exe（自带运行时）
#   -Variant debug            ppt-client\PptClient\bin\Debug\net9.0-windows\PptClient.exe
[CmdletBinding()]
param(
    [ValidateSet("framework", "self-contained", "debug")]
    [string]$Variant = "framework",
    [switch]$Wait
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

switch ($Variant) {
    "framework" {
        $exe = Join-Path $DistDir "client\PptClient.exe"
        $hint = "scripts\client\publish.ps1"
    }
    "self-contained" {
        $exe = Join-Path $DistDir "client-self-contained\PptClient.exe"
        $hint = "scripts\client\publish.ps1"
    }
    "debug" {
        $exe = Join-Path $ClientDir "PptClient\bin\Debug\net9.0-windows\PptClient.exe"
        $hint = "scripts\client\dev.ps1 或 scripts\client\build.ps1"
    }
}

if (-not (Test-Path $exe)) {
    Fail "未找到 $exe，请先运行 $hint"
}

$running = @(Get-Process -Name "PptClient" -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    Write-Warn "客户端已在运行（PID $($running[0].Id)）。如需重启请运行 scripts\client\restart.ps1"
    exit 0
}

$stopFlag = Join-Path $env:LOCALAPPDATA "PptClient\stop.flag"
if (Test-Path $stopFlag) { Remove-Item $stopFlag -Force }

Write-Step "启动客户端（$Variant）"
$proc = Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe) -PassThru
Write-Ok "已启动，PID $($proc.Id)"
Write-Ok "日志目录 $(Join-Path $env:LOCALAPPDATA "PptClient\logs")"

if ($Wait) {
    $proc.WaitForExit()
    Write-Ok "客户端已退出，退出码 $($proc.ExitCode)"
}

exit 0
