# 服务端 debug 构建：生成 ppt-server\bin\ppt-server-dev.exe。
[CmdletBinding()]
param(
    [string]$Output = ""
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "go" "请安装 Go 1.25+ 并加入 PATH。"

$binDir = Join-Path $ServerDir "bin"
New-Item -ItemType Directory -Force -Path $binDir | Out-Null
if (-not $Output) {
    $Output = Join-Path $binDir "ppt-server-dev.exe"
}

Write-Step "构建服务端 debug 版本"
Push-Location $ServerDir
try {
    & go build -o $Output .
    if ($LASTEXITCODE -ne 0) { Fail "go build 失败" }
} finally {
    Pop-Location
}

Write-Ok "产物 $Output"
exit 0
