# scripts 下各脚本共用的路径约定、日志与进程工具。
# 目标环境：Windows 10/11 自带的 Windows PowerShell 5.1，不依赖 PowerShell 7。
# 使用方式（在各脚本开头点源）：
#   . (Join-Path $PSScriptRoot "..\common\common.ps1")

$ErrorActionPreference = "Stop"

$CommonDir = $PSScriptRoot
$RepoRoot = Split-Path -Parent (Split-Path -Parent $CommonDir)
$RunRoot = Join-Path $RepoRoot "scripts\.run"

$ServerDir = Join-Path $RepoRoot "ppt-server"
$ManagerDir = Join-Path $RepoRoot "ppt-manager"
$ClientDir = Join-Path $RepoRoot "ppt-client"
$DistDir = Join-Path $RepoRoot "dist"

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Write-Ok([string]$Message) {
    Write-Host "    $Message" -ForegroundColor Green
}

function Write-Warn([string]$Message) {
    Write-Host "    $Message" -ForegroundColor Yellow
}

function Write-Fail([string]$Message) {
    Write-Host "    $Message" -ForegroundColor Red
}

# 终止当前脚本并返回退出码 1。嵌套调用时只会退出当前脚本。
function Fail([string]$Message) {
    Write-Fail $Message
    exit 1
}

function Assert-Command([string]$Name, [string]$Hint = "") {
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        Fail "未找到命令 '$Name'。$Hint"
    }
}

function Test-PortInUse([int]$Port) {
    $conn = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    return ($null -ne $conn)
}

function Get-PortOwnerPid([int]$Port) {
    $conn = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $conn) { return 0 }
    return [int]$conn.OwningProcess
}

function Get-ProcNameSafe([int]$ProcessId) {
    if ($ProcessId -le 0) { return "unknown" }
    $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $p) { return "unknown" }
    return $p.ProcessName
}

function Get-ProcCommandLine([int]$ProcessId) {
    if ($ProcessId -le 0) { return "" }
    $ci = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcessId" -ErrorAction SilentlyContinue
    if ($null -eq $ci) { return "" }
    return [string]$ci.CommandLine
}

function Test-Alive([int]$ProcessId) {
    if ($ProcessId -le 0) { return $false }
    return ($null -ne (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue))
}

# 结束进程及其子进程（例如 go run / npm 产生的树）。
function Stop-Tree([int]$ProcessId) {
    if ($ProcessId -le 0) { return }
    $taskkill = Join-Path $env:SystemRoot "System32\taskkill.exe"
    & $taskkill /PID $ProcessId /T /F 2>$null | Out-Null
}

function Wait-PortFree([int]$Port, [int]$TimeoutSec = 5) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (-not (Test-PortInUse $Port)) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return (-not (Test-PortInUse $Port))
}

function Wait-Http([string]$Url, [int]$TimeoutSec = 20) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        try {
            $resp = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2
            if ($resp.StatusCode -ge 200 -and $resp.StatusCode -lt 500) { return $true }
        } catch {
            # 服务尚未就绪，继续等待。
        }
        Start-Sleep -Milliseconds 300
    }
    return $false
}

# 从 ":8080"、"0.0.0.0:8080"、"[::]:8080" 这类监听地址中取出端口。
function Get-PortFromAddr([string]$Addr) {
    if ([string]::IsNullOrWhiteSpace($Addr)) { Fail "监听地址不能为空，例如 :8080" }
    $i = $Addr.LastIndexOf(":")
    if ($i -lt 0 -or $i -ge $Addr.Length - 1) { Fail "无法从监听地址 '$Addr' 解析端口，例如 :8080" }
    $port = 0
    if (-not [int]::TryParse($Addr.Substring($i + 1), [ref]$port)) {
        Fail "监听地址 '$Addr' 中的端口无效"
    }
    return $port
}

function Get-RunDir([string]$Name) {
    $dir = Join-Path $RunRoot $Name
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    return $dir
}

function Save-PidFile([string]$Path, [int]$ProcessId) {
    Set-Content -Path $Path -Value $ProcessId -Encoding ASCII
}

function Read-PidFile([string]$Path) {
    if (-not (Test-Path $Path)) { return 0 }
    $raw = Get-Content -Path $Path -ErrorAction SilentlyContinue | Select-Object -First 1
    $value = 0
    if ([int]::TryParse([string]$raw, [ref]$value)) { return $value }
    return 0
}

function Show-LogTail([string]$Path, [int]$Lines = 20) {
    if (-not (Test-Path $Path)) { return }
    Get-Content -Path $Path -Tail $Lines -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "      $_" -ForegroundColor DarkGray
    }
}

# 后台启动进程，输出重定向到日志文件。返回 Process 对象。
function Start-Background {
    param(
        [string]$FilePath,
        [string]$ArgumentList,
        [string]$WorkingDirectory,
        [string]$StdOutPath,
        [string]$StdErrPath
    )
    return Start-Process -FilePath $FilePath -ArgumentList $ArgumentList `
        -WorkingDirectory $WorkingDirectory `
        -RedirectStandardOutput $StdOutPath -RedirectStandardError $StdErrPath `
        -WindowStyle Hidden -PassThru
}

# 为 Start-Process 拼接带引号的参数值；适用于路径、URL 等普通值。
function Quote-Arg([string]$Value) {
    if ($null -eq $Value) { return '""' }
    return '"' + $Value + '"'
}
