param(
    [ValidateSet("start", "stop")][string]$Action = "start",
    [int]$Port = 5039
)

$ErrorActionPreference = "Stop"
$apiPath = Join-Path $PSScriptRoot "..\NovelVerse.Api\bin\Release\net10.0\NovelVerse.Api.exe"
$apiPath = [IO.Path]::GetFullPath($apiPath)
$logDir = Join-Path $env:TEMP "novelverse-api"
$stdout = Join-Path $logDir "stdout.log"
$stderr = Join-Path $logDir "stderr.log"

function Get-NovelVerseApiProcesses {
    Get-CimInstance Win32_Process -Filter "Name = 'NovelVerse.Api.exe'" |
        Where-Object { $_.ExecutablePath -eq $apiPath }
}

if ($Action -eq "stop") {
    foreach ($process in Get-NovelVerseApiProcesses) {
        Stop-Process -Id $process.ProcessId -ErrorAction SilentlyContinue
        Wait-Process -Id $process.ProcessId -Timeout 10 -ErrorAction SilentlyContinue
    }
    exit 0
}

if (-not (Test-Path $apiPath)) { throw "Release API is not built: $apiPath" }
New-Item -ItemType Directory -Force $logDir | Out-Null
& $PSCommandPath -Action stop -Port $Port
$listener = Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue
if ($listener) { throw "Port $Port is occupied by process $($listener.OwningProcess)." }

$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:DOTNET_ENVIRONMENT = "Development"
$env:ASPNETCORE_URLS = "http://localhost:$Port"
$env:ASPNETCORE_HTTPS_PORT = ""
if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__NovelVerse)) { throw "ConnectionStrings__NovelVerse is missing. Use User Secrets or an environment variable." }
if ([string]::IsNullOrWhiteSpace($env:Jwt__SigningKey)) { throw "Jwt__SigningKey is missing. Use User Secrets or an environment variable." }

Start-Process -FilePath $apiPath -WorkingDirectory (Split-Path $apiPath) -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr | Out-Null
$deadline = (Get-Date).AddSeconds(30)
do {
    Start-Sleep -Milliseconds 500
    try { $health = (Invoke-WebRequest -UseBasicParsing "http://localhost:$Port/api/v1/health" -TimeoutSec 2).StatusCode } catch { $health = 0 }
    $process = Get-NovelVerseApiProcesses | Select-Object -First 1
    if (-not $process) { Get-Content $stderr -ErrorAction SilentlyContinue; throw "NovelVerse API exited before health became ready." }
} while ($health -ne 200 -and (Get-Date) -lt $deadline)
if ($health -ne 200) { Get-Content $stderr -ErrorAction SilentlyContinue; throw "NovelVerse API did not become healthy within 30 seconds." }

1..3 | ForEach-Object {
    if ((Invoke-WebRequest -UseBasicParsing "http://localhost:$Port/api/v1/health" -TimeoutSec 2).StatusCode -ne 200) { throw "NovelVerse API failed stability check." }
    Start-Sleep -Milliseconds 500
}
Write-Output "NovelVerse API healthy at http://localhost:$Port (logs: $logDir)"
