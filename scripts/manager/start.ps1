# 后台启动管理端。默认 dev 模式（vite dev + 热更新 + /api 代理）；
# -Mode preview 使用已构建的 dist 做静态预览。PID 与日志写入 scripts\.run\manager\。
[CmdletBinding()]
param(
    [ValidateSet("dev", "preview")]
    [string]$Mode = "dev",
    [int]$Port = 0,
    [int]$TimeoutSec = 30
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "node" "请安装 Node.js 20+ 并加入 PATH。"

if ($Port -le 0) {
    if ($Mode -eq "dev") { $Port = 5173 } else { $Port = 4173 }
}

$vite = Join-Path $ManagerDir "node_modules\vite\bin\vite.js"
if (-not (Test-Path $vite)) {
    Fail "未安装前端依赖，请先运行 scripts\manager\dev.ps1 或 build.ps1（或手动 npm install）"
}
if ($Mode -eq "preview" -and -not (Test-Path (Join-Path $ManagerDir "dist\index.html"))) {
    Fail "未找到构建产物，请先运行 scripts\manager\build.ps1 或 publish.ps1"
}

$runDir = Get-RunDir "manager"
$pidFile = Join-Path $runDir "manager.pid"
$outLog = Join-Path $runDir "manager.out.log"
$errLog = Join-Path $runDir "manager.err.log"

$existing = Read-PidFile $pidFile
if (Test-Alive $existing) {
    Write-Warn "管理端已在运行（PID $existing）。如需重启请运行 scripts\manager\restart.ps1"
    exit 0
}
Remove-Item $pidFile -Force -ErrorAction SilentlyContinue

if (Test-PortInUse $Port) {
    $owner = Get-PortOwnerPid $Port
    Fail "端口 $Port 已被 PID $owner（$(Get-ProcNameSafe $owner)）占用。可先运行 scripts\manager\stop.ps1，或修改 -Port。"
}

$argLine = Quote-Arg $vite
if ($Mode -eq "preview") { $argLine += " preview" }
$argLine += " --host 127.0.0.1 --port $Port --strictPort"

Write-Step "启动管理端（$Mode 模式）"
$proc = Start-Background -FilePath "node" -ArgumentList $argLine -WorkingDirectory $ManagerDir `
    -StdOutPath $outLog -StdErrPath $errLog
Save-PidFile $pidFile $proc.Id

$url = "http://127.0.0.1:$Port/"
if (-not (Wait-Http $url $TimeoutSec)) {
    Stop-Tree $proc.Id
    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
    Write-Fail "管理端在 ${TimeoutSec} 秒内未响应 $url"
    Write-Fail "输出日志："
    Show-LogTail $outLog 30
    Write-Fail "错误日志："
    Show-LogTail $errLog 30
    exit 1
}

Write-Ok "已启动，PID $($proc.Id)"
Write-Ok "地址 $url"
Write-Ok "日志 $outLog"
if ($Mode -eq "dev") {
    Write-Ok "API 代理 http://127.0.0.1:8080（见 vite.config.js）"
}
exit 0
