# 管理端 debug 快速启动：npm install（按需）+ vite dev，前台运行，支持热更新。
# API 请求由 vite.config.js 代理到 http://127.0.0.1:8080。
[CmdletBinding()]
param(
    [int]$Port = 5173,
    [switch]$NoInstall
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "node" "请安装 Node.js 20+ 并加入 PATH。"
Assert-Command "npm.cmd" "请安装 Node.js 20+ 并加入 PATH。"

$vite = Join-Path $ManagerDir "node_modules\vite\bin\vite.js"
if (-not (Test-Path $vite)) {
    if ($NoInstall) {
        Fail "未安装前端依赖，请先运行 scripts\manager\dev.ps1 或 build.ps1，或手动执行 npm install"
    }
    Write-Step "安装管理端依赖"
    Push-Location $ManagerDir
    try {
        & npm.cmd install
        if ($LASTEXITCODE -ne 0) { Fail "npm install 失败" }
    } finally {
        Pop-Location
    }
}

if (Test-PortInUse $Port) {
    $owner = Get-PortOwnerPid $Port
    Fail "端口 $Port 已被 PID $owner（$(Get-ProcNameSafe $owner)）占用。可先运行 scripts\manager\stop.ps1，或用 -Port 指定其他端口。"
}

Write-Step "启动管理端开发服务器（Ctrl+C 退出）"
Write-Ok "地址     http://127.0.0.1:$Port/"
Write-Ok "API 代理 http://127.0.0.1:8080（见 vite.config.js）"

Push-Location $ManagerDir
try {
    & npm.cmd run dev -- --host 127.0.0.1 --port $Port --strictPort
} finally {
    Pop-Location
}

exit $LASTEXITCODE
