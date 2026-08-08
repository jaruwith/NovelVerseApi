param(
    [switch]$Run,
    [ValidateRange(30, 100)]
    [int]$Samples = 30,
    [ValidateRange(1, 10)]
    [int]$WarmupSamples = 3
)

$ErrorActionPreference = 'Stop'
if (-not $Run) {
    Write-Output 'Opt-in only. Re-run with -Run to create and deterministically remove a disposable PostgreSQL 16 fixture.'
    exit 2
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 10)
$containerName = "novelverse-notifications-privacy-$suffix"
$databaseName = 'novelverse_notifications_privacy'
$password = [Guid]::NewGuid().ToString('N')
$ef = Join-Path (Join-Path $env:TEMP 'novelverse-a1-dotnet-ef') 'dotnet-ef.exe'

function Invoke-PrivacySql([string]$Sql, [switch]$Quiet) {
    $output = $Sql | docker exec --interactive $containerName psql `
        --username novelverse --dbname $databaseName --set ON_ERROR_STOP=1 `
        --no-align --tuples-only --pset pager=off
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL command failed.' }
    if (-not $Quiet) { return $output }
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
    $connection = "Host=127.0.0.1;Port=$port;Database=$databaseName;Username=novelverse;Password=$password;Pooling=false;Timeout=15;Command Timeout=180"
    Push-Location $repositoryRoot
    try {
        & $ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api `
            --configuration Release --connection $connection --no-build *> $null
        if ($LASTEXITCODE -ne 0) { throw 'All migrations did not apply.' }
    }
    finally { Pop-Location }

    Invoke-PrivacySql @'
INSERT INTO users (id, status, role, activated_at, created_at, updated_at, deleted_at)
SELECT md5('privacy-user-' || value)::uuid, 'Active', 'User', statement_timestamp(),
       statement_timestamp(), statement_timestamp(), NULL
FROM generate_series(1, 4) value;

-- Persistent actor-scrub workload and unrelated sentinels.
INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
SELECT md5('privacy-actor-notification-' || value)::uuid, md5('privacy-user-2')::uuid,
       'COMMENT_REPLY_CREATED', md5('privacy-user-1')::uuid, 'Deleting actor',
       'COMMENT', md5('privacy-actor-target-' || value)::uuid, 'Target', NULL, NULL,
       statement_timestamp() - interval '1 day', NULL,
       md5('privacy-actor-source-' || value)::uuid,
       decode(md5('privacy-actor-a-' || value) || md5('privacy-actor-b-' || value), 'hex')
FROM generate_series(1, 1000) value;

INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count, processed_at, processing_outcome)
SELECT md5('privacy-actor-outbox-' || value)::uuid, 'COMMENT_REPLY_CREATED', 1,
       statement_timestamp() - interval '1 day', statement_timestamp() - interval '1 day',
       md5('privacy-user-1')::uuid, 'Deleting actor', md5('privacy-user-2')::uuid,
       'COMMENT', md5('privacy-actor-outbox-target-' || value)::uuid,
       'COMMENT', md5('privacy-actor-outbox-target-' || value)::uuid, 1,
       decode(md5('privacy-actor-outbox-a-' || value) || md5('privacy-actor-outbox-b-' || value), 'hex'),
       '{"targetTitle":"Target","route":null}'::jsonb, 1,
       statement_timestamp(), 'MATERIALIZED'
FROM generate_series(1, 1000) value;
'@ -Quiet

    $durations = [System.Collections.Generic.List[double]]::new()
    $totalRuns = $WarmupSamples + $Samples
    for ($sample = 1; $sample -le $totalRuns; $sample++) {
        Invoke-PrivacySql @'
UPDATE users SET status = 'Active', deleted_at = NULL, updated_at = statement_timestamp()
WHERE id = md5('privacy-user-1')::uuid;
UPDATE notifications SET actor_user_id = md5('privacy-user-1')::uuid,
       actor_display_snapshot = 'Deleting actor'
WHERE recipient_user_id = md5('privacy-user-2')::uuid;
UPDATE notification_outbox_events SET actor_user_id = md5('privacy-user-1')::uuid,
       actor_display_snapshot = 'Deleting actor'
WHERE recipient_user_id = md5('privacy-user-2')::uuid;

INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
SELECT md5('privacy-recipient-notification-' || value)::uuid, md5('privacy-user-1')::uuid,
       'COMMENT_REPLY_CREATED', md5('privacy-user-3')::uuid, 'Actor',
       'COMMENT', md5('privacy-recipient-target-' || value)::uuid, 'Target', NULL, NULL,
       statement_timestamp() - value * interval '1 microsecond',
       CASE WHEN value % 2 = 0 THEN statement_timestamp() ELSE NULL END,
       md5('privacy-recipient-source-' || value)::uuid,
       decode(md5('privacy-recipient-a-' || value) || md5('privacy-recipient-b-' || value), 'hex')
FROM generate_series(1, 100000) value;

INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count, processed_at, dead_lettered_at,
     processing_outcome, last_error_code, last_error_at)
SELECT md5('privacy-recipient-outbox-' || value)::uuid, 'COMMENT_REPLY_CREATED', 1,
       statement_timestamp() - interval '1 day',
       CASE WHEN value % 3 = 1 THEN statement_timestamp() + interval '1 hour'
            ELSE statement_timestamp() - interval '1 day' END,
       md5('privacy-user-3')::uuid, 'Actor', md5('privacy-user-1')::uuid,
       'COMMENT', md5('privacy-recipient-outbox-target-' || value)::uuid,
       'COMMENT', md5('privacy-recipient-outbox-target-' || value)::uuid, 1,
       decode(md5('privacy-recipient-outbox-a-' || value) || md5('privacy-recipient-outbox-b-' || value), 'hex'),
       '{"targetTitle":"Target","route":null}'::jsonb,
       CASE WHEN value % 3 = 0 THEN 0 WHEN value % 3 = 1 THEN 3 ELSE 8 END,
       CASE WHEN value % 3 = 0 THEN statement_timestamp() ELSE NULL END,
       CASE WHEN value % 3 = 2 THEN statement_timestamp() ELSE NULL END,
       CASE WHEN value % 3 = 0 THEN 'MATERIALIZED' ELSE NULL END,
       CASE WHEN value % 3 = 1 THEN 'TRANSIENT_DATABASE'
            WHEN value % 3 = 2 THEN 'INVALID_PAYLOAD' ELSE NULL END,
       CASE WHEN value % 3 IN (1, 2) THEN statement_timestamp() ELSE NULL END
FROM generate_series(1, 10000) value;
VACUUM (ANALYZE) notifications;
VACUUM (ANALYZE) notification_outbox_events;
'@ -Quiet

        $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
        Invoke-PrivacySql @'
BEGIN;
SELECT pg_advisory_xact_lock(hashtextextended('social-actor:' || md5('privacy-user-1')::uuid::text, 0));
SELECT pg_advisory_xact_lock(hashtextextended('community-actor:' || md5('privacy-user-1')::uuid::text, 0));
SELECT pg_advisory_xact_lock(hashtextextended('notifications-user:' || md5('privacy-user-1')::uuid::text, 0));
UPDATE users SET status = 'Deleted', deleted_at = COALESCE(deleted_at, statement_timestamp()),
       updated_at = statement_timestamp() WHERE id = md5('privacy-user-1')::uuid;
SELECT id FROM user_profiles WHERE user_id = md5('privacy-user-1')::uuid ORDER BY id;
DELETE FROM creator_follows WHERE "FollowerUserId" = md5('privacy-user-1')::uuid;
DELETE FROM story_likes WHERE "UserId" = md5('privacy-user-1')::uuid;
SELECT id FROM comments WHERE author_user_id = md5('privacy-user-1')::uuid ORDER BY id FOR UPDATE;
DELETE FROM comment_likes WHERE user_id = md5('privacy-user-1')::uuid;
DELETE FROM comment_likes item WHERE EXISTS (
    SELECT 1 FROM comments WHERE comments.id = item.comment_id
      AND comments.author_user_id = md5('privacy-user-1')::uuid);
UPDATE comments SET body = NULL, is_spoiler = false, author_user_id = NULL,
       deletion_kind = 'Account', deleted_at = COALESCE(deleted_at, statement_timestamp()),
       updated_at = statement_timestamp(), version = version + 1
WHERE author_user_id = md5('privacy-user-1')::uuid;
UPDATE moderation_reports SET reporter_user_id = NULL, updated_at = statement_timestamp(),
       version = version + 1 WHERE reporter_user_id = md5('privacy-user-1')::uuid;
UPDATE notifications SET actor_user_id = NULL, actor_display_snapshot = NULL,
       target_route_snapshot = CASE WHEN target_type IN ('CREATOR_PROFILE','USER_PROFILE')
                                    THEN NULL ELSE target_route_snapshot END
WHERE actor_user_id = md5('privacy-user-1')::uuid;
UPDATE notification_outbox_events SET actor_user_id = NULL, actor_display_snapshot = NULL
WHERE actor_user_id = md5('privacy-user-1')::uuid;
DELETE FROM notifications WHERE recipient_user_id = md5('privacy-user-1')::uuid;
DELETE FROM notification_outbox_events WHERE recipient_user_id = md5('privacy-user-1')::uuid;
COMMIT;
'@ -Quiet
        $stopwatch.Stop()

        $verification = Invoke-PrivacySql @'
SELECT
  (SELECT count(*) FROM notifications WHERE recipient_user_id = md5('privacy-user-1')::uuid),
  (SELECT count(*) FROM notification_outbox_events WHERE recipient_user_id = md5('privacy-user-1')::uuid),
  (SELECT count(*) FROM notifications WHERE actor_user_id = md5('privacy-user-1')::uuid),
  (SELECT count(*) FROM notification_outbox_events WHERE actor_user_id = md5('privacy-user-1')::uuid),
  (SELECT count(*) FROM notifications WHERE recipient_user_id = md5('privacy-user-2')::uuid),
  (SELECT count(*) FROM notification_outbox_events WHERE recipient_user_id = md5('privacy-user-2')::uuid);
'@ | Select-Object -Last 1
        if ($verification -ne '0|0|0|0|1000|1000')
            { throw "Privacy cleanup verification failed: $verification" }
        if ($sample -gt $WarmupSamples) { $durations.Add($stopwatch.Elapsed.TotalMilliseconds) }
    }

    $values = $durations.ToArray()
    $mean = ($values | Measure-Object -Average).Average
    $variance = ($values | ForEach-Object { [Math]::Pow($_ - $mean, 2) } | Measure-Object -Average).Average
    Write-Output "PRIVACY_METRIC samples=$($values.Count) warmup=$WarmupSamples p50_ms=$([Math]::Round((Get-Percentile $values 0.50), 3)) p95_ms=$([Math]::Round((Get-Percentile $values 0.95), 3)) max_ms=$([Math]::Round(($values | Measure-Object -Maximum).Maximum, 3)) mean_ms=$([Math]::Round($mean, 3)) stddev_ms=$([Math]::Round([Math]::Sqrt($variance), 3)) inbox_deleted=100000 outbox_deleted=10000 actor_inbox_scrubbed=1000 actor_outbox_scrubbed=1000"
}
finally {
    docker rm --force $containerName *> $null
}
