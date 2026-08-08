param([switch]$Run)

$ErrorActionPreference = 'Stop'
if (-not $Run) {
    Write-Output 'Opt-in only. Re-run with -Run to create and deterministically remove a disposable PostgreSQL 16 fixture.'
    exit 2
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 10)
$containerName = "novelverse-notifications-perf-$suffix"
$databaseName = 'novelverse_notifications_perf'
$password = [Guid]::NewGuid().ToString('N')
$toolPath = Join-Path $env:TEMP 'novelverse-a1-dotnet-ef'
$ef = Join-Path $toolPath 'dotnet-ef.exe'

try {
    if (-not (Test-Path -LiteralPath $ef)) { throw "Pinned dotnet-ef is missing: $ef" }
    $containerId = docker run --detach --name $containerName --shm-size 512m --publish 127.0.0.1::5432 `
        --env "POSTGRES_DB=$databaseName" --env 'POSTGRES_USER=novelverse' `
        --env "POSTGRES_PASSWORD=$password" postgres:16-alpine
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL container did not start.' }

    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        docker exec $containerName pg_isready --username novelverse --dbname $databaseName *> $null
        if ($LASTEXITCODE -eq 0) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($LASTEXITCODE -ne 0) { throw 'Disposable PostgreSQL did not become ready.' }

    $portLine = docker port $containerName 5432/tcp
    $port = [int]($portLine -split ':')[-1]
    $connection = "Host=127.0.0.1;Port=$port;Database=$databaseName;Username=novelverse;Password=$password;Pooling=false;Timeout=15;Command Timeout=120"
    Push-Location $repositoryRoot
    try {
        & $ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api `
            --configuration Release --connection $connection --no-build
        if ($LASTEXITCODE -ne 0) { throw 'Migrations did not apply.' }
    }
    finally { Pop-Location }

    $fixtureSql = @'
\set ON_ERROR_STOP on
\timing on
SET max_parallel_workers_per_gather = 0;
INSERT INTO users (id, status, role, activated_at, created_at, updated_at, deleted_at)
SELECT md5('user-' || value)::uuid, 'Active', 'User', clock_timestamp(), clock_timestamp(), clock_timestamp(), NULL
FROM generate_series(1, 32) value;

INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
SELECT md5('notification-' || value)::uuid,
       md5('user-' || CASE WHEN value <= 100000 THEN 1 ELSE 2 + ((value - 100001) % 30) END)::uuid,
       'COMMENT_REPLY_CREATED',
       CASE WHEN value % 20 = 0 THEN NULL ELSE md5('user-32')::uuid END,
       CASE WHEN value % 20 = 0 THEN NULL ELSE 'Actor' END,
       'COMMENT', md5('target-' || value)::uuid,
       CASE WHEN value % 17 = 0 THEN NULL ELSE 'Target' END,
       NULL, NULL,
       clock_timestamp() - value * interval '1 microsecond',
       CASE WHEN value % 2 = 0 THEN clock_timestamp() ELSE NULL END,
       md5('source-' || value)::uuid,
       decode(md5('dedupe-a-' || value) || md5('dedupe-b-' || value), 'hex')
FROM generate_series(1, 1000000) value;

INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count, locked_by, locked_until,
     processed_at, dead_lettered_at, processing_outcome, last_error_code, last_error_at)
SELECT md5('processed-' || value)::uuid, 'COMMENT_REPLY_CREATED', 1,
       clock_timestamp() - interval '2 days' - value * interval '1 microsecond',
       clock_timestamp() - interval '2 days' - value * interval '1 microsecond',
       CASE WHEN value % 20 = 0 THEN NULL ELSE md5('user-32')::uuid END,
       CASE WHEN value % 20 = 0 THEN NULL ELSE 'Actor' END,
       md5('user-' || CASE WHEN value <= 100000 THEN 1 ELSE 2 + ((value - 100001) % 30) END)::uuid,
       'COMMENT', md5('processed-target-' || value)::uuid,
       'COMMENT', md5('processed-target-' || value)::uuid, 1,
       decode(md5('processed-a-' || value) || md5('processed-b-' || value), 'hex'),
       '{"targetTitle":"Target","route":null}'::jsonb, 1, NULL, NULL,
       clock_timestamp() - interval '1 day', NULL, 'MATERIALIZED', NULL, NULL
FROM generate_series(1, 1000000) value;

INSERT INTO notification_outbox_events
    (id, event_type, schema_version, occurred_at, available_at, actor_user_id,
     actor_display_snapshot, recipient_user_id, target_type, target_id,
     source_aggregate_type, source_aggregate_id, source_aggregate_version,
     deduplication_key, payload, attempt_count, locked_by, locked_until,
     processed_at, dead_lettered_at, processing_outcome, last_error_code, last_error_at)
SELECT md5('operational-' || value)::uuid, 'COMMENT_REPLY_CREATED', 1,
       clock_timestamp() - interval '1 day',
       CASE WHEN value % 3 = 1 THEN clock_timestamp() + interval '1 hour' ELSE clock_timestamp() - interval '1 day' END,
       CASE WHEN value % 11 = 0 THEN NULL ELSE md5('user-32')::uuid END,
       CASE WHEN value % 11 = 0 THEN NULL ELSE 'Actor' END,
       md5('user-' || (1 + ((value - 1) % 31)))::uuid,
       'COMMENT', md5('operational-target-' || value)::uuid,
       'COMMENT', md5('operational-target-' || value)::uuid, 1,
       decode(md5('operational-a-' || value) || md5('operational-b-' || value), 'hex'),
       '{"targetTitle":"Target","route":null}'::jsonb,
       CASE WHEN value % 3 = 0 THEN 0 WHEN value % 3 = 1 THEN 3 ELSE 8 END,
       NULL, NULL, NULL,
       CASE WHEN value % 3 = 2 THEN clock_timestamp() ELSE NULL END,
       NULL,
       CASE WHEN value % 3 = 1 THEN 'TRANSIENT_DATABASE' WHEN value % 3 = 2 THEN 'INVALID_PAYLOAD' ELSE NULL END,
       CASE WHEN value % 3 IN (1,2) THEN clock_timestamp() ELSE NULL END
FROM generate_series(1, 100000) value;

ANALYZE notifications;
ANALYZE notification_outbox_events;

CREATE TEMP TABLE samples (operation text NOT NULL, elapsed_ms double precision NOT NULL);
DO $$
DECLARE started timestamptz; sample integer; ignored bigint;
BEGIN
  FOR sample IN 1..100 LOOP
    started := clock_timestamp();
    PERFORM id FROM notifications WHERE recipient_user_id = md5('user-1')::uuid
      ORDER BY created_at DESC, id DESC LIMIT 50;
    INSERT INTO samples VALUES ('feed_warm', 1000 * extract(epoch FROM clock_timestamp() - started));
    started := clock_timestamp();
    SELECT count(*) INTO ignored FROM notifications
      WHERE recipient_user_id = md5('user-1')::uuid AND read_at IS NULL;
    INSERT INTO samples VALUES ('unread_count', 1000 * extract(epoch FROM clock_timestamp() - started));
    started := clock_timestamp();
    UPDATE notifications SET read_at = clock_timestamp()
      WHERE id = md5('notification-' || (1 + sample * 2))::uuid
        AND recipient_user_id = md5('user-1')::uuid AND read_at IS NULL;
    INSERT INTO samples VALUES ('mark_one', 1000 * extract(epoch FROM clock_timestamp() - started));
    started := clock_timestamp();
    PERFORM id FROM notification_outbox_events WHERE dead_lettered_at IS NOT NULL
      ORDER BY dead_lettered_at DESC, id DESC LIMIT 50;
    INSERT INTO samples VALUES ('dead_letter_lookup', 1000 * extract(epoch FROM clock_timestamp() - started));
  END LOOP;
END $$;

DO $$
DECLARE started timestamptz; sample integer; owner uuid;
BEGIN
  FOR sample IN 1..30 LOOP
    owner := gen_random_uuid(); started := clock_timestamp();
    WITH candidates AS (
      SELECT id FROM notification_outbox_events
      WHERE processed_at IS NULL AND dead_lettered_at IS NULL
        AND available_at <= clock_timestamp() AND locked_until IS NULL
      ORDER BY available_at, occurred_at, id FOR UPDATE SKIP LOCKED LIMIT 100
    )
    UPDATE notification_outbox_events item SET locked_by = owner, locked_until = clock_timestamp() + interval '30 seconds'
    FROM candidates WHERE item.id = candidates.id;
    INSERT INTO samples VALUES ('worker_claim_100', 1000 * extract(epoch FROM clock_timestamp() - started));
    UPDATE notification_outbox_events SET locked_by = NULL, locked_until = NULL WHERE locked_by = owner;
  END LOOP;
END $$;

SELECT operation, count(*) AS samples,
       round(percentile_cont(0.50) WITHIN GROUP (ORDER BY elapsed_ms)::numeric, 3) AS p50_ms,
       round(percentile_cont(0.95) WITHIN GROUP (ORDER BY elapsed_ms)::numeric, 3) AS p95_ms
FROM samples GROUP BY operation ORDER BY operation;

EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
SELECT id, type, actor_display_snapshot, target_title_snapshot, target_route_snapshot,
       outcome_code, created_at, read_at
FROM notifications WHERE recipient_user_id = md5('user-1')::uuid
ORDER BY created_at DESC, id DESC LIMIT 50;
\echo PLAN_UNREAD_FEED
EXPLAIN (ANALYZE, BUFFERS, WAL, VERBOSE, FORMAT TEXT)
SELECT id, type, actor_display_snapshot, target_title_snapshot, target_route_snapshot,
       outcome_code, created_at, read_at
FROM notifications
WHERE recipient_user_id = md5('user-1')::uuid AND read_at IS NULL
ORDER BY created_at DESC, id DESC LIMIT 50;
\echo PLAN_UNREAD_COUNT
EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
SELECT count(*) FROM notifications WHERE recipient_user_id = md5('user-1')::uuid AND read_at IS NULL;
\echo PLAN_MARK_ONE
BEGIN;
EXPLAIN (ANALYZE, BUFFERS, WAL, VERBOSE, FORMAT TEXT)
WITH viewer AS (
  SELECT EXISTS (SELECT 1 FROM users WHERE id = md5('user-1')::uuid AND status = 'Active' AND deleted_at IS NULL) AS eligible
), updated AS (
  UPDATE notifications SET read_at = statement_timestamp()
  WHERE id = md5('notification-9999')::uuid AND recipient_user_id = md5('user-1')::uuid
    AND read_at IS NULL AND (SELECT eligible FROM viewer) RETURNING 1
)
SELECT (SELECT eligible FROM viewer),
       EXISTS (SELECT 1 FROM notifications WHERE id = md5('notification-9999')::uuid AND recipient_user_id = md5('user-1')::uuid),
       EXISTS (SELECT 1 FROM updated);
ROLLBACK;
\echo PLAN_WORKER_CLAIM
BEGIN;
EXPLAIN (ANALYZE, BUFFERS, WAL, VERBOSE, FORMAT TEXT)
WITH expired_terminal AS (
  UPDATE notification_outbox_events SET dead_lettered_at = statement_timestamp(), last_error_code = 'LEASE_EXPIRED',
    last_error_at = statement_timestamp(), locked_by = NULL, locked_until = NULL
  WHERE processed_at IS NULL AND dead_lettered_at IS NULL AND locked_until <= statement_timestamp()
    AND attempt_count >= 8 RETURNING id
), candidates AS (
  SELECT candidate.id FROM notification_outbox_events candidate
  WHERE candidate.processed_at IS NULL AND candidate.dead_lettered_at IS NULL
    AND candidate.available_at <= statement_timestamp()
    AND (candidate.locked_until IS NULL OR candidate.locked_until <= statement_timestamp())
    AND candidate.attempt_count < 8
    AND NOT EXISTS (SELECT 1 FROM notification_outbox_events earlier
      WHERE earlier.source_aggregate_type = candidate.source_aggregate_type
        AND earlier.source_aggregate_id = candidate.source_aggregate_id
        AND earlier.source_aggregate_version < candidate.source_aggregate_version
        AND earlier.processed_at IS NULL AND earlier.dead_lettered_at IS NULL)
  ORDER BY candidate.available_at, candidate.occurred_at, candidate.id
  FOR UPDATE SKIP LOCKED LIMIT 100
), claimed AS (
  UPDATE notification_outbox_events item SET locked_by = gen_random_uuid(),
    locked_until = statement_timestamp() + interval '30 seconds'
  FROM candidates WHERE item.id = candidates.id RETURNING item.id
)
SELECT id FROM claimed;
ROLLBACK;
\echo PLAN_DEAD_LETTER
EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT)
SELECT id FROM notification_outbox_events WHERE dead_lettered_at IS NOT NULL
ORDER BY dead_lettered_at DESC, id DESC LIMIT 50;
\echo PLAN_ACTOR_PRIVACY
EXPLAIN (VERBOSE, FORMAT TEXT)
UPDATE notifications SET actor_user_id = NULL, actor_display_snapshot = NULL
WHERE actor_user_id = md5('user-32')::uuid;
\echo PLAN_RECIPIENT_PRIVACY
BEGIN;
EXPLAIN (ANALYZE, BUFFERS, WAL, VERBOSE, FORMAT TEXT)
DELETE FROM notifications WHERE recipient_user_id = md5('user-1')::uuid;
ROLLBACK;
\echo PLAN_MATERIALIZATION_INSERT
BEGIN;
EXPLAIN (ANALYZE, BUFFERS, WAL, VERBOSE, FORMAT TEXT)
INSERT INTO notifications
    (id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
     target_type, target_id, target_title_snapshot, target_route_snapshot,
     outcome_code, created_at, read_at, source_event_id, deduplication_key)
VALUES (md5('plan-insert')::uuid, md5('user-1')::uuid, 'COMMENT_REPLY_CREATED',
        md5('user-32')::uuid, 'Actor', 'COMMENT', md5('plan-target')::uuid,
        'Target', NULL, NULL, statement_timestamp(), NULL, md5('plan-source')::uuid,
        decode(md5('plan-a') || md5('plan-b'), 'hex'));
ROLLBACK;

SELECT (SELECT count(*) FROM notifications) AS notifications_global,
       (SELECT count(*) FROM notifications WHERE recipient_user_id = md5('user-1')::uuid) AS notifications_largest_recipient,
       (SELECT count(*) FROM notification_outbox_events WHERE processed_at IS NOT NULL) AS processed_outbox,
       (SELECT count(*) FROM notification_outbox_events WHERE processed_at IS NULL) AS operational_outbox;

UPDATE notifications SET read_at = NULL WHERE recipient_user_id = md5('user-1')::uuid;
VACUUM (ANALYZE) notifications;
DO $$
DECLARE started timestamptz; cutoff timestamptz; affected bigint;
BEGIN
  cutoff := clock_timestamp(); started := clock_timestamp();
  UPDATE notifications SET read_at = cutoff
    WHERE recipient_user_id = md5('user-1')::uuid AND read_at IS NULL AND created_at <= cutoff;
  GET DIAGNOSTICS affected = ROW_COUNT;
  RAISE NOTICE 'mark_all_100k affected=% elapsed_ms=%', affected,
    round((1000 * extract(epoch FROM clock_timestamp() - started))::numeric, 3);

  started := clock_timestamp();
  DELETE FROM notifications WHERE recipient_user_id = md5('user-1')::uuid;
  GET DIAGNOSTICS affected = ROW_COUNT;
  DELETE FROM notification_outbox_events WHERE recipient_user_id = md5('user-1')::uuid;
  RAISE NOTICE 'privacy_recipient_cleanup inbox_rows=% elapsed_ms=%', affected,
    round((1000 * extract(epoch FROM clock_timestamp() - started))::numeric, 3);
END $$;
'@
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $fixtureSql | docker exec --interactive $containerName psql --username novelverse --dbname $databaseName
    $fixtureExitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousErrorAction
    if ($fixtureExitCode -ne 0) { throw 'Target-scale fixture or measurements failed.' }
}
finally {
    docker rm --force $containerName *> $null
}
