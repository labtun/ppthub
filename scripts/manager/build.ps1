# 管理端构建：产出 ppt-manager\dist。
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot "..\common\common.ps1")

Assert-Command "node" "请安装 Node.js 20+ 并加入 PATH。"
Assert-Command "npm.cmd" "请安装 Node.js 20+ 并加入 PATH。"

$vite = Join-Path $ManagerDir "node_modules\vite\bin\vite.js"
if (-not (Test-Path $vite)) {
    Write-Step "安装管理端依赖"
    Push-Location $ManagerDir
    try {
        & npm.cmd install
        if ($LASTEXITCODE -ne 0) { Fail "npm install 失败" }
    } finally {
        Pop-Location
    }
}

Write-Step "构建管理端"
Push-Location $ManagerDir
try {
    & npm.cmd run build
    if ($LASTEXITCODE -ne 0) { Fail "npm run build 失败" }
} finally {
    Pop-Location
}

$dist = Join-Path $ManagerDir "dist"
if (-not (Test-Path (Join-Path $dist "index.html"))) {
    Fail "构建产物不完整：未找到 $dist\index.html"
}

Write-Ok "产物 $dist"
exit 0
