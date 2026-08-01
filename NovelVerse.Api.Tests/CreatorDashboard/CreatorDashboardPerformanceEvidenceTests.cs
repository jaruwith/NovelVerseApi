using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Domain.Entities;
using NovelVerse.Infrastructure.Authentication;
using NovelVerse.Infrastructure.Persistence;
using NovelVerse.Infrastructure.Queries;
using Testcontainers.PostgreSql;
using Xunit.Abstractions;

namespace NovelVerse.Api.Tests.CreatorDashboard;

public sealed class CreatorDashboardPerformanceEvidenceTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 7, 29, 12, 00, 00, TimeSpan.Zero);
    private static readonly Guid OwnerId =
        Guid.Parse("13000000-0000-0000-0000-000000000001");
    private const string EvidencePathName =
        "novelverse-epic13b-dashboard-performance-evidence.json";

    [Fact]
    public async Task DisposablePostgreSqlScalePlansAndEndpointLatency()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("NOVELVERSE_RUN_DASHBOARD_SCALE"),
                "1",
                StringComparison.Ordinal))
            return;

        var percent = int.TryParse(
            Environment.GetEnvironmentVariable("NOVELVERSE_DASHBOARD_SCALE_PERCENT"),
            out var requested)
            ? Math.Clamp(requested, 1, 100)
            : 100;
        var scale = Scale.ForPercent(percent);
        var runId = Guid.NewGuid().ToString("N")[..10];
        await using var postgres = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase($"novelverse_dashboard_scale_{runId}")
            .WithUsername("novelverse_scale")
            .WithPassword($"scale-proof-{Guid.NewGuid():N}")
            .Build();

        var total = Stopwatch.StartNew();
        await postgres.StartAsync();
        var connectionString = postgres.GetConnectionString();
        var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        await using (var migrationDb = new NovelVerseDbContext(options))
        {
            Assert.False((await migrationDb.Database.GetAppliedMigrationsAsync()).Any());
            await migrationDb.Database.MigrateAsync();
            Assert.Empty(await migrationDb.Database.GetPendingMigrationsAsync());
        }

        var seed = Stopwatch.StartNew();
        await Seed(connectionString, scale);
        seed.Stop();
        var testProposedIndexes = string.Equals(
            Environment.GetEnvironmentVariable(
                "NOVELVERSE_DASHBOARD_TEST_PROPOSED_INDEXES"),
            "1",
            StringComparison.Ordinal);
        if (testProposedIndexes)
        {
            await Execute(
                connectionString,
                """
                CREATE INDEX ix_evidence_engagement_sessions_qualified_story
                    ON engagement_sessions (qualified_at, story_id)
                    WHERE qualified_at IS NOT NULL;
                ANALYZE engagement_sessions;
                """,
                timeoutSeconds: 900);
        }
        output.WriteLine(
            $"Scale seed {percent}% completed in {seed.Elapsed}; " +
            $"Stories={scale.Stories:N0}, Episodes={scale.Episodes:N0}, " +
            $"Sessions={scale.Sessions:N0}, Facts={scale.ActivityFacts:N0}, " +
            $"DailyViewers={scale.DailyViewers:N0}, Relationships={scale.Relationships:N0}.");

        var capture = new CommandCaptureInterceptor();
        var capturedOptions = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(capture)
            .Options;
        CreatorDashboardResponse projected;
        await using (var db = new NovelVerseDbContext(capturedOptions))
        {
            projected = await new GetCreatorDashboardQueryHandler(
                    new CreatorDashboardReadStore(db),
                    new FixedTimeProvider(FixedNow))
                .HandleAsync(new GetCreatorDashboardQuery(OwnerId), default);
        }
        Assert.Equal(9, capture.Commands.Count);
        Assert.Equal(scale.Stories, projected.Overview.Stories.Total);
        Assert.Equal(scale.Episodes, projected.Overview.Episodes.Total);

        var plans = new List<PlanEvidence>();
        for (var index = 0; index < capture.Commands.Count; index++)
            plans.Add(await Explain(connectionString, index + 1, capture.Commands[index]));

        var jwt = new JwtOptions
        {
            Issuer = "NovelVerse.Scale",
            Audience = "NovelVerse.Scale.Client",
            SigningKey = $"dashboard-scale-signing-key-{Guid.NewGuid():N}",
            AccessTokenMinutes = 30,
            RefreshTokenDays = 1
        };
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("ConnectionStrings:NovelVerse", connectionString);
                builder.UseSetting("Jwt:Issuer", jwt.Issuer);
                builder.UseSetting("Jwt:Audience", jwt.Audience);
                builder.UseSetting("Jwt:SigningKey", jwt.SigningKey);
                builder.UseSetting("RateLimits:CreatorDashboardReadPermitLimit", "1000");
                builder.UseSetting(
                    "Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command",
                    "Warning");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<DbContextOptions<NovelVerseDbContext>>();
                    services.AddDbContext<NovelVerseDbContext>(dbOptions =>
                        dbOptions.UseNpgsql(connectionString));
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(new FixedTimeProvider(FixedNow));
                });
            });
        var owner = new User(OwnerId, FixedNow.AddYears(-1));
        owner.Activate(FixedNow.AddYears(-1));
        var token = new JwtTokenService(Options.Create(jwt)).CreateTokenPair(owner).AccessToken;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.Timeout = TimeSpan.FromSeconds(3);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var cold = new List<double>(10);
        for (var index = 0; index < 10; index++)
        {
            NpgsqlConnection.ClearAllPools();
            cold.Add(await Measure(client));
        }
        for (var index = 0; index < 10; index++)
            _ = await Measure(client);
        var warm = new List<double>(100);
        byte[]? finalPayload = null;
        for (var index = 0; index < 100; index++)
        {
            var measurement = await MeasureWithPayload(client);
            warm.Add(measurement.ElapsedMilliseconds);
            finalPayload = measurement.Payload;
        }

        Assert.NotNull(finalPayload);
        Assert.InRange(finalPayload.Length, 1, 64 * 1024);
        using (var responseDocument = JsonDocument.Parse(finalPayload))
        {
            Assert.Equal(
                scale.Stories,
                responseDocument.RootElement
                    .GetProperty("overview")
                    .GetProperty("stories")
                    .GetProperty("total")
                    .GetInt64());
        }

        total.Stop();
        var evidence = new PerformanceEvidence(
            percent,
            testProposedIndexes ? "PROPOSED_INDEXES" : "BASELINE",
            scale,
            seed.Elapsed.TotalSeconds,
            Percentile(cold, 50),
            Percentile(cold, 95),
            cold.Max(),
            Percentile(warm, 50),
            Percentile(warm, 95),
            warm.Max(),
            finalPayload.Length,
            capture.Commands.Count,
            plans,
            total.Elapsed.TotalSeconds);
        var evidencePath = Path.Combine(Path.GetTempPath(), EvidencePathName);
        await File.WriteAllTextAsync(
            evidencePath,
            JsonSerializer.Serialize(evidence, new JsonSerializerOptions
            {
                WriteIndented = true,
                Converters = { new JsonStringEnumConverter() }
            }));
        Assert.True(
            evidence.WarmP50Milliseconds < 250,
            $"Warm p50 was {evidence.WarmP50Milliseconds:F2} ms.");
        Assert.True(
            evidence.WarmP95Milliseconds < 500,
            $"Warm p95 was {evidence.WarmP95Milliseconds:F2} ms.");
        Assert.True(
            evidence.ColdP95Milliseconds < 900,
            $"Cold p95 was {evidence.ColdP95Milliseconds:F2} ms.");
        Assert.True(
            evidence.ColdMaxMilliseconds < 2_000 &&
            evidence.WarmMaxMilliseconds < 2_000,
            "The two-second request budget was exceeded.");
        Assert.DoesNotContain(
            evidence.Plans.SelectMany(plan => plan.SequentialScans),
            scan => scan.Relation == "engagement_activity_facts");
        output.WriteLine($"Evidence summary: {evidencePath}");
        output.WriteLine(
            $"Cold p50={evidence.ColdP50Milliseconds:F2}ms, " +
            $"p95={evidence.ColdP95Milliseconds:F2}ms, max={evidence.ColdMaxMilliseconds:F2}ms.");
        output.WriteLine(
            $"Warm p50={evidence.WarmP50Milliseconds:F2}ms, " +
            $"p95={evidence.WarmP95Milliseconds:F2}ms, max={evidence.WarmMaxMilliseconds:F2}ms, " +
            $"response={evidence.ResponseBytes:N0} bytes, commands={evidence.CommandCount}.");
    }

    private static async Task Seed(string connectionString, Scale scale)
    {
        await Execute(connectionString,
            """
            SET synchronous_commit = off;
            INSERT INTO users
                (id, status, role, activated_at, created_at, updated_at)
            VALUES
                ('13000000-0000-0000-0000-000000000001', 'Active', 'User',
                 '2025-07-29T00:00:00Z', '2025-07-29T00:00:00Z', '2025-07-29T00:00:00Z');
            INSERT INTO user_profiles
                (id, user_id, display_name, creator_slug, created_at, updated_at,
                 moderation_visibility, moderation_version)
            VALUES
                ('13000000-0000-0000-0000-000000000002',
                 '13000000-0000-0000-0000-000000000001',
                 'Scale Creator', 'scale-creator',
                 '2025-07-29T00:00:00Z', '2025-07-29T00:00:00Z', 'Visible', 0);
            """);

        await Execute(connectionString,
            $"""
            INSERT INTO users
                (id, status, role, activated_at, created_at, updated_at)
            SELECT md5('scale-viewer-' || value)::uuid, 'Active', 'User',
                   '2025-07-29T00:00:00Z', '2025-07-29T00:00:00Z',
                   '2025-07-29T00:00:00Z'
            FROM generate_series(1, {scale.ViewerUsers}) AS value;

            INSERT INTO user_profiles
                (id, user_id, display_name, creator_slug, created_at, updated_at,
                 moderation_visibility, moderation_version)
            SELECT md5('scale-profile-' || value)::uuid,
                   md5('scale-viewer-' || value)::uuid,
                   'Scale Creator ' || value,
                   'scale-creator-' || value,
                   '2025-07-29T00:00:00Z', '2025-07-29T00:00:00Z',
                   'Visible', 0
            FROM generate_series(1, {Math.Min(99, scale.ViewerUsers)}) AS value;
            """);

        await Execute(connectionString,
            $"""
            INSERT INTO stories
                (id, creator_user_id, title, slug, synopsis, language_code,
                 status, visibility, content_rating, story_type, reading_mode,
                 published_at, created_at, updated_at,
                 moderation_visibility, moderation_version)
            SELECT md5('scale-story-' || value)::uuid,
                   '13000000-0000-0000-0000-000000000001',
                   'Scale Story ' || value, 'scale-story-' || value,
                   'Scale evidence', 'en',
                   CASE WHEN value % 20 = 0 THEN 'Draft'
                        WHEN value % 20 = 1 THEN 'Archived'
                        ELSE 'Published' END,
                   'Public', 'General',
                   CASE value % 3 WHEN 0 THEN 'Novel'
                        WHEN 1 THEN 'Comic' ELSE 'Video' END,
                   'Vertical',
                   CASE WHEN value % 20 = 0 THEN NULL
                        ELSE '2025-07-29T00:00:00Z'::timestamptz END,
                   '2025-07-29T00:00:00Z',
                   '2026-07-28T00:00:00Z'::timestamptz -
                       make_interval(mins => value % 10000),
                   CASE WHEN value % 100 = 0 THEN 'Hidden' ELSE 'Visible' END,
                   CASE WHEN value % 100 = 0 THEN 1 ELSE 0 END
            FROM generate_series(1, {scale.Stories}) AS value;
            """);

        await Execute(connectionString,
            $"""
            INSERT INTO episodes
                (id, story_id, title, slug, episode_number, sort_order, status,
                 visibility, published_at, created_at, updated_at,
                 moderation_visibility, moderation_version, word_count)
            SELECT md5('scale-episode-' || value)::uuid,
                   md5('scale-story-' || (((value - 1) / 20) + 1))::uuid,
                   'Scale Episode ' || value, 'scale-episode-' || value,
                   ((value - 1) % 20) + 1, ((value - 1) % 20) + 1,
                   CASE WHEN value % 25 = 0 THEN 'Draft' ELSE 'Published' END,
                   'Public',
                   CASE WHEN value % 25 = 0 THEN NULL
                        ELSE '2025-07-29T00:00:00Z'::timestamptz END,
                   '2025-07-29T00:00:00Z',
                   '2026-07-28T00:00:00Z'::timestamptz -
                       make_interval(mins => value % 20000),
                   CASE WHEN value % 500 = 0 THEN 'Hidden' ELSE 'Visible' END,
                   CASE WHEN value % 500 = 0 THEN 1 ELSE 0 END,
                   1000
            FROM generate_series(1, {scale.Episodes}) AS value;
            """);

        await Execute(connectionString,
            $"""
            INSERT INTO engagement_sessions
                (id, target_type, story_id, episode_id, story_type,
                 content_revision, viewer_kind, user_id,
                 anonymous_viewer_digest, client_session_key,
                 start_idempotency_key, start_request_hash, started_at,
                 last_activity_at, ended_at, accepted_active_seconds,
                 highest_accepted_progress, qualified_at, completed_at,
                 counted_view, version, created_at, updated_at)
            SELECT md5('scale-session-' || value)::uuid, 'Episode',
                   md5('scale-story-' ||
                       (((((value - 1) % {scale.Episodes}) + 1) - 1) / 20 + 1))::uuid,
                   md5('scale-episode-' || (((value - 1) % {scale.Episodes}) + 1))::uuid,
                   CASE (((((value - 1) % {scale.Episodes}) + 1) - 1) / 20 + 1) % 3
                       WHEN 0 THEN 'Novel' WHEN 1 THEN 'Comic' ELSE 'Video' END,
                   'scale-revision', 'Authenticated',
                   md5('scale-viewer-' || (((value - 1) % {scale.ViewerUsers}) + 1))::uuid,
                   NULL, 'scale-client-' || value, 'scale-start-' || value,
                   md5('scale-request-' || value),
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((value - 1) % 90) + 1) +
                       make_interval(secs => value % 86400)),
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((value - 1) % 90) + 1) +
                       make_interval(secs => value % 86400)),
                   NULL, 30, 0.75,
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((value - 1) % 90) + 1) +
                       make_interval(secs => value % 86400)),
                   CASE WHEN value % 2 = 0 THEN
                       ('2026-07-29T00:00:00Z'::timestamptz -
                        make_interval(days => ((value - 1) % 90) + 1) +
                        make_interval(secs => value % 86400))
                       ELSE NULL END,
                   true, 1,
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((value - 1) % 90) + 1)),
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((value - 1) % 90) + 1))
            FROM generate_series(1, {scale.Sessions}) AS value;
            """,
            timeoutSeconds: 900);

        await Execute(connectionString,
            $"""
            INSERT INTO engagement_activity_facts
                (id, session_id, sequence, idempotency_key,
                 canonical_request_hash, activity_type,
                 accepted_active_seconds, accepted_progress,
                 qualified_transition, completion_transition,
                 server_accepted_at, created_at)
            SELECT md5('scale-fact-' || value)::uuid,
                   md5('scale-session-' || (((value - 1) / 3) + 1))::uuid,
                   ((value - 1) % 3) + 1,
                   'scale-fact-key-' || value, md5('scale-fact-hash-' || value),
                   'Progress', 10, 0.75,
                   ((value - 1) % 3) = 0,
                   ((value - 1) % 3) = 2,
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((((value - 1) / 3)) % 90) + 1) +
                       make_interval(secs => (((value - 1) / 3) + 1) % 86400)),
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((((value - 1) / 3)) % 90) + 1))
            FROM generate_series(1, {scale.ActivityFacts}) AS value;
            """,
            timeoutSeconds: 1200);

        await Execute(connectionString,
            $"""
            INSERT INTO engagement_daily_viewers
                (id, utc_date, target_type, story_id, episode_id, viewer_kind,
                 user_id, anonymous_viewer_digest, first_viewed_at, created_at)
            SELECT md5('scale-daily-' || value)::uuid,
                   DATE '2026-07-29' - (((value - 1) % 90) + 1),
                   'Episode',
                   md5('scale-story-' ||
                       (((((value - 1) % {scale.Episodes}) + 1) - 1) / 20 + 1))::uuid,
                   md5('scale-episode-' || (((value - 1) % {scale.Episodes}) + 1))::uuid,
                   'Anonymous', NULL, md5('scale-daily-digest-' || value),
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((value - 1) % 90) + 1)),
                   ('2026-07-29T00:00:00Z'::timestamptz -
                       make_interval(days => ((value - 1) % 90) + 1))
            FROM generate_series(1, {scale.DailyViewers}) AS value;
            """,
            timeoutSeconds: 900);

        await Execute(connectionString,
            $"""
            INSERT INTO story_likes
                ("Id", "UserId", "StoryId", created_at, updated_at)
            SELECT md5('scale-like-' || value)::uuid,
                   md5('scale-viewer-' || (((value - 1) / {scale.Stories}) + 1))::uuid,
                   md5('scale-story-' || (((value - 1) % {scale.Stories}) + 1))::uuid,
                   '2026-07-28T00:00:00Z', '2026-07-28T00:00:00Z'
            FROM generate_series(1, {scale.Likes}) AS value;

            INSERT INTO story_bookmarks
                (id, user_id, story_id, created_at)
            SELECT md5('scale-bookmark-' || value)::uuid,
                   md5('scale-viewer-' || (((value - 1) / {scale.Stories}) + 1))::uuid,
                   md5('scale-story-' || (((value - 1) % {scale.Stories}) + 1))::uuid,
                   '2026-07-28T00:00:00Z'
            FROM generate_series(1, {scale.Bookmarks}) AS value;

            INSERT INTO creator_follows
                ("Id", "FollowerUserId", "CreatorProfileId", created_at, updated_at)
            SELECT md5('scale-follow-' || value)::uuid,
                   md5('scale-viewer-' || value)::uuid,
                   '13000000-0000-0000-0000-000000000002',
                   '2026-07-28T00:00:00Z', '2026-07-28T00:00:00Z'
            FROM generate_series(1, {scale.Follows}) AS value;
            """,
            timeoutSeconds: 600);

        // ANALYZE is sufficient for plan statistics. Avoid VACUUM here because
        // the default disposable-container /dev/shm allocation is intentionally
        // small and parallel VACUUM can exceed it at the full evidence scale.
        await Execute(connectionString, "ANALYZE;", timeoutSeconds: 900);
    }

    private static async Task Execute(
        string connectionString,
        string sql,
        int timeoutSeconds = 300)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection)
        {
            CommandTimeout = timeoutSeconds
        };
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<PlanEvidence> Explain(
        string connectionString,
        int queryGroup,
        CapturedCommand captured)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) {captured.CommandText}",
            connection)
        {
            CommandTimeout = 120
        };
        foreach (var parameter in captured.Parameters)
        {
            var clone = new NpgsqlParameter(parameter.Name, parameter.Value ?? DBNull.Value)
            {
                NpgsqlDbType = parameter.NpgsqlDbType
            };
            command.Parameters.Add(clone);
        }
        var raw = (string)(await command.ExecuteScalarAsync())!;
        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement[0];
        var sequentialScans = new List<SequentialScanEvidence>();
        CollectSequentialScans(root.GetProperty("Plan"), sequentialScans);
        return new PlanEvidence(
            queryGroup,
            root.GetProperty("Planning Time").GetDouble(),
            root.GetProperty("Execution Time").GetDouble(),
            root.GetProperty("Plan").GetProperty("Node Type").GetString()!,
            sequentialScans);
    }

    private static void CollectSequentialScans(
        JsonElement node,
        ICollection<SequentialScanEvidence> result)
    {
        if (node.GetProperty("Node Type").GetString() == "Seq Scan")
        {
            result.Add(new SequentialScanEvidence(
                node.TryGetProperty("Relation Name", out var relation)
                    ? relation.GetString() ?? "unknown"
                    : "unknown",
                node.TryGetProperty("Actual Rows", out var rows)
                    ? rows.GetInt64()
                    : 0,
                node.TryGetProperty("Rows Removed by Filter", out var removed)
                    ? removed.GetInt64()
                    : 0));
        }
        if (node.TryGetProperty("Plans", out var children))
            foreach (var child in children.EnumerateArray())
                CollectSequentialScans(child, result);
    }

    private static async Task<double> Measure(HttpClient client) =>
        (await MeasureWithPayload(client)).ElapsedMilliseconds;

    private static async Task<Measurement> MeasureWithPayload(HttpClient client)
    {
        var timer = Stopwatch.StartNew();
        using var response = await client.GetAsync("/api/v1/creator/dashboard");
        var payload = await response.Content.ReadAsByteArrayAsync();
        timer.Stop();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new Measurement(timer.Elapsed.TotalMilliseconds, payload);
    }

    private static double Percentile(IReadOnlyCollection<double> samples, int percentile)
    {
        var ordered = samples.Order().ToArray();
        var index = (int)Math.Ceiling(percentile / 100d * ordered.Length) - 1;
        return ordered[Math.Clamp(index, 0, ordered.Length - 1)];
    }

    private sealed class CommandCaptureInterceptor : DbCommandInterceptor
    {
        public List<CapturedCommand> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(new CapturedCommand(
                command.CommandText,
                command.Parameters
                    .Cast<NpgsqlParameter>()
                    .Select(parameter => new CapturedParameter(
                        parameter.ParameterName,
                        parameter.Value,
                        parameter.NpgsqlDbType))
                    .ToArray()));
            return ValueTask.FromResult(result);
        }
    }

    private sealed record CapturedCommand(
        string CommandText,
        IReadOnlyList<CapturedParameter> Parameters);
    private sealed record CapturedParameter(
        string Name,
        object? Value,
        NpgsqlTypes.NpgsqlDbType NpgsqlDbType);
    private sealed record Measurement(double ElapsedMilliseconds, byte[] Payload);
    private sealed record SequentialScanEvidence(
        string Relation,
        long ActualRows,
        long RowsRemovedByFilter);
    private sealed record PlanEvidence(
        int QueryGroup,
        double PlanningMilliseconds,
        double ExecutionMilliseconds,
        string TopNode,
        IReadOnlyList<SequentialScanEvidence> SequentialScans);
    private sealed record PerformanceEvidence(
        int ScalePercent,
        string IndexVariant,
        Scale Dataset,
        double SeedSeconds,
        double ColdP50Milliseconds,
        double ColdP95Milliseconds,
        double ColdMaxMilliseconds,
        double WarmP50Milliseconds,
        double WarmP95Milliseconds,
        double WarmMaxMilliseconds,
        int ResponseBytes,
        int CommandCount,
        IReadOnlyList<PlanEvidence> Plans,
        double TotalSeconds);

    private sealed record Scale(
        int Stories,
        int Episodes,
        int Sessions,
        int ActivityFacts,
        int DailyViewers,
        int ViewerUsers,
        int Likes,
        int Bookmarks,
        int Follows)
    {
        public int Relationships => Likes + Bookmarks + Follows;

        public static Scale ForPercent(int percent)
        {
            static int Scaled(int value, int percent, int minimum = 1) =>
                Math.Max(minimum, value * percent / 100);
            var stories = Scaled(1_000, percent, 20);
            var episodes = stories * 20;
            var viewers = Scaled(10_000, percent, 100);
            var follows = Scaled(100, percent);
            var likes = Scaled(100_000, percent);
            var bookmarks = Scaled(99_900, percent);
            return new Scale(
                stories,
                episodes,
                Scaled(1_000_000, percent),
                Scaled(3_000_000, percent),
                Scaled(750_000, percent),
                viewers,
                likes,
                bookmarks,
                follows);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
