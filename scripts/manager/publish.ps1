# 管理端 release 打包：构建后同步到 ppt-server\web\dist（Go 内嵌资源目录），
# 并生成 dist\ppt-manager-web.zip。加 -NoZip 可跳过压缩包。
[CmdletBinding()]
param(
    [switch]$NoZip
)

. (Join-Path $PSScriptRoot "..\common\common.ps1")

& (Join-Path $PSScriptRoot "build.ps1")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$src = Join-Path $ManagerDir "dist"
$dst = Join-Path $ServerDir "web\dist"

Write-Step "同步到服务端内嵌目录"
if (Test-Path $dst) {
    Remove-Item $dst -Recurse -Force
}
Copy-Item -Path $src -Destination $dst -Recurse
Write-Ok "已同步 $dst"

if (-not $NoZip) {
    New-Item -ItemType Directory -Force -Path $DistDir | Out-Null
    $zip = Join-Path $DistDir "ppt-manager-web.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $src "*") -DestinationPath $zip -Force
    $zipSize = (Get-Item $zip).Length / 1MB
    Write-Ok ("压缩包 {0}（{1:N1} MB）" -f $zip, $zipSize)
}

Write-Warn "服务端需重新启动（或重新编译）后才会使用新的内嵌页面"
exit 0
