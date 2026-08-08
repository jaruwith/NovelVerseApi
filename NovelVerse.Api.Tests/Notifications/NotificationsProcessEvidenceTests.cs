using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using NovelVerse.Domain.Entities;
using NovelVerse.Infrastructure.Authentication;
using NovelVerse.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit.Abstractions;

namespace NovelVerse.Api.Tests.Notifications;

[Collection("Notifications process evidence")]
public sealed class NotificationsProcessEvidenceTests(ITestOutputHelper output)
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(35);
    private static readonly string CurrentKey = Convert.ToBase64String(SHA256.HashData("process-evidence-current"u8));
    private static readonly string PreviousKey = Convert.ToBase64String(SHA256.HashData("process-evidence-previous"u8));
    private static readonly string MismatchedKey = Convert.ToBase64String(SHA256.HashData("process-evidence-mismatch"u8));
    private const string JwtKey = "process-evidence-jwt-signing-key-with-at-least-thirty-two-bytes";

    [Fact]
    public async Task ReleaseProcessesProveHostedWorkersCursorInteroperabilityAndAllHttpLimiters()
    {
        var runId = Guid.NewGuid().ToString("N");
        await using var fixture = await ProcessFixture.CreateAsync(runId);
        var firstUser = await fixture.SeedActiveUserAsync("first");
        var secondUser = await fixture.SeedActiveUserAsync("second");
        var firstToken = Token(firstUser);
        var secondToken = Token(secondUser);
        await fixture.SeedInboxAsync(firstUser, 8);

        await using var apiA = await fixture.StartApiAsync("worker-a", worker: true,
            barriers: ["after_claim_commit"]);
        await using var apiB = await fixture.StartApiAsync("worker-b", worker: true,
            barriers: ["after_claim_commit"]);
        Assert.NotEqual(apiA.ProcessId, apiB.ProcessId);

        var workload = await fixture.SeedHostedWorkerWorkloadAsync(firstUser, secondUser);
        var aClaim = await fixture.WaitForStageAsync("worker-a", "after_claim_commit");
        var bClaim = await fixture.WaitForStageAsync("worker-b", "after_claim_commit");
        Assert.NotEqual(aClaim.EventId, bClaim.EventId);
        Assert.NotEqual(aClaim.OwnerId, bClaim.OwnerId);
        Assert.Equal(aClaim.OwnerId, await fixture.LockedOwnerAsync(aClaim.EventId));
        Assert.Equal(bClaim.OwnerId, await fixture.LockedOwnerAsync(bClaim.EventId));
        output.WriteLine($"Hosted workers: PID {apiA.ProcessId}/owner {aClaim.OwnerId:D}; PID {apiB.ProcessId}/owner {bClaim.OwnerId:D}.");

        await fixture.ReleaseAndDrainAsync(workload.AllEventIds);
        Assert.Equal(workload.ExpectedMaterialized, await fixture.MaterializedCountAsync(workload.AllEventIds));
        Assert.Equal(1, await fixture.DeadLetterCountAsync(workload.PoisonEventId));
        Assert.Equal(0, await fixture.DuplicateInboxCountAsync());
        var aMaterialized = await fixture.ObservationCountAsync(
            "worker-a", "after_materialization_commit", workload.AllEventIds);
        var bMaterialized = await fixture.ObservationCountAsync(
            "worker-b", "after_materialization_commit", workload.AllEventIds);
        Assert.True(aMaterialized > 0 && bMaterialized > 0);
        Assert.Equal(workload.ExpectedMaterialized, aMaterialized + bMaterialized);
        output.WriteLine($"Hosted materialization distribution: worker-a={aMaterialized}; worker-b={bMaterialized}.");

        var pageA = await GetPageAsync(apiA.Client, firstToken, pageSize: 2);
        Assert.NotNull(pageA.Cursor);
        var pageOnB = await GetPageAsync(apiB.Client, firstToken, pageSize: 2, cursor: pageA.Cursor);
        Assert.Equal(2, pageOnB.Count);
        var pageB = await GetPageAsync(apiB.Client, firstToken, pageSize: 3);
        Assert.NotNull(pageB.Cursor);
        Assert.Equal(3, (await GetPageAsync(apiA.Client, firstToken, 3, pageB.Cursor)).Count);

        await using (var previousIssuer = await fixture.StartApiAsync("cursor-previous", worker: false,
                         currentKeyId: "previous-v1", currentKey: PreviousKey, previousKey: null))
        {
            var previousCursor = (await GetPageAsync(previousIssuer.Client, firstToken, 2)).Cursor;
            Assert.NotNull(previousCursor);
            Assert.Equal(HttpStatusCode.OK,
                (await FeedAsync(apiA.Client, firstToken, 2, previousCursor)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest,
            (await FeedAsync(apiB.Client, firstToken, 2, Tamper(pageA.Cursor!))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await FeedAsync(apiB.Client, secondToken, 2, pageA.Cursor)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await FeedAsync(apiB.Client, firstToken, 2, pageA.Cursor, "UNREAD")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await FeedAsync(apiB.Client, firstToken, 3, pageA.Cursor)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await FeedAsync(apiB.Client, firstToken, 2, pageA.Cursor + "=")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await FeedAsync(apiB.Client, firstToken, 2, ReplaceKeyId(pageA.Cursor!, "unknown-v1"))).StatusCode);

        await using (var mismatch = await fixture.StartApiAsync("cursor-mismatch", worker: false,
                         currentKeyId: "mismatch-v1", currentKey: MismatchedKey, previousKey: null))
            Assert.Equal(HttpStatusCode.BadRequest,
                (await FeedAsync(mismatch.Client, firstToken, 2, pageA.Cursor)).StatusCode);

        var staleResume = await fixture.SeedOutboxAsync(firstUser, secondUser, valid: true);
        var staleClaim = await fixture.WaitForAnyStageAsync("after_claim_commit", staleResume);
        var staleOwner = staleClaim.ProcessLabel == "worker-a" ? apiA : apiB;
        var replacementOwner = staleClaim.ProcessLabel == "worker-a" ? apiB : apiA;
        await fixture.ExpireLeaseAsync(staleResume);
        await fixture.WaitUntilAsync(async () =>
        {
            await fixture.ReleaseStageAsync(replacementOwner.Label, "after_claim_commit", releaseAll: true);
            return await fixture.IsProcessedAsync(staleResume);
        });
        await fixture.ReleaseStageAsync(staleOwner.Label, "after_claim_commit", releaseAll: true);
        await fixture.WaitForStageAsync(staleOwner.Label, "before_guarded_start", staleResume);
        Assert.Equal(1, await fixture.InboxCountForSourceAsync(staleResume));
        Assert.Null(await fixture.LockedOwnerAsync(staleResume));

        var abandoned = await fixture.SeedOutboxAsync(firstUser, secondUser, valid: true);
        var claimant = await fixture.WaitForAnyStageAsync("after_claim_commit", abandoned);
        var killed = claimant.ProcessLabel == "worker-a" ? apiA : apiB;
        var survivor = claimant.ProcessLabel == "worker-a" ? apiB : apiA;
        await killed.HardKillAsync();
        await fixture.ReleaseStageAsync(survivor.Label, "after_claim_commit", releaseAll: true);
        await fixture.WaitUntilAsync(async () =>
        {
            await fixture.ReleaseStageAsync(survivor.Label, "after_claim_commit", releaseAll: true);
            return await fixture.IsProcessedAsync(abandoned);
        });
        Assert.Equal(1, await fixture.InboxCountForSourceAsync(abandoned));
        output.WriteLine($"Failover: killed PID {killed.ProcessId}; surviving PID {survivor.ProcessId} recovered event {abandoned:D}.");

        await using var rateApi = await fixture.StartApiAsync("rate", worker: false,
            feedLimit: 2, unreadLimit: 2, markOneLimit: 2, markAllLimit: 1);
        await AssertLimiterAsync(fixture, rateApi.Client, "feed", firstToken, secondToken,
            () => FeedAsync(rateApi.Client, firstToken, 20, null));
        await AssertLimiterAsync(fixture, rateApi.Client, "unread", firstToken, secondToken,
            () => SendAsync(rateApi.Client, firstToken, HttpMethod.Get, "/api/v1/notifications/unread-count"));
        var markRows = await fixture.SeedInboxAsync(firstUser, 3);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(rateApi.Client, firstToken, HttpMethod.Put,
            $"/api/v1/notifications/{markRows[0]:D}/read")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(rateApi.Client, firstToken, HttpMethod.Put,
            $"/api/v1/notifications/{markRows[1]:D}/read")).StatusCode);
        var markOneBefore = await fixture.SqlEvidenceCountAsync("rate", "mark_one");
        await AssertRejectedAsync(await SendAsync(rateApi.Client, firstToken, HttpMethod.Put,
            $"/api/v1/notifications/{markRows[2]:D}/read"));
        Assert.Equal(markOneBefore, await fixture.SqlEvidenceCountAsync("rate", "mark_one"));
        Assert.True(await fixture.IsUnreadAsync(markRows[2]));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await SendAsync(rateApi.Client, secondToken, HttpMethod.Put,
            $"/api/v1/notifications/{markRows[2]:D}/read")).StatusCode);

        _ = await fixture.SeedInboxAsync(firstUser, 2);
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendAsync(rateApi.Client, firstToken, HttpMethod.Put, "/api/v1/notifications/read-all")).StatusCode);
        var postLimit = (await fixture.SeedInboxAsync(firstUser, 1))[0];
        var markAllBefore = await fixture.SqlEvidenceCountAsync("rate", "mark_all");
        await AssertRejectedAsync(await SendAsync(
            rateApi.Client, firstToken, HttpMethod.Put, "/api/v1/notifications/read-all"));
        Assert.Equal(markAllBefore, await fixture.SqlEvidenceCountAsync("rate", "mark_all"));
        Assert.True(await fixture.IsUnreadAsync(postLimit));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await SendAsync(
            rateApi.Client, secondToken, HttpMethod.Put, "/api/v1/notifications/read-all")).StatusCode);
    }

    [Fact]
    public async Task CrashBoundariesRecoverWithoutLostOrDuplicateNotifications()
    {
        var runId = Guid.NewGuid().ToString("N");
        await using var fixture = await ProcessFixture.CreateAsync(runId);
        var recipient = await fixture.SeedActiveUserAsync("recipient");
        var actor = await fixture.SeedActiveUserAsync("actor");
        var stages = new[]
        {
            "before_claim_commit", "after_claim_commit", "before_guarded_start",
            "after_guarded_start", "before_materialization", "after_advisory_lock",
            "before_atomic_materialization", "after_atomic_materialization_before_commit",
            "after_materialization_commit"
        };

        foreach (var stage in stages)
        {
            var eventId = await fixture.SeedOutboxAsync(recipient, actor, valid: true);
            await using var crashing = await fixture.StartApiAsync($"crash-{Array.IndexOf(stages, stage)}",
                worker: true, barriers: [stage]);
            await fixture.WaitForStageAsync(crashing.Label, stage, eventId);
            await crashing.HardKillAsync();
            await fixture.ExpireLeaseAsync(eventId);
            await using var recovery = await fixture.StartApiAsync($"recover-{Array.IndexOf(stages, stage)}", worker: true);
            await fixture.WaitUntilAsync(async () => await fixture.IsProcessedAsync(eventId));
            Assert.Equal(1, await fixture.InboxCountForSourceAsync(eventId));
            Assert.Null(await fixture.LockedOwnerAsync(eventId));
        }

        var retry = await fixture.SeedOutboxAsync(recipient, actor, valid: true);
        await using (var retryBoundary = await fixture.StartApiAsync("retry-boundary", worker: true,
                         barriers: ["before_atomic_materialization", "before_retry_transition"]))
        {
            await fixture.WaitForStageAsync(retryBoundary.Label, "before_atomic_materialization", retry);
            await fixture.RenameNotificationsTableAsync(faulted: true);
            try
            {
                await fixture.ReleaseStageAsync(retryBoundary.Label, "before_atomic_materialization");
                await fixture.WaitForStageAsync(retryBoundary.Label, "before_retry_transition", retry);
            }
            finally
            {
                await fixture.RenameNotificationsTableAsync(faulted: false);
            }

            await fixture.ReleaseStageAsync(retryBoundary.Label, "before_retry_transition");
            await fixture.WaitUntilAsync(async () => await fixture.IsRetryAsync(retry, expectedAttemptCount: 1));
            await retryBoundary.HardKillAsync();
        }

        await fixture.MakeAvailableNowAsync(retry);
        await using (var retryRecovery = await fixture.StartApiAsync("retry-recovery", worker: true))
            await fixture.WaitUntilAsync(async () => await fixture.IsProcessedAsync(retry));
        Assert.Equal(1, await fixture.InboxCountForSourceAsync(retry));

        var deadLetter = await fixture.SeedOutboxAsync(recipient, actor, valid: false, attemptCount: 7);
        await using (var boundary = await fixture.StartApiAsync("dead-letter-boundary", worker: true,
                         barriers: ["before_dead_letter_transition"]))
        {
            await fixture.WaitForStageAsync(boundary.Label, "before_dead_letter_transition", deadLetter);
            await boundary.HardKillAsync();
        }
        await fixture.ExpireLeaseAsync(deadLetter);
        await using (var replacement = await fixture.StartApiAsync("dead-letter-recovery", worker: true))
            await fixture.WaitUntilAsync(async () => await fixture.IsDeadLetteredAsync(deadLetter));
        Assert.Equal(8, await fixture.AttemptCountAsync(deadLetter));
        Assert.Equal(0, await fixture.InboxCountForSourceAsync(deadLetter));
    }

    private static async Task AssertLimiterAsync(
        ProcessFixture fixture,
        HttpClient client,
        string operation,
        string firstToken,
        string secondToken,
        Func<Task<HttpResponseMessage>> request)
    {
        var limit = operation == "mark_all" ? 1 : 2;
        for (var index = 0; index < limit; index++)
            Assert.True((await request()).IsSuccessStatusCode);
        var before = await fixture.SqlEvidenceCountAsync("rate", operation);
        using var rejected = await request();
        await AssertRejectedAsync(rejected);
        Assert.Equal(before, await fixture.SqlEvidenceCountAsync("rate", operation));

        var path = operation switch
        {
            "feed" => "/api/v1/notifications",
            "unread" => "/api/v1/notifications/unread-count",
            "mark_one" => "/api/v1/notifications/00000000-0000-0000-0000-000000000001/read",
            _ => "/api/v1/notifications/read-all"
        };
        using var independent = await SendAsync(client, secondToken,
            operation is "feed" or "unread" ? HttpMethod.Get : HttpMethod.Put, path);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, independent.StatusCode);
    }

    private static async Task AssertRejectedAsync(HttpResponseMessage rejected)
    {
        using (rejected)
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
            Assert.True(rejected.Headers.TryGetValues("Retry-After", out var values));
            Assert.True(int.TryParse(values.Single(), out var retry) && retry > 0);
            using var body = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
            Assert.Equal(429, body.RootElement.GetProperty("status").GetInt32());
        }
    }

    private static string Token(Guid userId)
    {
        var user = new User(userId, DateTimeOffset.UtcNow);
        user.Activate(DateTimeOffset.UtcNow);
        return new JwtTokenService(Options.Create(new JwtOptions
        {
            Issuer = "NovelVerse.Api", Audience = "NovelVerse.Client", SigningKey = JwtKey,
            AccessTokenMinutes = 30, RefreshTokenDays = 1
        })).CreateTokenPair(user).AccessToken;
    }

    private static async Task<(int Count, string? Cursor)> GetPageAsync(
        HttpClient client, string token, int pageSize, string? cursor = null)
    {
        using var response = await FeedAsync(client, token, pageSize, cursor);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (json.RootElement.GetProperty("items").GetArrayLength(),
            json.RootElement.GetProperty("nextCursor").ValueKind == JsonValueKind.Null
                ? null : json.RootElement.GetProperty("nextCursor").GetString());
    }

    private static Task<HttpResponseMessage> FeedAsync(
        HttpClient client, string token, int pageSize, string? cursor, string filter = "ALL") =>
        SendAsync(client, token, HttpMethod.Get,
            $"/api/v1/notifications?filter={filter}&pageSize={pageSize}" +
            (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"));

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string token, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private static string Tamper(string cursor) =>
        cursor[..^1] + (cursor[^1] == 'A' ? 'B' : 'A');

    private static string ReplaceKeyId(string cursor, string replacement)
    {
        var bytes = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.DecodeBytes(cursor);
        var payload = Encoding.UTF8.GetString(bytes, 0, bytes.Length - 32)
            .Replace("\"k\":\"current-v1\"", $"\"k\":\"{replacement}\"", StringComparison.Ordinal);
        return Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(
            Encoding.UTF8.GetBytes(payload).Concat(bytes[^32..]).ToArray());
    }

    private sealed class ProcessFixture : IAsyncDisposable
    {
        private readonly PostgreSqlContainer _postgres;
        private readonly string _runId;
        private readonly string _assembly;
        private readonly string _tempRoot;
        private readonly List<ApiProcess> _processes = [];
        public string ConnectionString => _postgres.GetConnectionString();

        private ProcessFixture(PostgreSqlContainer postgres, string runId, string assembly, string tempRoot)
        { _postgres = postgres; _runId = runId; _assembly = assembly; _tempRoot = tempRoot; }

        public static async Task<ProcessFixture> CreateAsync(string runId)
        {
            var root = FindRepositoryRoot();
            var postgres = new PostgreSqlBuilder("postgres:16-alpine")
                .WithDatabase($"notifications_process_{runId[..10]}")
                .WithUsername("notifications_process")
                .WithPassword($"process-{Guid.NewGuid():N}").Build();
            await postgres.StartAsync();
            var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
                .UseNpgsql(postgres.GetConnectionString()).Options;
            await using (var db = new NovelVerseDbContext(options)) await db.Database.MigrateAsync();
            await using var connection = new NpgsqlConnection(postgres.GetConnectionString());
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("""
                CREATE TABLE notification_process_evidence (
                    run_id text NOT NULL, process_label text NOT NULL, stage text NOT NULL,
                    event_id uuid NOT NULL, owner_id uuid NOT NULL, reached_at timestamptz NOT NULL,
                    released boolean NOT NULL,
                    PRIMARY KEY (run_id, process_label, stage, event_id));
                CREATE TABLE notification_sql_evidence (
                    run_id text NOT NULL, process_label text NOT NULL, operation text NOT NULL,
                    command_count bigint NOT NULL,
                    PRIMARY KEY (run_id, process_label, operation));
                """, connection);
            await command.ExecuteNonQueryAsync();
            var temp = Path.Combine(Path.GetTempPath(), $"novelverse-notifications-process-{runId}");
            Directory.CreateDirectory(temp);
            return new ProcessFixture(postgres, runId,
                Path.Combine(root, "NovelVerse.Api", "bin", "Release", "net10.0", "NovelVerse.Api.dll"), temp);
        }

        public async Task<Guid> SeedActiveUserAsync(string label)
        {
            var id = Guid.NewGuid();
            await ExecuteAsync("""
                INSERT INTO users (id,status,role,activated_at,created_at,updated_at)
                VALUES (@id,'Active','User',statement_timestamp(),statement_timestamp(),statement_timestamp())
                """, new NpgsqlParameter("id", id));
            return id;
        }

        public async Task<Guid[]> SeedInboxAsync(Guid recipient, int count)
        {
            var ids = new Guid[count];
            for (var i = 0; i < count; i++)
            {
                ids[i] = Guid.NewGuid();
                await ExecuteAsync("""
                    INSERT INTO notifications
                      (id,recipient_user_id,type,target_type,target_id,target_title_snapshot,
                       created_at,source_event_id,deduplication_key)
                    VALUES (@id,@recipient,'COMMENT_REPLY_CREATED','COMMENT',gen_random_uuid(),'Target',
                            statement_timestamp() - @offset * interval '1 second',gen_random_uuid(),@dedupe)
                    """, new NpgsqlParameter("id", ids[i]), new NpgsqlParameter("recipient", recipient),
                    new NpgsqlParameter("offset", i), new NpgsqlParameter("dedupe", SHA256.HashData(ids[i].ToByteArray())));
            }
            return ids;
        }

        public async Task<Workload> SeedHostedWorkerWorkloadAsync(Guid recipient, Guid actor)
        {
            var valid1 = await SeedOutboxAsync(recipient, actor, true);
            var valid2 = await SeedOutboxAsync(recipient, actor, true);
            var duplicate = await SeedOutboxAsync(recipient, actor, true);
            await ExecuteAsync("""
                INSERT INTO notifications
                  (id,recipient_user_id,type,actor_user_id,actor_display_snapshot,target_type,target_id,
                   target_title_snapshot,created_at,source_event_id,deduplication_key)
                SELECT gen_random_uuid(),recipient_user_id,event_type,actor_user_id,actor_display_snapshot,
                       target_type,target_id,'Target',occurred_at,id,deduplication_key
                FROM notification_outbox_events WHERE id=@id
                """, new NpgsqlParameter("id", duplicate));
            var poison = await SeedOutboxAsync(recipient, actor, false);
            return new Workload([valid1, valid2, duplicate, poison], poison, 3);
        }

        public async Task<Guid> SeedOutboxAsync(Guid recipient, Guid actor, bool valid, int attemptCount = 0)
        {
            var id = Guid.NewGuid();
            await ExecuteAsync("""
                INSERT INTO notification_outbox_events
                  (id,event_type,schema_version,occurred_at,available_at,actor_user_id,
                   actor_display_snapshot,recipient_user_id,target_type,target_id,
                   source_aggregate_type,source_aggregate_id,source_aggregate_version,
                   deduplication_key,payload,attempt_count)
                VALUES (@id,'COMMENT_REPLY_CREATED',1,statement_timestamp(),statement_timestamp(),@actor,
                        'Actor',@recipient,'COMMENT',gen_random_uuid(),'COMMENT',gen_random_uuid(),1,
                        @dedupe,@payload::jsonb,@attempt)
                """, new NpgsqlParameter("id", id), new NpgsqlParameter("actor", actor),
                new NpgsqlParameter("recipient", recipient),
                new NpgsqlParameter("dedupe", SHA256.HashData(id.ToByteArray())),
                new NpgsqlParameter("payload", valid ? "{\"targetTitle\":\"Target\",\"route\":null}" : "{\"unknown\":true}"),
                new NpgsqlParameter("attempt", attemptCount));
            return id;
        }

        public async Task<ApiProcess> StartApiAsync(
            string label, bool worker, string[]? barriers = null,
            string currentKeyId = "current-v1", string? currentKey = null, string? previousKey = "__DEFAULT__",
            int feedLimit = 1000, int unreadLimit = 1000, int markOneLimit = 1000, int markAllLimit = 1000)
        {
            var port = FreePort();
            var info = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Path.GetDirectoryName(_assembly)!, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            info.ArgumentList.Add(_assembly);
            void Env(string key, string value) => info.Environment[key] = value;
            Env("ASPNETCORE_ENVIRONMENT", "Development"); Env("DOTNET_ENVIRONMENT", "Development");
            Env("ASPNETCORE_URLS", $"http://127.0.0.1:{port}");
            Env("ConnectionStrings__NovelVerse", ConnectionString);
            Env("Jwt__Issuer", "NovelVerse.Api"); Env("Jwt__Audience", "NovelVerse.Client"); Env("Jwt__SigningKey", JwtKey);
            Env("MediaStorage__LocalRoot", Path.Combine(_tempRoot, label));
            Env("Notifications__Worker__Enabled", worker.ToString());
            Env("Notifications__Worker__PollIntervalMilliseconds", "100"); Env("Notifications__Worker__BatchSize", "1");
            Env("Notifications__Worker__Concurrency", "1"); Env("Notifications__Worker__LeaseSeconds", "10");
            Env("Notifications__Worker__RenewalSeconds", "3");
            Env("Notifications__Cursor__CurrentKeyId", currentKeyId);
            Env("Notifications__Cursor__CurrentKeyBase64", currentKey ?? CurrentKey);
            if (previousKey == "__DEFAULT__") previousKey = PreviousKey;
            if (previousKey is not null) Env("Notifications__Cursor__PreviousKeys__previous-v1", previousKey);
            Env("Notifications__ProcessEvidence__Enabled", "true"); Env("Notifications__ProcessEvidence__RunId", _runId);
            Env("Notifications__ProcessEvidence__ProcessLabel", label); Env("Notifications__ProcessEvidence__BarrierTimeoutSeconds", "35");
            foreach (var (stage, index) in (barriers ?? []).Select((stage, index) => (stage, index)))
                Env($"Notifications__ProcessEvidence__BarrierStages__{index}", stage);
            Env("RateLimits__FeedPermitLimit", feedLimit.ToString()); Env("RateLimits__UnreadPermitLimit", unreadLimit.ToString());
            Env("RateLimits__MarkOnePermitLimit", markOneLimit.ToString()); Env("RateLimits__MarkAllPermitLimit", markAllLimit.ToString());
            Env("RateLimits__WindowSeconds", "60"); Env("RateLimits__MaxPartitions", "128"); Env("RateLimits__IdleEvictionSeconds", "120");
            var process = Process.Start(info) ?? throw new InvalidOperationException("Release API did not start.");
            var api = new ApiProcess(label, process, new Uri($"http://127.0.0.1:{port}"));
            _processes.Add(api);
            await api.WaitHealthyAsync();
            return api;
        }

        public Task<Observation> WaitForStageAsync(string label, string stage, Guid? eventId = null) =>
            WaitForObservationAsync(label, stage, eventId);

        public async Task<Observation> WaitForAnyStageAsync(string stage, Guid eventId)
        {
            Observation? found = null;
            await WaitUntilAsync(async () =>
            {
                found = await FindObservationAsync(null, stage, eventId);
                return found is not null;
            });
            return found!;
        }

        private async Task<Observation> WaitForObservationAsync(string label, string stage, Guid? eventId)
        {
            Observation? found = null;
            await WaitUntilAsync(async () =>
            {
                found = await FindObservationAsync(label, stage, eventId);
                return found is not null;
            });
            return found!;
        }

        private async Task<Observation?> FindObservationAsync(string? label, string stage, Guid? eventId)
        {
            await using var connection = new NpgsqlConnection(ConnectionString); await connection.OpenAsync();
            await using var command = new NpgsqlCommand("""
                SELECT process_label,event_id,owner_id FROM notification_process_evidence
                WHERE run_id=@run AND stage=@stage
                  AND (@label IS NULL OR process_label=@label)
                  AND (@event IS NULL OR event_id=@event)
                ORDER BY reached_at LIMIT 1
                """, connection);
            command.Parameters.AddWithValue("run", _runId); command.Parameters.AddWithValue("stage", stage);
            command.Parameters.Add(new NpgsqlParameter("label", NpgsqlDbType.Text)
                { Value = (object?)label ?? DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter("event", NpgsqlDbType.Uuid)
                { Value = (object?)eventId ?? DBNull.Value });
            await using var reader = await command.ExecuteReaderAsync();
            return await reader.ReadAsync() ? new(reader.GetString(0), reader.GetGuid(1), reader.GetGuid(2)) : null;
        }

        public Task ReleaseStageAsync(string label, string stage, bool releaseAll = false) => ExecuteAsync("""
            UPDATE notification_process_evidence SET released=TRUE
            WHERE run_id=@run AND process_label=@label AND stage=@stage
              AND (@all OR released=FALSE)
            """, new NpgsqlParameter("run", _runId), new NpgsqlParameter("label", label),
            new NpgsqlParameter("stage", stage), new NpgsqlParameter("all", releaseAll));

        public async Task ReleaseAndDrainAsync(Guid[] eventIds)
        {
            await WaitUntilAsync(async () =>
            {
                await ExecuteAsync("UPDATE notification_process_evidence SET released=TRUE WHERE run_id=@run AND released=FALSE",
                    new NpgsqlParameter("run", _runId));
                return await TerminalCountAsync(eventIds) == eventIds.Length;
            });
        }

        public async Task WaitUntilAsync(Func<Task<bool>> predicate)
        {
            var deadline = DateTimeOffset.UtcNow + WaitTimeout;
            while (DateTimeOffset.UtcNow < deadline)
            {
                if (await predicate()) return;
                await Task.Delay(20);
            }
            throw new TimeoutException("Process evidence condition did not become observable.");
        }

        public Task ExpireLeaseAsync(Guid id) => ExecuteAsync("""
            UPDATE notification_outbox_events
            SET locked_until=CASE WHEN locked_by IS NULL THEN NULL
                                  ELSE statement_timestamp() END
            WHERE id=@id AND processed_at IS NULL AND dead_lettered_at IS NULL
            """, new NpgsqlParameter("id", id));
        public Task MakeAvailableNowAsync(Guid id) => ExecuteAsync("""
            UPDATE notification_outbox_events SET available_at=statement_timestamp()
            WHERE id=@id AND processed_at IS NULL AND dead_lettered_at IS NULL
            """, new NpgsqlParameter("id", id));
        public Task RenameNotificationsTableAsync(bool faulted) => ExecuteAsync(faulted
            ? "ALTER TABLE notifications RENAME TO notifications_process_evidence_fault"
            : "ALTER TABLE notifications_process_evidence_fault RENAME TO notifications");
        public Task<Guid?> LockedOwnerAsync(Guid id) => ScalarAsync<Guid?>(
            "SELECT locked_by FROM notification_outbox_events WHERE id=@id", new NpgsqlParameter("id", id));
        public Task<bool> IsProcessedAsync(Guid id) => ScalarAsync<bool>(
            "SELECT processed_at IS NOT NULL FROM notification_outbox_events WHERE id=@id", new NpgsqlParameter("id", id));
        public Task<bool> IsDeadLetteredAsync(Guid id) => ScalarAsync<bool>(
            "SELECT dead_lettered_at IS NOT NULL FROM notification_outbox_events WHERE id=@id", new NpgsqlParameter("id", id));
        public Task<int> AttemptCountAsync(Guid id) => ScalarAsync<int>(
            "SELECT attempt_count FROM notification_outbox_events WHERE id=@id", new NpgsqlParameter("id", id));
        public Task<bool> IsRetryAsync(Guid id, int expectedAttemptCount) => ScalarAsync<bool>("""
            SELECT attempt_count=@attempt_count
               AND processed_at IS NULL
               AND dead_lettered_at IS NULL
               AND locked_by IS NULL
               AND locked_until IS NULL
               AND last_error_code='TRANSIENT_DATABASE'
            FROM notification_outbox_events WHERE id=@id
            """, new NpgsqlParameter("id", id), new NpgsqlParameter("attempt_count", expectedAttemptCount));
        public Task<int> InboxCountForSourceAsync(Guid id) => ScalarAsync<int>(
            "SELECT count(*)::int FROM notifications WHERE source_event_id=@id", new NpgsqlParameter("id", id));
        public Task<bool> NotificationExistsAsync(Guid id) => ScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM notifications WHERE id=@id)", new NpgsqlParameter("id", id));
        public Task<bool> IsUnreadAsync(Guid id) => ScalarAsync<bool>(
            "SELECT read_at IS NULL FROM notifications WHERE id=@id", new NpgsqlParameter("id", id));
        public Task<int> MaterializedCountAsync(Guid[] ids) => ScalarAsync<int>(
            "SELECT count(*)::int FROM notification_outbox_events WHERE id=ANY(@ids) AND processed_at IS NOT NULL",
            new NpgsqlParameter("ids", ids));
        public Task<int> DeadLetterCountAsync(Guid id) => ScalarAsync<int>(
            "SELECT count(*)::int FROM notification_outbox_events WHERE id=@id AND dead_lettered_at IS NOT NULL",
            new NpgsqlParameter("id", id));
        public Task<int> DuplicateInboxCountAsync() => ScalarAsync<int>("""
            SELECT count(*)::int FROM (SELECT source_event_id FROM notifications GROUP BY source_event_id HAVING count(*)>1) d
            """);
        private Task<int> TerminalCountAsync(Guid[] ids) => ScalarAsync<int>("""
            SELECT count(*)::int FROM notification_outbox_events
            WHERE id=ANY(@ids) AND (processed_at IS NOT NULL OR dead_lettered_at IS NOT NULL)
            """, new NpgsqlParameter("ids", ids));
        public Task<long> SqlEvidenceCountAsync(string label, string operation) => ScalarAsync<long>("""
            SELECT COALESCE((SELECT command_count FROM notification_sql_evidence
              WHERE run_id=@run AND process_label=@label AND operation=@operation),0)
            """, new NpgsqlParameter("run", _runId), new NpgsqlParameter("label", label), new NpgsqlParameter("operation", operation));
        public Task<int> ObservationCountAsync(string label, string stage, Guid[] eventIds) => ScalarAsync<int>("""
            SELECT count(*)::int FROM notification_process_evidence
            WHERE run_id=@run AND process_label=@label AND stage=@stage AND event_id=ANY(@event_ids)
            """, new NpgsqlParameter("run", _runId), new NpgsqlParameter("label", label),
            new NpgsqlParameter("stage", stage), new NpgsqlParameter("event_ids", eventIds));

        private async Task ExecuteAsync(string sql, params NpgsqlParameter[] parameters)
        {
            await using var connection = new NpgsqlConnection(ConnectionString); await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection); command.Parameters.AddRange(parameters);
            await command.ExecuteNonQueryAsync();
        }

        private async Task<T> ScalarAsync<T>(string sql, params NpgsqlParameter[] parameters)
        {
            await using var connection = new NpgsqlConnection(ConnectionString); await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection); command.Parameters.AddRange(parameters);
            var value = await command.ExecuteScalarAsync();
            if (value is DBNull or null) return default!;
            return (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var process in _processes) await process.DisposeAsync();
            await _postgres.DisposeAsync();
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port;
        }
        private static string FindRepositoryRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "NovelVerseApi.slnx"))) return dir.FullName;
            throw new DirectoryNotFoundException("NovelVerseApi repository root was not found.");
        }
    }

    private sealed class ApiProcess : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _stdout;
        private readonly Task<string> _stderr;
        private bool _disposed;
        public string Label { get; }
        public int ProcessId => _process.Id;
        public HttpClient Client { get; }
        public ApiProcess(string label, Process process, Uri address)
        {
            Label = label; _process = process; Client = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };
            _stdout = process.StandardOutput.ReadToEndAsync(); _stderr = process.StandardError.ReadToEndAsync();
        }
        public async Task WaitHealthyAsync()
        {
            var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
            while (DateTimeOffset.UtcNow < deadline)
            {
                if (_process.HasExited) throw new InvalidOperationException($"Release API {Label} exited: {await _stderr}");
                try { if ((await Client.GetAsync("/api/v1/health")).IsSuccessStatusCode) return; } catch (HttpRequestException) { }
                await Task.Delay(50);
            }
            throw new TimeoutException($"Release API {Label} was not healthy.");
        }
        public async Task HardKillAsync()
        {
            if (_disposed) return;
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            Client.Dispose();
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            await Task.WhenAll(_stdout, _stderr);
            _process.Dispose();
        }
    }

    private sealed record Workload(Guid[] AllEventIds, Guid PoisonEventId, int ExpectedMaterialized);
    private sealed record Observation(string ProcessLabel, Guid EventId, Guid OwnerId);
}

[CollectionDefinition("Notifications process evidence", DisableParallelization = true)]
public sealed class NotificationsProcessEvidenceCollection;
