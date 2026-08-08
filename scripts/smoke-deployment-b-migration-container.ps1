[CmdletBinding()]
param(
    [string]$ImageTag = "novelverse-migrations:deployment-b-local",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$suffix = [Guid]::NewGuid().ToString("N").Substring(0, 10)
$network = "novelverse-migration-smoke-$suffix"
$databaseContainer = "novelverse-migration-pg-$suffix"
$migrationContainer = "novelverse-migration-job-$suffix"
$database = "novelverse_migration_container"
$password = "migration-container-ci-only-$suffix"
try {
    if (-not $SkipBuild) {
        docker build --target migration --tag $ImageTag .
        if ($LASTEXITCODE -ne 0) { throw "Migration image build failed." }
    }
    docker network create $network | Out-Null
    docker run --detach --name $databaseContainer --network $network `
        --env "POSTGRES_PASSWORD=$password" --env "POSTGRES_DB=$database" postgres:16-alpine | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Disposable PostgreSQL start failed." }
    $ready = $false
    foreach ($attempt in 1..60) {
        docker exec $databaseContainer pg_isready -U postgres -d $database *> $null
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $ready) { throw "Disposable PostgreSQL did not become ready." }

    $connection = "Host=$databaseContainer;Port=5432;Database=$database;Username=postgres;Password=$password"
    $applyOutput = docker run --rm --network $network --read-only `
        --tmpfs /tmp:rw,noexec,nosuid,size=32m `
        --env "ConnectionStrings__NovelVerse=$connection" `
        --env "NOVELVERSE_MIGRATION_EXPECTED_DATABASE=$database" $ImageTag
    if ($LASTEXITCODE -ne 0) { throw "Migration container application failed." }
    $verifyOutput = docker run --rm --network $network --read-only `
        --tmpfs /tmp:rw,noexec,nosuid,size=32m `
        --env "ConnectionStrings__NovelVerse=$connection" `
        --env "NOVELVERSE_MIGRATION_EXPECTED_DATABASE=$database" $ImageTag --verify-only
    if ($LASTEXITCODE -ne 0) { throw "Migration container current-state verification failed." }

    $count = 'SELECT count(*) FROM "__EFMigrationsHistory";' | `
        docker exec -i $databaseContainer psql -U postgres -d $database -At
    if ([int](($count | Out-String).Trim()) -ne 18) { throw "Migration container did not apply all 18 migrations." }

    docker exec --detach $databaseContainer psql -U postgres -d $database -c `
        "SELECT pg_advisory_lock(hashtextextended('novelverse-schema-migrations-v1', 0)); SELECT pg_sleep(30);"
    if ($LASTEXITCODE -ne 0) { throw "Could not create the migration lock cancellation fixture." }
    $lockObserved = $false
    foreach ($attempt in 1..40) {
        $lockCount = 'SELECT count(*) FROM pg_locks WHERE locktype = ''advisory'' AND granted;' | `
            docker exec -i $databaseContainer psql -U postgres -d $database -At
        if ($LASTEXITCODE -eq 0 -and [int](($lockCount | Out-String).Trim()) -gt 0) {
            $lockObserved = $true
            break
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $lockObserved) { throw "Migration advisory-lock cancellation fixture was not observed." }

    docker run --detach --name $migrationContainer --network $network --read-only `
        --tmpfs /tmp:rw,noexec,nosuid,size=32m `
        --env "ConnectionStrings__NovelVerse=$connection" `
        --env "NOVELVERSE_MIGRATION_EXPECTED_DATABASE=$database" `
        --env "NOVELVERSE_MIGRATION_LOCK_TIMEOUT_SECONDS=60" $ImageTag | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Migration cancellation container did not start." }
    Start-Sleep -Milliseconds 750
    $running = docker inspect $migrationContainer --format "{{.State.Running}}"
    if ($running -ne "true") { throw "Migration cancellation container exited before SIGTERM." }
    docker stop --time 10 $migrationContainer | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Migration cancellation container did not stop within the bound." }
    $cancelExit = [int](docker inspect $migrationContainer --format "{{.State.ExitCode}}")
    if ($cancelExit -ne 130) { throw "Migration SIGTERM returned $cancelExit instead of 130." }
    docker rm $migrationContainer | Out-Null

    $user = docker image inspect $ImageTag --format "{{.Config.User}}"
    if ($user -match '^0(?::0)?$') { throw "Migration image runs as root." }
    Write-Output "Deployment B migration container smoke PASS (18 migrations, SIGTERM 130, user $user)."
}
finally {
    $existingMigration = docker ps -a --filter "name=^/$migrationContainer$" --format "{{.Names}}"
    if ($existingMigration) { docker rm --force $migrationContainer | Out-Null }
    $existing = docker ps -a --filter "name=^/$databaseContainer$" --format "{{.Names}}"
    if ($existing) { docker rm --force $databaseContainer | Out-Null }
    $existingNetwork = docker network ls --filter "name=^$network$" --format "{{.Name}}"
    if ($existingNetwork) { docker network rm $network | Out-Null }
}
