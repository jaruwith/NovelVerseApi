param(
    [string]$ImageTag = "novelverse-api:deployment-a-local",
    [string]$ContainerName = "novelverse-api-deployment-a-smoke",
    [int]$HostPort = 5139,
    [ValidateSet("Trace", "Debug", "Information", "Warning", "Error", "Critical", "None")]
    [string]$RuntimeLogLevel = "Information",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$required = @(
    "NOVELVERSE_DEPLOYMENT_A_CONNECTION_STRING",
    "NOVELVERSE_DEPLOYMENT_A_JWT_SIGNING_KEY",
    "NOVELVERSE_DEPLOYMENT_A_CURSOR_KEY_BASE64"
)
foreach ($name in $required) {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "$name must be set in the current process environment."
    }
}
if (docker ps -a --filter "name=^/$ContainerName$" --format "{{.Names}}") {
    throw "Container '$ContainerName' already exists."
}

try {
    if (-not $SkipBuild) {
        docker build -t $ImageTag .
        if ($LASTEXITCODE -ne 0) { throw "Backend image build failed." }
    }

    $env:ConnectionStrings__NovelVerse = $env:NOVELVERSE_DEPLOYMENT_A_CONNECTION_STRING
    $env:Jwt__SigningKey = $env:NOVELVERSE_DEPLOYMENT_A_JWT_SIGNING_KEY
    $env:Notifications__Cursor__CurrentKeyBase64 = $env:NOVELVERSE_DEPLOYMENT_A_CURSOR_KEY_BASE64
    $null = docker run -d --name $ContainerName -p "${HostPort}:8080" --read-only `
        --tmpfs /tmp:rw,noexec,nosuid,size=64m `
        --tmpfs /var/lib/novelverse/media:rw,noexec,nosuid,size=64m `
        -e ASPNETCORE_ENVIRONMENT=Production `
        -e ASPNETCORE_FORWARDEDHEADERS_ENABLED=true `
        -e ConnectionStrings__NovelVerse `
        -e Jwt__SigningKey `
        -e Notifications__Cursor__CurrentKeyBase64 `
        -e "Logging__LogLevel__Default=$RuntimeLogLevel" `
        $ImageTag
    if ($LASTEXITCODE -ne 0) { throw "Backend container start failed." }

    $baseUrl = "http://localhost:$HostPort"
    $ready = $false
    foreach ($attempt in 1..40) {
        try {
            if ((Invoke-WebRequest -UseBasicParsing -TimeoutSec 2 "$baseUrl/api/v1/health/live").StatusCode -eq 200) {
                $ready = $true
                break
            }
        }
        catch { }
        Start-Sleep -Milliseconds 500
    }
    if (-not $ready) { throw "Backend liveness did not become healthy." }

    foreach ($path in @("/api/v1/health", "/api/v1/health/live", "/api/v1/health/ready")) {
        $headers = if ($path -eq "/api/v1/health") { @{ "X-Forwarded-Proto" = "https" } } else { @{} }
        $response = Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 -Headers $headers "$baseUrl$path"
        if ($response.StatusCode -ne 200) { throw "$path returned $($response.StatusCode)." }
    }
    $notificationStatus = curl.exe -s -o NUL -w "%{http_code}" `
        -H "X-Forwarded-Proto: https" "$baseUrl/api/v1/notifications"
    if ($notificationStatus -ne "401") {
        throw "Authenticated Notifications endpoint returned $notificationStatus instead of 401."
    }
    $user = docker inspect $ContainerName --format "{{.Config.User}}"
    if ($user -match "^0(?::0)?$") { throw "Backend container is running as root." }
    Write-Output "Deployment A Backend container smoke PASS (user $user, port $HostPort)."
}
finally {
    Remove-Item Env:ConnectionStrings__NovelVerse -ErrorAction SilentlyContinue
    Remove-Item Env:Jwt__SigningKey -ErrorAction SilentlyContinue
    Remove-Item Env:Notifications__Cursor__CurrentKeyBase64 -ErrorAction SilentlyContinue
    if (docker ps -a --filter "name=^/$ContainerName$" --format "{{.Names}}") {
        if (docker ps --filter "name=^/$ContainerName$" --format "{{.Names}}") {
            docker stop -t 10 $ContainerName | Out-Null
        }
        docker rm $ContainerName | Out-Null
    }
}
