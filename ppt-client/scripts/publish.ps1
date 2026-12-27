$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $PSScriptRoot
$Repo = Split-Path -Parent $Root

function Invoke-PublishVariant {
    param(
        [string]$Name,
        [string]$Dist,
        [string]$Zip,
        [bool]$SelfContained
    )

    Write-Host "==> Publishing $Name to $Dist"
    if (Test-Path $Dist) {
        try {
            Remove-Item $Dist -Recurse -Force
        } catch {
            throw "无法清理 $Dist，请先退出正在运行的 PptClient.exe 和 PptClient.Watchdog.exe 后重试。"
        }
    }
    New-Item -ItemType Directory -Force -Path $Dist | Out-Null

    $Temp = Join-Path $env:TEMP ("pptclient-publish-" + [Guid]::NewGuid().ToString("N"))
    $Flag = if ($SelfContained) { "true" } else { "false" }

    try {
        dotnet publish (Join-Path $Root "PptClient\PptClient.csproj") -c Release -r win-x64 --self-contained $Flag -o (Join-Path $Temp "main")
        if ($LASTEXITCODE -ne 0) { throw "PptClient publish failed ($Name)" }
        dotnet publish (Join-Path $Root "PptClient.Watchdog\PptClient.Watchdog.csproj") -c Release -r win-x64 --self-contained $Flag -o (Join-Path $Temp "watchdog")
        if ($LASTEXITCODE -ne 0) { throw "Watchdog publish failed ($Name)" }

        if ($SelfContained) {
            # 自包含版本不依赖目标机运行时；更新程序裁剪为单文件，避免再带一份完整运行时。
            dotnet publish (Join-Path $Root "PptClient.Updater\PptClient.Updater.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -p:SuppressTrimAnalysisWarnings=true -p:InvariantGlobalization=true -o (Join-Path $Temp "updater")
        } else {
            dotnet publish (Join-Path $Root "PptClient.Updater\PptClient.Updater.csproj") -c Release -r win-x64 --self-contained false -o (Join-Path $Temp "updater")
        }
        if ($LASTEXITCODE -ne 0) { throw "Updater publish failed ($Name)" }

        Copy-Item (Join-Path $Temp "main\*") $Dist -Recurse -Force
        Copy-Item (Join-Path $Temp "watchdog\PptClient.Watchdog.*") $Dist -Force
        Copy-Item (Join-Path $Temp "updater\PptClient.Updater.*") $Dist -Force

        if (Test-Path $Zip) { Remove-Item $Zip -Force }
        Compress-Archive -Path (Join-Path $Dist "*") -DestinationPath $Zip -Force

        $size = (Get-ChildItem $Dist -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
        $zipSize = (Get-Item $Zip).Length / 1MB
        Write-Host ("    {0}: {1:N1} MB unpacked, {2:N1} MB zip" -f $Name, $size, $zipSize)
    } finally {
        Remove-Item $Temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# 框架依赖：体积最小，要求目标机预装 .NET 9 Desktop Runtime (x64)。
Invoke-PublishVariant -Name "framework-dependent" `
    -Dist (Join-Path $Repo "dist\client") `
    -Zip (Join-Path $Repo "dist\PptClient-win-x64.zip") `
    -SelfContained $false

# 自包含：无需预装运行时，解压即用。
Invoke-PublishVariant -Name "self-contained" `
    -Dist (Join-Path $Repo "dist\client-self-contained") `
    -Zip (Join-Path $Repo "dist\PptClient-win-x64-self-contained.zip") `
    -SelfContained $true

Write-Host "==> Done"
Write-Host "Framework-dependent: dist\client\  ->  dist\PptClient-win-x64.zip"
Write-Host "Self-contained:      dist\client-self-contained\  ->  dist\PptClient-win-x64-self-contained.zip"
