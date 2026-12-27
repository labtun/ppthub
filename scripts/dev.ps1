# 一键启动前端 + 后端（开发模式）：管理端是纯静态页面，构建后内嵌进 Go 服务端，
# 只需一个服务端进程，访问 http://127.0.0.1:8080/ 即可，无需另外启动前端。
# 需要前端热更新（Vite HMR）时，仍可分开运行 scripts\server\dev.ps1 与 scripts\manager\dev.ps1。
[CmdletBinding()]
param(
    [string]$Addr = ":8080",
    [string]$Data = "./data",
    [switch]$Background,
    [switch]$NoWebBuild,
    [switch]$NoBuild
)

. (Join-Path $PSScriptRoot "common\common.ps1")

if (-not $NoWebBuild) {
    Write-Step "构建管理端并同步到服务端内嵌目录"
    & (Join-Path $PSScriptRoot "manager\publish.ps1") -NoZip
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if ($Background) {
    if (-not $NoBuild) {
        & (Join-Path $PSScriptRoot "server\build.ps1")
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    & (Join-Path $PSScriptRoot "server\start.ps1") -DebugBuild -Addr $Addr -Data $Data
    exit $LASTEXITCODE
}

Write-Step "启动服务端（前端页面由服务端内嵌提供，Ctrl+C 退出）"
& (Join-Path $PSScriptRoot "server\dev.ps1") -Addr $Addr -Data $Data -NoBuild:$NoBuild
exit $LASTEXITCODE
