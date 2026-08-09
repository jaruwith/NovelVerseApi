[CmdletBinding()]
param(
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$runId = [Guid]::NewGuid().ToString("N").Substring(0, 12)
$container = "novelverse-deployment-b-pg-$runId"
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) "novelverse-deployment-b-$runId"
$publishRoot = Join-Path $temporaryRoot "publish"
$apiPublishRoot = Join-Path $temporaryRoot "api"
$password = "deployment-b-ci-only-$runId"
$database = "novelverse_migration_ci"
$apiProcess = $null
$lockProcess = $null

function Invoke-Docker {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    $output = & docker @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Docker command failed: $($Arguments[0])"
    }
    return $output
}

function Start-DotnetProcess {
    param(
        [string]$Dll,
        [string[]]$Arguments,
        [hashtable]$Environment
    )
    $start = [Diagnostics.ProcessStartInfo]::new("dotnet")
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = Split-Path -Parent $Dll
    $processArguments = @($Dll) + @($Arguments)
    $start.Arguments = ($processArguments | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    foreach ($entry in $Environment.GetEnumerator()) {
        $start.EnvironmentVariables[$entry.Key] = [string]$entry.Value
    }
    return [Diagnostics.Process]::Start($start)
}

function Complete-Process {
    param([Diagnostics.Process]$Process, [int]$TimeoutSeconds = 180)
    if (-not $Process.WaitForExit($TimeoutSeconds * 1000)) {
        $Process.Kill()
        throw "Child process exceeded the bounded timeout."
    }
    return [pscustomobject]@{
        ExitCode = $Process.ExitCode
        Output = $Process.StandardOutput.ReadToEnd()
        Error = $Process.StandardError.ReadToEnd()
    }
}

function Start-Migration {
    param(
        [string]$Connection,
        [string]$ExpectedDatabase,
        [int]$LockTimeoutSeconds = 30,
        [switch]$VerifyOnly
    )
    $arguments = if ($VerifyOnly) { @("--verify-only") } else { @() }
    return Start-DotnetProcess -Dll (Join-Path $publishRoot "NovelVerse.Migrations.dll") `
        -Arguments $arguments -Environment @{
            ConnectionStrings__NovelVerse = $Connection
            NOVELVERSE_MIGRATION_EXPECTED_DATABASE = $ExpectedDatabase
            NOVELVERSE_MIGRATION_LOCK_TIMEOUT_SECONDS = $LockTimeoutSeconds
        }
}

function Invoke-Sql {
    param([string]$TargetDatabase, [string]$Sql, [string]$User = "postgres")
    $dockerArguments = @("exec", "-i", $container, "psql", "-v", "ON_ERROR_STOP=1", "-U", $User,
        "-d", $TargetDatabase, "-At")
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    $result = $Sql | & docker $dockerArguments 2>&1
    $exitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousPreference
    if ($exitCode -ne 0) { throw "Disposable PostgreSQL command failed." }
    return (($result | Out-String).Trim())
}

try {
    Write-Output "[deployment-b-migrations] Publishing isolated artifacts."
    New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
    New-Item -ItemType Directory -Path $apiPublishRoot -Force | Out-Null

    if (-not $SkipBuild) {
        & dotnet publish (Join-Path $root "NovelVerse.Migrations\NovelVerse.Migrations.csproj") `
            --configuration Release --output $publishRoot "/p:ArtifactsPath=$(Join-Path $temporaryRoot 'migration-artifacts')"
        if ($LASTEXITCODE -ne 0) { throw "Migration artifact publish failed." }
        & dotnet publish (Join-Path $root "NovelVerse.Api\NovelVerse.Api.csproj") `
            --configuration Release --output $apiPublishRoot /p:UseAppHost=false `
            "/p:ArtifactsPath=$(Join-Path $temporaryRoot 'api-artifacts')"
        if ($LASTEXITCODE -ne 0) { throw "API publish for clean-database proof failed." }
    }

    Invoke-Docker run --detach --name $container `
        --env "POSTGRES_PASSWORD=$password" --env "POSTGRES_DB=$database" `
        --publish "127.0.0.1::5432" postgres:16-alpine | Out-Null
    Write-Output "[deployment-b-migrations] Disposable PostgreSQL started."

    $ready = $false
    foreach ($attempt in 1..60) {
        & docker exec $container pg_isready -U postgres -d $database *> $null
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $ready) { throw "Disposable PostgreSQL did not become ready." }

    $portText = (Invoke-Docker port $container "5432/tcp" | Out-String).Trim()
    $port = [int]($portText -split ':')[-1]
    $connection = "Host=127.0.0.1;Port=$port;Database=$database;Username=postgres;Password=$password;Timeout=3;Command Timeout=30"

    $first = Start-Migration -Connection $connection -ExpectedDatabase $database
    $second = Start-Migration -Connection $connection -ExpectedDatabase $database
    $firstResult = Complete-Process $first
    $secondResult = Complete-Process $second
    if ($firstResult.ExitCode -ne 0 -or $secondResult.ExitCode -ne 0) {
        throw "Concurrent migration proof failed without logging child connection details."
    }
    Write-Output "[deployment-b-migrations] Concurrent executors completed."

    $applied = [int](Invoke-Sql $database 'SELECT count(*) FROM "__EFMigrationsHistory";')
    $distinct = [int](Invoke-Sql $database 'SELECT count(DISTINCT "MigrationId") FROM "__EFMigrationsHistory";')
    if ($applied -ne 18 -or $distinct -ne 18) {
        throw "Concurrent migration proof produced an invalid history (applied=$applied, distinct=$distinct)."
    }

    $currentResult = Complete-Process (Start-Migration -Connection $connection `
        -ExpectedDatabase $database -VerifyOnly)
    if ($currentResult.ExitCode -ne 0 -or $currentResult.Output -notmatch 'pending=0') {
        throw "Already-current database verification failed."
    }
    Write-Output "[deployment-b-migrations] Already-current verification completed."

    $invalidConnection = $connection -replace "Port=$port", "Port=1"
    $invalidResult = Complete-Process (Start-Migration -Connection $invalidConnection `
        -ExpectedDatabase $database -LockTimeoutSeconds 1) 20
    if ($invalidResult.ExitCode -eq 0 -or
        $invalidResult.Error -match [regex]::Escape($password)) {
        throw "Invalid-connection failure contract was not safe."
    }
    Write-Output "[deployment-b-migrations] Invalid connection rejected."

    Invoke-Sql postgres 'CREATE DATABASE novelverse_restricted;' | Out-Null
    Invoke-Sql postgres "CREATE ROLE migration_limited LOGIN PASSWORD 'deployment-b-limited';" | Out-Null
    Invoke-Sql novelverse_restricted 'REVOKE CREATE ON SCHEMA public FROM PUBLIC; GRANT USAGE ON SCHEMA public TO migration_limited;' | Out-Null
    $restricted = "Host=127.0.0.1;Port=$port;Database=novelverse_restricted;Username=migration_limited;Password=deployment-b-limited;Timeout=3"
    $restrictedResult = Complete-Process (Start-Migration -Connection $restricted `
        -ExpectedDatabase "novelverse_restricted")
    if ($restrictedResult.ExitCode -eq 0 -or
        $restrictedResult.Error -match 'deployment-b-limited') {
        throw "Insufficient-privilege failure contract was not safe."
    }
    Write-Output "[deployment-b-migrations] Insufficient privilege rejected."

    Invoke-Sql postgres 'CREATE DATABASE novelverse_incompatible;' | Out-Null
    Invoke-Sql novelverse_incompatible 'CREATE TABLE "__EFMigrationsHistory" ("MigrationId" character varying(150) NOT NULL PRIMARY KEY, "ProductVersion" character varying(32) NOT NULL); INSERT INTO "__EFMigrationsHistory" VALUES (''00000000000000_ForeignMigration'', ''10.0.10'');' | Out-Null
    $incompatible = "Host=127.0.0.1;Port=$port;Database=novelverse_incompatible;Username=postgres;Password=$password;Timeout=3"
    $incompatibleResult = Complete-Process (Start-Migration -Connection $incompatible `
        -ExpectedDatabase "novelverse_incompatible")
    if ($incompatibleResult.ExitCode -ne 4) {
        throw "Incompatible-history precondition did not fail closed."
    }
    Write-Output "[deployment-b-migrations] Incompatible history rejected."

    $lockStart = [Diagnostics.ProcessStartInfo]::new("docker")
    $lockStart.UseShellExecute = $false
    $lockStart.RedirectStandardOutput = $true
    $lockStart.RedirectStandardError = $true
    $lockArguments = @("exec", $container, "psql", "-U", "postgres", "-d", $database,
        "-c", "SELECT pg_advisory_lock(hashtextextended('novelverse-schema-migrations-v1', 0)); SELECT pg_sleep(10);")
    $lockStart.Arguments = ($lockArguments | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $lockProcess = [Diagnostics.Process]::Start($lockStart)
    $lockObserved = $false
    foreach ($attempt in 1..40) {
        if ([int](Invoke-Sql $database "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted;") -gt 0) {
            $lockObserved = $true; break
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $lockObserved) { throw "Could not establish the advisory-lock contention fixture." }
    $lockResult = Complete-Process (Start-Migration -Connection $connection `
        -ExpectedDatabase $database -LockTimeoutSeconds 1) 20
    if ($lockResult.ExitCode -ne 5) { throw "Lock contention did not fail with the bounded lock-timeout code." }
    if (-not $lockProcess.HasExited) { $lockProcess.Kill() }
    Write-Output "[deployment-b-migrations] Lock timeout rejected."

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $apiPort = ([Net.IPEndPoint]$listener.LocalEndpoint).Port
    $listener.Stop()
    $apiProcess = Start-DotnetProcess -Dll (Join-Path $apiPublishRoot "NovelVerse.Api.dll") `
        -Arguments @() -Environment @{
            # This disposable PostgreSQL fixture has no trusted DNS/TLS chain.
            # Production connection-string enforcement is covered separately;
            # this Release-binary process proof is scoped to no startup migration.
            ASPNETCORE_ENVIRONMENT = "Development"
            ASPNETCORE_URLS = "http://127.0.0.1:$apiPort"
            ConnectionStrings__NovelVerse = $connection
            Jwt__Issuer = "NovelVerse.CI"
            Jwt__Audience = "NovelVerse.CI.Client"
            Jwt__SigningKey = "DEPLOYMENT_B_CI_ONLY_SIGNING_KEY_0123456789_ABCDEFGHIJKLMNOPQRSTUVWXYZ"
            Notifications__Cursor__CurrentKeyId = "deployment-b-ci"
            Notifications__Cursor__CurrentKeyBase64 = "MDEyMzQ1Njc4OUFCQ0RFRkdISUpLTE1OT1BRUlNUVVY="
            Notifications__Worker__Enabled = "false"
            MediaStorage__LocalRoot = (Join-Path $temporaryRoot "media")
        }
    $healthy = $false
    foreach ($attempt in 1..80) {
        try {
            $response = Invoke-WebRequest -UseBasicParsing -Uri "http://127.0.0.1:$apiPort/api/v1/health/ready" -TimeoutSec 2
            if ($response.StatusCode -eq 200) { $healthy = $true; break }
        } catch { }
        if ($apiProcess.HasExited) { break }
        Start-Sleep -Milliseconds 250
    }
    if (-not $healthy) {
        if (-not $apiProcess.HasExited) { $apiProcess.Kill(); $apiProcess.WaitForExit() }
        $diagnostic = ($apiProcess.StandardError.ReadToEnd() + "`n" + $apiProcess.StandardOutput.ReadToEnd())
        foreach ($sensitive in @($password, "DEPLOYMENT_B_CI_ONLY_SIGNING_KEY_0123456789_ABCDEFGHIJKLMNOPQRSTUVWXYZ",
            "MDEyMzQ1Njc4OUFCQ0RFRkdISUpLTE1OT1BRUlNUVVY=")) {
            $diagnostic = $diagnostic.Replace($sensitive, "[REDACTED]")
        }
        $summary = (($diagnostic -split "`r?`n") | Where-Object {
            $_ -match 'exception|invalid|required|fail|listen|address'
        } | Select-Object -First 3) -join ' | '
        throw "Release API did not become ready against the clean migrated database (exit=$($apiProcess.ExitCode), diagnostic=$summary)."
    }
    if ([int](Invoke-Sql $database 'SELECT count(*) FROM "__EFMigrationsHistory";') -ne 18) {
        throw "API startup changed migration history."
    }
    Write-Output "[deployment-b-migrations] Release API readiness completed without startup migration."

    [pscustomobject]@{
        result = "PASS"
        migrations = 18
        concurrentExecutors = 2
        alreadyCurrent = $true
        invalidConnectionRejected = $true
        insufficientPrivilegeRejected = $true
        incompatibleHistoryRejected = $true
        lockTimeoutRejected = $true
        apiReady = $true
        apiStartupMigration = $false
    } | ConvertTo-Json
}
finally {
    if ($apiProcess -and -not $apiProcess.HasExited) { $apiProcess.Kill(); $apiProcess.WaitForExit() }
    if ($lockProcess -and -not $lockProcess.HasExited) { $lockProcess.Kill(); $lockProcess.WaitForExit() }
    $existingContainer = & docker ps -a --filter "name=^/$container$" --format "{{.Names}}" 2>$null
    if ($existingContainer) { & docker rm --force $container *> $null }
    $resolvedTemp = [IO.Path]::GetFullPath($temporaryRoot)
    $systemTemp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if ($resolvedTemp.StartsWith($systemTemp, [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $resolvedTemp)) {
        Remove-Item -LiteralPath $resolvedTemp -Recurse -Force
    }
}
