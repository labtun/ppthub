# 服务端 debug 快速启动：编译到 ppt-server\bin\ppt-server-dev.exe 后前台运行。
# 前端开发时请在另一个终端运行 scripts\manager\dev.ps1，然后访问 http://127.0.0.1:5173/。
[CmdletBinding()]
param(
    [string]$Addr = ":8080",
    [string]$Data = "./data",
    [string]$WebDir = "",
    [switch]$SyncWeb,
    [switch]$NoBuild
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "go" "请安装 Go 1.25+ 并加入 PATH。"

$port = Get-PortFromAddr $Addr
if (Test-PortInUse $port) {
    $owner = Get-PortOwnerPid $port
    Fail "端口 $port 已被 PID $owner（$(Get-ProcNameSafe $owner)）占用。可先运行 scripts\server\stop.ps1，或用 -Addr 指定其他端口。"
}

if ($SyncWeb) {
    & (Join-Path $PSScriptRoot "..\manager\publish.ps1")
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$binDir = Join-Path $ServerDir "bin"
New-Item -ItemType Directory -Force -Path $binDir | Out-Null
$exe = Join-Path $binDir "ppt-server-dev.exe"

if (-not $NoBuild) {
    Write-Step "编译服务端 debug 版本"
    Push-Location $ServerDir
    try {
        & go build -o $exe .
        if ($LASTEXITCODE -ne 0) { Fail "go build 失败" }
    } finally {
        Pop-Location
    }
}

if (-not (Test-Path $exe)) {
    Fail "未找到 $exe，请先运行 scripts\server\build.ps1"
}

Write-Step "启动服务端 debug 版本（Ctrl+C 退出）"
Write-Ok "地址     http://127.0.0.1:$port/"
Write-Ok "数据目录 $(Join-Path $ServerDir $Data)"
if ($WebDir) { Write-Ok "页面目录 $WebDir" }

$argList = @("-addr", $Addr, "-data", $Data)
if ($WebDir) { $argList += @("-web-dir", $WebDir) }

Push-Location $ServerDir
try {
    & $exe @argList
} finally {
    Pop-Location
}

exit $LASTEXITCODE
