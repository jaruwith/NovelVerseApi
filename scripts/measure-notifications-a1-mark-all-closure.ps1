param(
    [ValidateSet('Before', 'Experiment', 'After')]
    [string]$Mode = 'Before',
    [ValidateSet('Existing', 'UnreadRecipientOnly', 'NoUnread100', 'NoUnread80', 'NoUnread70', 'NoUnread60', 'NoUnread55', 'NoUnread50')]
    [string]$Candidate = 'Existing',
    [ValidateRange(0, 100)]
    [int]$Samples = 0,
    [ValidateRange(0, 20)]
    [int]$WarmupSamples = 5
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 10)
$containerName = "novelverse-notifications-mark-all-$suffix"
$databaseName = 'novelverse_notifications_mark_all'
$password = [Guid]::NewGuid().ToString('N')
$toolPath = Join-Path $env:TEMP 'novelverse-a1-dotnet-ef'
$ef = Join-Path $toolPath 'dotnet-ef.exe'

if (-not (Test-Path -LiteralPath $ef)) {
    throw "Pinned dotnet-ef is missing from the dedicated temporary tool path: $toolPath"
}

function Invoke-FixtureSql([string]$Sql) {
    $Sql | docker exec --interactive $containerName psql `
        --username novelverse --dbname $databaseName --set ON_ERROR_STOP=1 --pset pager=off
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL command failed.' }
}

function Invoke-QuietFixtureSql([string]$Sql) {
    $Sql | docker exec --interactive $containerName psql `
        --username novelverse --dbname $databaseName --set ON_ERROR_STOP=1 `
        --no-align --tuples-only --pset pager=off *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL command failed.' }
}

function Get-Percentile([double[]]$Values, [double]$Percentile) {
    $ordered = $Values | Sort-Object
    $index = [Math]::Max(0, [Math]::Ceiling($Percentile * $ordered.Count) - 1)
    return [double]$ordered[$index]
}

try {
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
    $connection = "Host=127.0.0.1;Port=$port;Database=$databaseName;Username=novelverse;Password=$password;Pooling=false;Timeout=15;Command Timeout=180"
    Push-Location $repositoryRoot
    try {
        & $ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api `
            --configuration Release --connection $connection --no-build *> $null
        if ($LASTEXITCODE -ne 0) { throw 'All migrations did not apply.' }
    }
    finally { Pop-Location }

    $candidateSql = switch ($Candidate) {
        'Existing' { '' }
        'UnreadRecipientOnly' { @'
DROP INDEX ix_notifications_unread_recipient_created_id;
CREATE INDEX ix_notifications_unread_recipient_only
ON notifications (recipient_user_id) WHERE read_at IS NULL;
'@ }
        'NoUnread100' { 'DROP INDEX ix_notifications_unread_recipient_created_id;' }
        'NoUnread80' { @'
DROP INDEX ix_notifications_unread_recipient_created_id;
ALTER TABLE notifications SET (fillfactor = 80);
'@ }
        'NoUnread70' { @'
DROP INDEX ix_notifications_unread_recipient_created_id;
ALTER TABLE notifications SET (fillfactor = 70);
'@ }
        'NoUnread60' { @'
DROP INDEX ix_notifications_unread_recipient_created_id;
ALTER TABLE notifications SET (fillfactor = 60);
'@ }
        'NoUnread55' { @'
DROP INDEX ix_notifications_unread_recipient_created_id;
ALTER TABLE notifications SET (fillfactor = 55);
'@ }
        'NoUnread50' { @'
DROP INDEX ix_notifications_unread_recipient_created_id;
ALTER TABLE notifications SET (fillfactor = 50);
'@ }
    }

    Invoke-FixtureSql @"
\timing on
SET max_parallel_workers_per_gather = 0;
$candidateSql
INSERT INTO users (id, status, role, activated_at, created_at, updated_at, deleted_at)
SELECT md5('user-' || value)::uuid, 'Active', 'User', statement_timestamp(),
       statement_timestamp(), statement_timestamp(), NULL
FROM generate_series(1, 32) value;

-- Exactly 100,000 eligible unread rows. The final row is exactly at cutoff.
INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
SELECT md5('eligible-' || value)::uuid, md5('user-1')::uuid,
       'COMMENT_REPLY_CREATED', md5('user-32')::uuid, 'Actor',
       'COMMENT', md5('eligible-target-' || value)::uuid, 'Target', NULL, NULL,
       '2026-01-01 00:00:00+00'::timestamptz - (100000 - value) * interval '1 microsecond',
       NULL, md5('eligible-source-' || value)::uuid,
       decode(md5('eligible-a-' || value) || md5('eligible-b-' || value), 'hex')
FROM generate_series(1, 100000) value;

-- Already-read target rows must not be rewritten.
INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
SELECT md5('read-' || value)::uuid, md5('user-1')::uuid,
       'COMMENT_REPLY_CREATED', md5('user-32')::uuid, 'Actor',
       'COMMENT', md5('read-target-' || value)::uuid, 'Target', NULL, NULL,
       '2025-12-30 00:00:00+00'::timestamptz - value * interval '1 microsecond',
       '2025-12-31 00:00:00+00'::timestamptz,
       md5('read-source-' || value)::uuid,
       decode(md5('read-a-' || value) || md5('read-b-' || value), 'hex')
FROM generate_series(1, 100000) value;

-- A committed post-cutoff row must remain unread.
INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
VALUES
    (md5('future')::uuid, md5('user-1')::uuid, 'COMMENT_REPLY_CREATED',
     md5('user-32')::uuid, 'Actor', 'COMMENT', md5('future-target')::uuid,
     'Target', NULL, NULL, '2026-01-01 00:00:00.001+00'::timestamptz,
     NULL, md5('future-source')::uuid,
     decode(md5('future-a') || md5('future-b'), 'hex'));

-- Global cardinality is 1,000,000, with mixed unrelated recipient/read state.
INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
SELECT md5('unrelated-' || value)::uuid,
       md5('user-' || (2 + ((value - 1) % 30)))::uuid,
       'COMMENT_REPLY_CREATED',
       CASE WHEN value % 20 = 0 THEN NULL ELSE md5('user-32')::uuid END,
       CASE WHEN value % 20 = 0 THEN NULL ELSE 'Actor' END,
       'COMMENT', md5('unrelated-target-' || value)::uuid, 'Target', NULL, NULL,
       '2025-12-29 00:00:00+00'::timestamptz - value * interval '1 microsecond',
       CASE WHEN value % 2 = 0 THEN '2025-12-31 00:00:00+00'::timestamptz ELSE NULL END,
       md5('unrelated-source-' || value)::uuid,
       decode(md5('unrelated-a-' || value) || md5('unrelated-b-' || value), 'hex')
FROM generate_series(1, 799999) value;

ANALYZE notifications;
SELECT '$Mode' AS mode, '$Candidate' AS candidate,
       count(*) AS global_rows,
       count(*) FILTER (WHERE recipient_user_id = md5('user-1')::uuid AND read_at IS NULL
                         AND created_at <= '2026-01-01 00:00:00+00') AS eligible_unread,
       count(*) FILTER (WHERE recipient_user_id = md5('user-1')::uuid AND read_at IS NOT NULL) AS pre_read,
       count(*) FILTER (WHERE recipient_user_id = md5('user-1')::uuid AND read_at IS NULL
                         AND created_at > '2026-01-01 00:00:00+00') AS post_cutoff_unread
FROM notifications;
SELECT indexname, indexdef FROM pg_indexes
WHERE schemaname = current_schema() AND tablename = 'notifications' ORDER BY indexname;
SELECT reloptions FROM pg_class WHERE oid = 'notifications'::regclass;

EXPLAIN (ANALYZE, BUFFERS, WAL, VERBOSE, SUMMARY, SETTINGS)
WITH viewer AS (
    SELECT EXISTS (
        SELECT 1 FROM users
        WHERE id = md5('user-1')::uuid AND status = 'Active' AND deleted_at IS NULL
    ) AS eligible
), updated AS (
    UPDATE notifications
    SET read_at = '2026-01-01 00:00:00+00'::timestamptz
    WHERE recipient_user_id = md5('user-1')::uuid
      AND read_at IS NULL
      AND created_at <= '2026-01-01 00:00:00+00'::timestamptz
      AND (SELECT eligible FROM viewer)
    RETURNING 1
)
SELECT (SELECT eligible FROM viewer) AS "Eligible",
       (SELECT count(*)::bigint FROM updated) AS "AffectedRows";

SELECT count(*) FILTER (WHERE read_at = '2026-01-01 00:00:00+00') AS target_read_at_cutoff,
       count(*) FILTER (WHERE read_at IS NULL AND created_at > '2026-01-01 00:00:00+00') AS future_unread,
       count(*) FILTER (WHERE recipient_user_id <> md5('user-1')::uuid) AS unrelated_rows
FROM notifications;
SELECT n_tup_upd, n_tup_hot_upd, n_dead_tup
FROM pg_stat_user_tables WHERE relname = 'notifications';
"@

    if ($Samples -gt 0) {
        $resetSql = @'
SET max_parallel_workers_per_gather = 0;
UPDATE notifications
SET read_at = NULL
WHERE recipient_user_id = md5('user-1')::uuid
  AND created_at >= '2025-12-31 00:00:00+00'::timestamptz
  AND created_at <= '2026-01-01 00:00:00+00'::timestamptz;
VACUUM (ANALYZE) notifications;
'@
        $markAllSql = @'
SET max_parallel_workers_per_gather = 0;
WITH viewer AS (
    SELECT EXISTS (
        SELECT 1 FROM users
        WHERE id = md5('user-1')::uuid AND status = 'Active' AND deleted_at IS NULL
    ) AS eligible
), updated AS (
    UPDATE notifications
    SET read_at = '2026-01-01 00:00:00+00'::timestamptz
    WHERE recipient_user_id = md5('user-1')::uuid
      AND read_at IS NULL
      AND created_at <= '2026-01-01 00:00:00+00'::timestamptz
      AND (SELECT eligible FROM viewer)
    RETURNING 1
)
SELECT (SELECT eligible FROM viewer), (SELECT count(*)::bigint FROM updated);
'@
        $durations = [System.Collections.Generic.List[double]]::new()
        $totalRuns = $WarmupSamples + $Samples
        for ($run = 1; $run -le $totalRuns; $run++) {
            Invoke-QuietFixtureSql $resetSql
            $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            $result = docker exec $containerName psql --username novelverse --dbname $databaseName `
                --set ON_ERROR_STOP=1 --no-align --tuples-only --command $markAllSql
            $exitCode = $LASTEXITCODE
            $stopwatch.Stop()
            if ($exitCode -ne 0) { throw 'Timed Mark All command failed.' }
            if (($result | Select-Object -Last 1) -ne 't|100000') {
                throw "Timed Mark All returned an unexpected result: $result"
            }
            if ($run -gt $WarmupSamples) { $durations.Add($stopwatch.Elapsed.TotalMilliseconds) }
        }

        $values = $durations.ToArray()
        $mean = ($values | Measure-Object -Average).Average
        $variance = ($values | ForEach-Object { [Math]::Pow($_ - $mean, 2) } | Measure-Object -Average).Average
        $p50 = [Math]::Round((Get-Percentile $values 0.50), 3)
        $p95 = [Math]::Round((Get-Percentile $values 0.95), 3)
        $max = [Math]::Round(($values | Measure-Object -Maximum).Maximum, 3)
        $roundedMean = [Math]::Round($mean, 3)
        $stdDev = [Math]::Round([Math]::Sqrt($variance), 3)
        Write-Output "MARK_ALL_METRIC samples=$($values.Count) warmup=$WarmupSamples p50_ms=$p50 p95_ms=$p95 max_ms=$max mean_ms=$roundedMean stddev_ms=$stdDev affected_rows=100000"
    }
}
finally {
    docker rm --force $containerName *> $null
}
