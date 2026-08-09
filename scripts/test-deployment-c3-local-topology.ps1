[CmdletBinding()]
param(
    [int]$ApiPort = 5039,
    [int]$FrontendPort = 3000
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ("novelverse-c3-topology-" + [Guid]::NewGuid().ToString("N"))
$router = $null

function Assert-Status([string]$Url, [int[]]$Expected) {
    try {
        $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -MaximumRedirection 0 -TimeoutSec 10
        $status = [int]$response.StatusCode
    }
    catch {
        if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
        else { throw }
    }
    if ($status -notin $Expected) { throw "$Url returned $status; expected $($Expected -join ',')." }
}

try {
    New-Item -ItemType Directory -Path $temporaryRoot -Force | Out-Null
    Assert-Status "http://127.0.0.1:$ApiPort/api/v1/health/live" @(200)
    Assert-Status "http://127.0.0.1:$ApiPort/api/v1/health/ready" @(200)
    Assert-Status "http://127.0.0.1:$FrontendPort/health" @(200)

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $routePort = ([Net.IPEndPoint]$listener.LocalEndpoint).Port
    $listener.Stop()
    $node = (Get-Command node -ErrorAction Stop).Source
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $node
    $start.UseShellExecute = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $routerScript = Join-Path $root "scripts\deployment-c3-local-router.mjs"
    $start.Arguments = '"{0}" {1} {2} {3}' -f $routerScript, $routePort, $ApiPort, $FrontendPort
    $router = [Diagnostics.Process]::Start($start)

    $ready = $false
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        try {
            Assert-Status "http://127.0.0.1:$routePort/health" @(200)
            $ready = $true
            break
        }
        catch { Start-Sleep -Milliseconds 200 }
    }
    if (-not $ready) { throw "Temporary same-origin router did not become ready." }

    foreach ($path in @('/', '/login', '/notifications', '/health', '/api/v1/health/live', '/api/v1/health/ready')) {
        Assert-Status "http://127.0.0.1:$routePort$path" @(200)
    }
    Assert-Status "http://127.0.0.1:$routePort/api/v1/creator/stories" @(401)

    [pscustomobject]@{
        result = 'PASS'
        sameOriginRouter = $true
        apiLive = 200
        apiReady = 200
        frontendRoutes = 4
        protectedApiBoundary = 401
        productionProxyIntroduced = $false
    } | ConvertTo-Json
}
finally {
    if ($router -and -not $router.HasExited) {
        Stop-Process -Id $router.Id
        $router.WaitForExit(5000) | Out-Null
    }
    if (Test-Path $temporaryRoot) { Remove-Item -LiteralPath $temporaryRoot -Recurse -Force }
}
