param(
    [switch]$Run,
    [ValidateRange(1000, 20000)]
    [int]$Events = 5000,
    [ValidateSet('HotAggregate', 'HotRecipient', 'Distributed')]
    [string]$Distribution = 'Distributed',
    [ValidateRange(100, 2000)]
    [int]$WarmupEvents = 400,
    [switch]$MixedProducerEvents,
    [switch]$Diagnostics
)

$ErrorActionPreference = 'Stop'
if (-not $Run) {
    Write-Output 'Opt-in only. Re-run with -Run to create and deterministically remove a disposable PostgreSQL 16 fixture.'
    exit 2
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 10)
$containerName = "novelverse-notifications-worker-$suffix"
$databaseName = 'novelverse_notifications_worker'
$password = [Guid]::NewGuid().ToString('N')
$toolPath = Join-Path $env:TEMP 'novelverse-a1-dotnet-ef'
$ef = Join-Path $toolPath 'dotnet-ef.exe'
$apiProcess = $null
$stdout = Join-Path $env:TEMP "novelverse-worker-$suffix.stdout.log"
$stderr = Join-Path $env:TEMP "novelverse-worker-$suffix.stderr.log"

switch ($Distribution) {
    'HotAggregate' {
        $actorExpression = "md5('worker-user-2')::uuid"
        $recipientExpression = "md5('worker-user-1')::uuid"
        $aggregateExpression = "md5('worker-hot-aggregate')::uuid"
    }
    'HotRecipient' {
        $actorExpression = "md5('worker-user-' || (33 + ((value - 1) % 32)))::uuid"
        $recipientExpression = "md5('worker-user-1')::uuid"
        $aggregateExpression = "md5('worker-target-' || value)::uuid"
    }
    default {
        $actorExpression = "md5('worker-user-' || (33 + ((value - 1) % 32)))::uuid"
        $recipientExpression = "md5('worker-user-' || (1 + ((value - 1) % 32)))::uuid"
        $aggregateExpression = "md5('worker-target-' || value)::uuid"
    }
}

$workEventType = "'COMMENT_REPLY_CREATED'"
$workActor = $actorExpression
$workTargetType = "'COMMENT'"
$workAggregateType = "'COMMENT'"
$workPayload = "'{`"targetTitle`":`"Target`",`"route`":null}'::jsonb"
if ($MixedProducerEvents) {
    $workEventType = "CASE ((value - 1) % 6) WHEN 0 THEN 'COMMENT_REPLY_CREATED' WHEN 1 THEN 'COMMENT_LIKE_CREATED' WHEN 2 THEN 'CREATOR_CONTENT_COMMENT_CREATED' WHEN 3 THEN 'CREATOR_FOLLOW_CREATED' WHEN 4 THEN 'MODERATION_REPORT_RESOLVED' ELSE 'MODERATION_VISIBILITY_CHANGED' END"
    $workActor = "CASE WHEN ((value - 1) % 6) IN (4, 5) THEN NULL ELSE $actorExpression END"
    $workTargetType = "CASE ((value - 1) % 6) WHEN 0 THEN 'COMMENT' WHEN 1 THEN 'COMMENT' WHEN 2 THEN 'COMMENT' WHEN 3 THEN 'CREATOR_PROFILE' WHEN 4 THEN 'MODERATION_REPORT' ELSE 'STORY' END"
    $workAggregateType = "CASE ((value - 1) % 6) WHEN 0 THEN 'COMMENT' WHEN 1 THEN 'COMMENT_LIKE' WHEN 2 THEN 'COMMENT' WHEN 3 THEN 'CREATOR_FOLLOW' WHEN 4 THEN 'MODERATION_REPORT' ELSE 'MODERATION_OPERATION' END"
    $workPayload = "CASE ((value - 1) % 6) WHEN 3 THEN '{}'::jsonb WHEN 4 THEN '{`"outcome`":`"DISMISSED`",`"targetTitle`":null,`"route`":null}'::jsonb WHEN 5 THEN '{`"outcome`":`"HIDDEN`",`"targetTitle`":null,`"route`":null}'::jsonb ELSE '{`"targetTitle`":`"Target`",`"route`":null}'::jsonb END"
}

function Invoke-WorkerSql([string]$Sql) {
    $output = $Sql | docker exec --interactive $containerName psql `
        --username novelverse --dbname $databaseName --set ON_ERROR_STOP=1 `
        --no-align --tuples-only --pset pager=off
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL command failed.' }
    return $output
}

function Get-Percentile([double[]]$Values, [double]$Percentile) {
    $ordered = $Values | Sort-Object
    $index = [Math]::Max(0, [Math]::Ceiling($Percentile * $ordered.Count) - 1)
    return [double]$ordered[$index]
}

try {
    if (-not (Test-Path -LiteralPath $ef)) { throw "Pinned dotnet-ef is missing: $ef" }
    docker run --detach --name $containerName --shm-size 512m --publish 127.0.0.1::5432 `
        --env "POSTGRES_DB=$databaseName" --env 'POSTGRES_USER=novelverse' `
        --env "POSTGRES_PASSWORD=$password" postgres:16-alpine | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL container did not start.' }

    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        docker exec $containerName pg_isready --username novelverse --dbname $databaseName *> $null
        if ($LASTEXITCODE -eq 0) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL did not become ready.' }

    $port = [int]((docker port $containerName 5432/tcp) -split ':')[-1]
    $connection = "Host=127.0.0.1;Port=$port;Database=$databaseName;Username=novelverse;Password=$password;Pooling=true;Minimum Pool Size=0;Maximum Pool Size=100;Timeout=15;Command Timeout=180"
    Push-Location $repositoryRoot
    try {
        & $ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api `
            --configuration Release --connection $connection --no-build *> $null
        if ($LASTEXITCODE -ne 0) { throw 'All migrations did not apply.' }
    }
    finally { Pop-Location }

    Invoke-WorkerSql @"
SET max_parallel_workers_per_gather = 0;
INSERT INTO users (id, status, role, activated_at, created_at, updated_at, deleted_at)
SELECT md5('worker-user-' || value)::uuid, 'Active', 'User', statement_timestamp(),
       statement_timestamp(), statement_timestamp(), NULL
FROM generate_series(1, 64) value;

-- Approved target-scale history: 1,000,000 processed outbox rows.
INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count, processed_at, processing_outcome)
SELECT md5('worker-history-' || value)::uuid, 'COMMENT_REPLY_CREATED', 1,
       statement_timestamp() - interval '2 days' - value * interval '1 microsecond',
       statement_timestamp() - interval '2 days', md5('worker-user-2')::uuid, 'Actor',
       md5('worker-user-1')::uuid, 'COMMENT', md5('worker-history-target-' || value)::uuid,
       'COMMENT', md5('worker-history-target-' || value)::uuid, 1,
       decode(md5('worker-history-a-' || value) || md5('worker-history-b-' || value), 'hex'),
       '{"targetTitle":"Target","route":null}'::jsonb, 1,
       statement_timestamp() - interval '1 day', 'MATERIALIZED'
FROM generate_series(1, 1000000) value;

-- Valid pending workload is held in the future until the API is healthy.
INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count)
SELECT md5('worker-event-' || value)::uuid, $workEventType, 1,
       statement_timestamp() - interval '1 minute', statement_timestamp() + interval '1 hour',
       $workActor, CASE WHEN $workActor IS NULL THEN NULL ELSE 'Actor' END, $recipientExpression,
       $workTargetType, md5('worker-target-' || value)::uuid,
       $workAggregateType, $aggregateExpression, 1,
       decode(md5('worker-a-' || value) || md5('worker-b-' || value), 'hex'),
       $workPayload, 0
FROM generate_series(1, $Events) value;

-- Warm-up is separate from every measured counter and leaves at least 1,000,000
-- processed history rows in place for the measured run.
INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count)
SELECT md5('worker-warmup-' || value)::uuid, $workEventType, 1,
       statement_timestamp() - interval '2 minutes', statement_timestamp() + interval '1 hour',
       $workActor, CASE WHEN $workActor IS NULL THEN NULL ELSE 'Actor' END, $recipientExpression,
       $workTargetType, md5('worker-warmup-target-' || value)::uuid,
       $workAggregateType, md5('worker-warmup-target-' || value)::uuid, 1,
       decode(md5('worker-warmup-a-' || value) || md5('worker-warmup-b-' || value), 'hex'),
       $workPayload, 0
FROM generate_series(1, $WarmupEvents) value;

-- Duplicate-path events are not part of the 5,000 valid-new-insert gate.
INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count)
SELECT md5('worker-duplicate-event-' || value)::uuid, 'COMMENT_REPLY_CREATED', 1,
       statement_timestamp() - interval '1 minute', statement_timestamp() + interval '1 hour',
       $actorExpression, 'Actor', $recipientExpression,
       'COMMENT', md5('worker-duplicate-target-' || value)::uuid,
       'COMMENT', md5('worker-duplicate-target-' || value)::uuid, 1,
       decode(md5('worker-duplicate-a-' || value) || md5('worker-duplicate-b-' || value), 'hex'),
       '{"targetTitle":"Target","route":null}'::jsonb, 0
FROM generate_series(1, 100) value;

-- One strict-contract poison event must dead-letter without starving valid work.
INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count)
VALUES (md5('worker-poison')::uuid, 'COMMENT_REPLY_CREATED', 1,
        statement_timestamp() - interval '1 minute', statement_timestamp() + interval '1 hour',
        md5('worker-user-2')::uuid, 'Actor', md5('worker-user-1')::uuid,
        'COMMENT', md5('worker-poison-target')::uuid,
        'COMMENT', md5('worker-poison-target')::uuid, 1,
        decode(md5('worker-poison-a') || md5('worker-poison-b'), 'hex'),
        '{"unknown":true}'::jsonb, 0);

-- Fill the operational population to 100,000 with future retry/dead-letter rows.
INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count, dead_lettered_at,
     processing_outcome, last_error_code, last_error_at)
SELECT md5('worker-operational-' || value)::uuid, 'COMMENT_REPLY_CREATED', 1,
       statement_timestamp() - interval '1 day', statement_timestamp() + interval '2 hours',
       md5('worker-user-2')::uuid, 'Actor', md5('worker-user-' || (1 + value % 5))::uuid,
       'COMMENT', md5('worker-operational-target-' || value)::uuid,
       'COMMENT', md5('worker-operational-target-' || value)::uuid, 1,
       decode(md5('worker-operational-a-' || value) || md5('worker-operational-b-' || value), 'hex'),
       '{"targetTitle":"Target","route":null}'::jsonb, CASE WHEN value % 2 = 0 THEN 3 ELSE 8 END,
       CASE WHEN value % 2 = 0 THEN NULL ELSE statement_timestamp() END,
       NULL, CASE WHEN value % 2 = 0 THEN 'TRANSIENT_DATABASE' ELSE 'INVALID_PAYLOAD' END,
       statement_timestamp()
FROM generate_series(1, 100000 - $Events - 101) value;

-- Pre-materialize 100 events to exercise idempotent duplicate suppression.
INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
SELECT md5('worker-duplicate-notification-' || value)::uuid, $recipientExpression,
       'COMMENT_REPLY_CREATED', $actorExpression, 'Actor',
       'COMMENT', md5('worker-duplicate-target-' || value)::uuid, 'Target', NULL, NULL,
       statement_timestamp() - interval '1 minute', NULL,
       md5('worker-duplicate-event-' || value)::uuid,
       decode(md5('worker-duplicate-a-' || value) || md5('worker-duplicate-b-' || value), 'hex')
FROM generate_series(1, 100) value;
ANALYZE notification_outbox_events;
ANALYZE notifications;
"@ | Out-Null

    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $apiPort = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
    $listener.Stop()
    $oldEnvironment = @{
        ASPNETCORE_ENVIRONMENT = $env:ASPNETCORE_ENVIRONMENT
        DOTNET_ENVIRONMENT = $env:DOTNET_ENVIRONMENT
        ASPNETCORE_URLS = $env:ASPNETCORE_URLS
        Connection = $env:ConnectionStrings__NovelVerse
        WorkerEnabled = $env:Notifications__Worker__Enabled
        WorkerPoll = $env:Notifications__Worker__PollIntervalMilliseconds
        WorkerBatch = $env:Notifications__Worker__BatchSize
        WorkerConcurrency = $env:Notifications__Worker__Concurrency
        WorkerLease = $env:Notifications__Worker__LeaseSeconds
        WorkerRenewal = $env:Notifications__Worker__RenewalSeconds
        WorkerAttempts = $env:Notifications__Worker__MaximumAttempts
        WorkerDiagnostics = $env:Notifications__Worker__PerformanceDiagnosticsEventCount
        WorkerRetry0 = $env:Notifications__Worker__RetryDelaySeconds__0
        WorkerRetry1 = $env:Notifications__Worker__RetryDelaySeconds__1
        WorkerRetry2 = $env:Notifications__Worker__RetryDelaySeconds__2
        WorkerRetry3 = $env:Notifications__Worker__RetryDelaySeconds__3
        WorkerRetry4 = $env:Notifications__Worker__RetryDelaySeconds__4
        WorkerRetry5 = $env:Notifications__Worker__RetryDelaySeconds__5
        WorkerRetry6 = $env:Notifications__Worker__RetryDelaySeconds__6
        CursorKeyId = $env:Notifications__Cursor__CurrentKeyId
        CursorKey = $env:Notifications__Cursor__CurrentKeyBase64
    }
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:DOTNET_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = "http://127.0.0.1:$apiPort"
    $env:ConnectionStrings__NovelVerse = $connection
    $env:Notifications__Worker__Enabled = 'true'
    $env:Notifications__Worker__PollIntervalMilliseconds = '100'
    $env:Notifications__Worker__BatchSize = '100'
    $env:Notifications__Worker__Concurrency = '4'
    $env:Notifications__Worker__LeaseSeconds = '30'
    $env:Notifications__Worker__RenewalSeconds = '10'
    $env:Notifications__Worker__MaximumAttempts = '8'
    $diagnosticEvents = if ($Diagnostics) { $WarmupEvents + $Events + 101 } else { 0 }
    $env:Notifications__Worker__PerformanceDiagnosticsEventCount = $diagnosticEvents.ToString()
    $env:Notifications__Worker__RetryDelaySeconds__0 = '5'
    $env:Notifications__Worker__RetryDelaySeconds__1 = '30'
    $env:Notifications__Worker__RetryDelaySeconds__2 = '120'
    $env:Notifications__Worker__RetryDelaySeconds__3 = '600'
    $env:Notifications__Worker__RetryDelaySeconds__4 = '3600'
    $env:Notifications__Worker__RetryDelaySeconds__5 = '3600'
    $env:Notifications__Worker__RetryDelaySeconds__6 = '3600'
    $env:Notifications__Cursor__CurrentKeyId = 'performance-v1'
    $cursorKeyBytes = [byte[]]::new(32)
    $cursorKeyGenerator = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $cursorKeyGenerator.GetBytes($cursorKeyBytes)
    $cursorKeyGenerator.Dispose()
    $env:Notifications__Cursor__CurrentKeyBase64 = [Convert]::ToBase64String($cursorKeyBytes)
    try {
        $apiProcess = Start-Process dotnet -ArgumentList @(
            (Join-Path $repositoryRoot 'NovelVerse.Api\bin\Release\net10.0\NovelVerse.Api.dll')) `
            -WorkingDirectory $repositoryRoot -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    }
    finally {
        $env:ASPNETCORE_ENVIRONMENT = $oldEnvironment.ASPNETCORE_ENVIRONMENT
        $env:DOTNET_ENVIRONMENT = $oldEnvironment.DOTNET_ENVIRONMENT
        $env:ASPNETCORE_URLS = $oldEnvironment.ASPNETCORE_URLS
        $env:ConnectionStrings__NovelVerse = $oldEnvironment.Connection
        $env:Notifications__Worker__Enabled = $oldEnvironment.WorkerEnabled
        $env:Notifications__Worker__PollIntervalMilliseconds = $oldEnvironment.WorkerPoll
        $env:Notifications__Worker__BatchSize = $oldEnvironment.WorkerBatch
        $env:Notifications__Worker__Concurrency = $oldEnvironment.WorkerConcurrency
        $env:Notifications__Worker__LeaseSeconds = $oldEnvironment.WorkerLease
        $env:Notifications__Worker__RenewalSeconds = $oldEnvironment.WorkerRenewal
        $env:Notifications__Worker__MaximumAttempts = $oldEnvironment.WorkerAttempts
        $env:Notifications__Worker__PerformanceDiagnosticsEventCount = $oldEnvironment.WorkerDiagnostics
        $env:Notifications__Worker__RetryDelaySeconds__0 = $oldEnvironment.WorkerRetry0
        $env:Notifications__Worker__RetryDelaySeconds__1 = $oldEnvironment.WorkerRetry1
        $env:Notifications__Worker__RetryDelaySeconds__2 = $oldEnvironment.WorkerRetry2
        $env:Notifications__Worker__RetryDelaySeconds__3 = $oldEnvironment.WorkerRetry3
        $env:Notifications__Worker__RetryDelaySeconds__4 = $oldEnvironment.WorkerRetry4
        $env:Notifications__Worker__RetryDelaySeconds__5 = $oldEnvironment.WorkerRetry5
        $env:Notifications__Worker__RetryDelaySeconds__6 = $oldEnvironment.WorkerRetry6
        $env:Notifications__Cursor__CurrentKeyId = $oldEnvironment.CursorKeyId
        $env:Notifications__Cursor__CurrentKeyBase64 = $oldEnvironment.CursorKey
    }

    $healthy = $false
    $lastHealthError = 'No health response.'
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        if ($apiProcess.HasExited) {
            $failure = if (Test-Path -LiteralPath $stderr) {
                ((Get-Content -LiteralPath $stderr -Tail 20) -join ' ') -replace [regex]::Escape($password), '[REDACTED]'
            } else { 'No stderr was captured.' }
            throw "Performance API exited before becoming healthy. $failure"
        }
        try {
            $response = Invoke-WebRequest "http://127.0.0.1:$apiPort/api/v1/health" -UseBasicParsing -TimeoutSec 2
            if ($response.StatusCode -eq 200) { $healthy = $true; break }
        }
        catch { $lastHealthError = $_.Exception.Message; Start-Sleep -Milliseconds 100 }
    }
    if (-not $healthy) {
        $apiError = if (Test-Path -LiteralPath $stderr) {
            ((Get-Content -LiteralPath $stderr -Tail 20) -join ' ') -replace [regex]::Escape($password), '[REDACTED]'
        } else { 'No stderr was captured.' }
        throw "Performance API did not become healthy. Health=$lastHealthError API=$apiError"
    }

    Invoke-WorkerSql "UPDATE notification_outbox_events SET available_at = statement_timestamp() WHERE id IN (SELECT md5('worker-warmup-' || value)::uuid FROM generate_series(1, $WarmupEvents) value);" | Out-Null
    for ($attempt = 0; $attempt -lt 600; $attempt++) {
        Start-Sleep -Milliseconds 50
        $warm = [long](Invoke-WorkerSql "SELECT count(*) FROM notification_outbox_events WHERE processed_at IS NOT NULL AND id IN (SELECT md5('worker-warmup-' || value)::uuid FROM generate_series(1, $WarmupEvents) value);")
        if ($warm -eq $WarmupEvents) { break }
    }
    if ($warm -ne $WarmupEvents) { throw "Worker warm-up did not drain: $warm/$WarmupEvents" }

    $beforeStats = Invoke-WorkerSql "SELECT blks_read, blks_hit, temp_bytes, xact_commit, tup_inserted, tup_updated FROM pg_stat_database WHERE datname = current_database();"

    $pollRates = [System.Collections.Generic.List[double]]::new()
    $processedPrevious = 0L
    $pollWatch = [System.Diagnostics.Stopwatch]::StartNew()
    Invoke-WorkerSql @"
CREATE TABLE worker_measurement_marker (released_at timestamptz NOT NULL);
WITH released AS (
    UPDATE notification_outbox_events
    SET available_at = statement_timestamp()
    WHERE id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value)
       OR id IN (SELECT md5('worker-duplicate-event-' || value)::uuid FROM generate_series(1, 100) value)
       OR id = md5('worker-poison')::uuid
    RETURNING 1
)
INSERT INTO worker_measurement_marker (released_at)
SELECT clock_timestamp() FROM released LIMIT 1;
"@ | Out-Null
    $intervalWatch = [System.Diagnostics.Stopwatch]::StartNew()
    while ($pollWatch.Elapsed -lt [TimeSpan]::FromMinutes(5)) {
        Start-Sleep -Milliseconds 250
        $counts = (Invoke-WorkerSql @"
SELECT count(*) FILTER (WHERE processed_at IS NOT NULL AND id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value)),
       count(*) FILTER (WHERE processed_at IS NOT NULL AND id IN (SELECT md5('worker-duplicate-event-' || value)::uuid FROM generate_series(1, 100) value)),
       count(*) FILTER (WHERE dead_lettered_at IS NOT NULL AND id = md5('worker-poison')::uuid),
       count(*) FILTER (WHERE processed_at IS NULL AND dead_lettered_at IS NULL AND available_at <= statement_timestamp())
FROM notification_outbox_events
WHERE id = md5('worker-poison')::uuid
   OR id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value)
   OR id IN (SELECT md5('worker-duplicate-event-' || value)::uuid FROM generate_series(1, 100) value);
"@ | Select-Object -Last 1) -split '\|'
        $processed = [long]$counts[0]
        $elapsed = $intervalWatch.Elapsed.TotalSeconds
        if ($elapsed -gt 0 -and $processed -gt $processedPrevious)
            { $pollRates.Add(($processed - $processedPrevious) / $elapsed) }
        $processedPrevious = $processed
        $intervalWatch.Restart()
        if ($processed -eq $Events -and [long]$counts[1] -eq 100 -and [long]$counts[2] -eq 1 -and [long]$counts[3] -eq 0) { break }
    }
    $pollWatch.Stop()
    if ($processedPrevious -ne $Events) { throw "Worker did not drain the valid workload: $processedPrevious/$Events" }

    $final = Invoke-WorkerSql @"
SELECT count(*) AS inbox_rows, count(DISTINCT source_event_id) AS distinct_sources
FROM notifications
WHERE source_event_id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value);
SELECT count(*) FILTER (WHERE processed_at IS NOT NULL AND id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value)) AS valid_processed,
       count(*) FILTER (WHERE processed_at IS NOT NULL AND id IN (SELECT md5('worker-duplicate-event-' || value)::uuid FROM generate_series(1, 100) value)) AS duplicates_processed,
       count(*) FILTER (WHERE dead_lettered_at IS NOT NULL AND id = md5('worker-poison')::uuid) AS poison_dead_letters,
       count(*) FILTER (WHERE processed_at IS NULL AND dead_lettered_at IS NULL AND available_at <= statement_timestamp()) AS pending
FROM notification_outbox_events
WHERE id = md5('worker-poison')::uuid
   OR id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value)
   OR id IN (SELECT md5('worker-duplicate-event-' || value)::uuid FROM generate_series(1, 100) value);
WITH ordered AS (
    SELECT processed_at, (row_number() OVER (ORDER BY processed_at, id) - 1) / 100 AS cohort
    FROM notification_outbox_events
    WHERE processed_at IS NOT NULL
      AND id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value)
), durations AS (
    SELECT cohort, 1000 * extract(epoch FROM max(processed_at) - min(processed_at)) AS elapsed_ms
    FROM ordered GROUP BY cohort
)
SELECT count(*) AS cohorts,
       round(percentile_cont(0.50) WITHIN GROUP (ORDER BY elapsed_ms)::numeric, 3) AS p50_ms,
       round(percentile_cont(0.95) WITHIN GROUP (ORDER BY elapsed_ms)::numeric, 3) AS p95_ms,
       round(max(elapsed_ms)::numeric, 3) AS max_ms
FROM durations;
"@
    $afterStats = Invoke-WorkerSql "SELECT blks_read, blks_hit, temp_bytes, xact_commit, tup_inserted, tup_updated FROM pg_stat_database WHERE datname = current_database();"
    $durations = ((Invoke-WorkerSql @"
SELECT extract(epoch FROM max(item.processed_at) FILTER (
           WHERE item.id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value))
       - marker.released_at),
       extract(epoch FROM max(COALESCE(item.processed_at, item.dead_lettered_at)) - marker.released_at)
FROM notification_outbox_events AS item
CROSS JOIN worker_measurement_marker AS marker
WHERE item.id = md5('worker-poison')::uuid
   OR item.id IN (SELECT md5('worker-event-' || value)::uuid FROM generate_series(1, $Events) value)
   OR item.id IN (SELECT md5('worker-duplicate-event-' || value)::uuid FROM generate_series(1, 100) value)
GROUP BY marker.released_at;
"@ | Select-Object -Last 1) -split '\|')
    $validDurationSeconds = [double]::Parse($durations[0], [System.Globalization.CultureInfo]::InvariantCulture)
    $terminalDurationSeconds = [double]::Parse($durations[1], [System.Globalization.CultureInfo]::InvariantCulture)
    $rates = $pollRates.ToArray()
    $average = [Math]::Round($Events / $validDurationSeconds, 3)
    $terminalAverage = [Math]::Round(($Events + 101) / $terminalDurationSeconds, 3)
    $rateP50 = if ($rates.Count -gt 0) { [Math]::Round((Get-Percentile $rates 0.50), 3) } else { 0 }
    Write-Output "WORKER_THROUGHPUT distribution=$Distribution mixed_producer_events=$($MixedProducerEvents.IsPresent) warmup_events=$WarmupEvents valid_events=$Events measurement_seconds=$([Math]::Round($validDurationSeconds, 3)) harness_drain_seconds=$([Math]::Round($pollWatch.Elapsed.TotalSeconds, 3)) valid_materialized_events_per_second=$average terminally_handled_events_per_second=$terminalAverage claimed_events_per_second=$terminalAverage interval_p50_valid_events_per_second=$rateP50 duplicates_suppressed=100 poison_dead_letters=1"
    Write-Output "WORKER_FINAL $($final -join ' | ')"
    Write-Output "WORKER_DB_STATS_BEFORE $beforeStats"
    Write-Output "WORKER_DB_STATS_AFTER $afterStats"
    if (Test-Path -LiteralPath $stdout) {
        Get-Content -LiteralPath $stdout | Where-Object { $_ -like '*WORKER_PERF*' } | ForEach-Object {
            Write-Output ($_ -replace '^.*(WORKER_PERF)', '$1')
        }
    }
}
finally {
    if ($apiProcess -and -not $apiProcess.HasExited) {
        Stop-Process -Id $apiProcess.Id -Force -ErrorAction SilentlyContinue
        [void]$apiProcess.WaitForExit(10000)
    }
    if (Test-Path -LiteralPath $stdout) { Remove-Item -LiteralPath $stdout -Force }
    if (Test-Path -LiteralPath $stderr) { Remove-Item -LiteralPath $stderr -Force }
    docker rm --force $containerName *> $null
}
