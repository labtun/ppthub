$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $PSScriptRoot
$Manager = Join-Path $Root "..\ppt-manager"

Write-Host "==> Building manager"
Push-Location $Manager
if (-not (Test-Path "node_modules")) { npm install }
npm run build
Pop-Location

Write-Host "==> Copying manager assets"
$WebDist = Join-Path $Root "web\dist"
if (Test-Path $WebDist) { Remove-Item $WebDist -Recurse -Force }
Copy-Item (Join-Path $Manager "dist") $WebDist -Recurse

Write-Host "==> Cross compiling server"
$Dist = Join-Path $Root "dist"
New-Item -ItemType Directory -Force -Path $Dist | Out-Null
$env:CGO_ENABLED = "0"

$targets = @(
    @{ OS = "linux"; Arch = "amd64"; Arm = ""; Out = "ppt-server-linux-amd64" },
    @{ OS = "linux"; Arch = "arm64"; Arm = ""; Out = "ppt-server-linux-arm64" },
    @{ OS = "linux"; Arch = "arm"; Arm = "7"; Out = "ppt-server-linux-armv7" },
    @{ OS = "windows"; Arch = "amd64"; Arm = ""; Out = "ppt-server-windows-amd64.exe" }
)

Push-Location $Root
foreach ($t in $targets) {
    Write-Host "    $($t.OS)/$($t.Arch)$($t.Arm) -> $($t.Out)"
    $env:GOOS = $t.OS
    $env:GOARCH = $t.Arch
    if ($t.Arm) { $env:GOARM = $t.Arm } else { Remove-Item Env:GOARM -ErrorAction SilentlyContinue }
    go build -trimpath -ldflags "-s -w" -o (Join-Path $Dist $t.Out) .
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $($t.Out)" }
}
Pop-Location

Write-Host "==> Creating server zip packages"
# 压缩包统一输出到仓库根目录 dist，与管理端、客户端打包产物放在一起。
$Release = Join-Path $Root "..\dist"
New-Item -ItemType Directory -Force -Path $Release | Out-Null
foreach ($t in $targets) {
    $Name = [System.IO.Path]::GetFileNameWithoutExtension($t.Out)
    $Zip = Join-Path $Release "$Name.zip"
    if (Test-Path $Zip) { Remove-Item $Zip -Force }
    Compress-Archive -Path (Join-Path $Dist $t.Out) -DestinationPath $Zip -Force
    Write-Host ("    {0} ({1:N1} MB)" -f $Zip, ((Get-Item $Zip).Length / 1MB))
}

Write-Host "==> Updating unpacked dist"
# 同步覆盖解压目录，方便直接从仓库根目录 dist 运行或替换。
$Unpacked = Join-Path $Release "ppt-server-linux-amd64"
New-Item -ItemType Directory -Force -Path $Unpacked | Out-Null
Copy-Item (Join-Path $Dist "ppt-server-linux-amd64") $Unpacked -Force

Write-Host "==> Done: $Dist"
Get-ChildItem $Dist | Format-Table Name, Length
