using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using NovelVerse.Application.Features.ReaderNavigation;
using NovelVerse.Infrastructure.Persistence;
using NovelVerse.Infrastructure.Queries;
using Testcontainers.PostgreSql;
using Xunit.Abstractions;

namespace NovelVerse.Api.Tests.ReaderNavigation;

public sealed class ReaderNavigationPerformanceEvidenceTests(ITestOutputHelper output)
{
    private const int TargetStoryEpisodes = 10_000;
    private const int TargetGlobalEpisodes = 1_000_000;

    [Fact]
    public async Task DisposablePostgreSqlMillionEpisodePlansAndLatency()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("NOVELVERSE_RUN_READER_NAVIGATION_SCALE"),
                "1",
                StringComparison.Ordinal))
            return;

        var runId = Guid.NewGuid().ToString("N")[..10];
        await using var postgres = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase($"novelverse_reader_navigation_{runId}")
            .WithUsername("novelverse_scale")
            .WithPassword($"reader-navigation-{Guid.NewGuid():N}")
            .Build();
        await postgres.StartAsync();
        var connectionString = postgres.GetConnectionString();
        var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        await using (var migrationDb = new NovelVerseDbContext(options))
        {
            Assert.Empty(await migrationDb.Database.GetAppliedMigrationsAsync());
            await migrationDb.Database.MigrateAsync();
            Assert.Empty(await migrationDb.Database.GetPendingMigrationsAsync());
        }

        var seed = Stopwatch.StartNew();
        await SeedAsync(connectionString);
        seed.Stop();
        var candidateIndex = string.Equals(
            Environment.GetEnvironmentVariable("NOVELVERSE_READER_NAVIGATION_TEST_INDEX"),
            "1",
            StringComparison.Ordinal);
        if (candidateIndex)
        {
            await ExecuteAsync(connectionString, """
                CREATE INDEX ix_evidence_reader_navigation_adjacency
                    ON episodes
                    (story_id, sort_order, episode_number, id)
                    INCLUDE (title, slug)
                    WHERE deleted_at IS NULL
                      AND status = 'Published'
                      AND visibility = 'Public'
                      AND moderation_visibility = 'Visible';
                ANALYZE episodes;
                """);
        }
        output.WriteLine(
            $"Seeded {TargetStoryEpisodes:N0} target Story Episodes and " +
            $"{TargetGlobalEpisodes:N0} global Episodes in {seed.Elapsed}; " +
            $"index={(candidateIndex ? "CANDIDATE" : "BASELINE")}.");

        var lookups = new[]
        {
            new Lookup("first", "episode-1"),
            new Lookup("middle", "episode-5000"),
            new Lookup("last", "episode-10000"),
            new Lookup("unlisted", "ตอน-5001"),
            new Lookup("missing", "missing-episode")
        };
        var plans = new List<PlanSummary>();
        foreach (var lookup in lookups)
        {
            var capture = new CommandCaptureInterceptor();
            var capturedOptions = new DbContextOptionsBuilder<NovelVerseDbContext>()
                .UseNpgsql(connectionString)
                .AddInterceptors(capture)
                .Options;
            await using (var db = new NovelVerseDbContext(capturedOptions))
            {
                var result = await new CreatorEpisodeNavigationReadStore(db).GetAsync(
                    "scale-ผู้สร้าง", "scale-story", lookup.EpisodeSlug, default);
                if (lookup.Name == "missing") Assert.Null(result);
                else Assert.NotNull(result);
                if (lookup.Name == "unlisted")
                {
                    Assert.Null(result!.PreviousEpisode);
                    Assert.Null(result.NextEpisode);
                }
            }
            Assert.Single(capture.Commands);
            var plan = await ExplainAsync(connectionString, lookup.Name, capture.Commands[0]);
            plans.Add(plan);
            Assert.DoesNotContain(plan.SequentialScanRelations, x => x == "episodes");
            Assert.DoesNotContain(plan.NodeTypes, x => x.Contains("Window", StringComparison.Ordinal));
            Assert.InRange(plan.MaximumActualRows, 0, 10_000);
            output.WriteLine(
                $"{lookup.Name}: execution={plan.ExecutionMilliseconds:F3}ms; " +
                $"nodes={string.Join(',', plan.NodeTypes.Distinct())}; " +
                $"episode-indexes={string.Join(',', plan.EpisodeIndexes.Distinct())}; " +
                $"buffers hit/read={plan.SharedHitBlocks}/{plan.SharedReadBlocks}.");
        }

        var cold = new List<double>();
        var measuredSlugs = new[] { "episode-1", "episode-5000", "episode-10000" };
        foreach (var measuredSlug in measuredSlugs)
        {
            for (var index = 0; index < 3; index++)
            {
                NpgsqlConnection.ClearAllPools();
                cold.Add((await MeasureProjectionAsync(connectionString, measuredSlug)).ElapsedMilliseconds);
            }
        }
        var counter = new SqlCounterInterceptor();
        var measuredOptions = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(counter)
            .Options;
        await using var measuredDb = new NovelVerseDbContext(measuredOptions);
        var measuredStore = new CreatorEpisodeNavigationReadStore(measuredDb);
        foreach (var measuredSlug in measuredSlugs)
            for (var index = 0; index < 5; index++)
                _ = await MeasureProjectionAsync(measuredStore, measuredSlug);
        var warm = new List<double>();
        var warmBySlug = measuredSlugs.ToDictionary(x => x, _ => new List<double>());
        byte[] payload = [];
        counter.Reset();
        foreach (var measuredSlug in measuredSlugs)
        {
            for (var index = 0; index < 50; index++)
            {
                var measured = await MeasureProjectionAsync(measuredStore, measuredSlug);
                warm.Add(measured.ElapsedMilliseconds);
                warmBySlug[measuredSlug].Add(measured.ElapsedMilliseconds);
                payload = measured.Payload;
            }
        }

        var coldP50 = Percentile(cold, 50);
        var coldP95 = Percentile(cold, 95);
        var warmP50 = Percentile(warm, 50);
        var warmP95 = Percentile(warm, 95);
        Assert.True(warmP95 <= 150, $"Warm p95 was {warmP95:F2} ms.");
        Assert.All(warmBySlug, item =>
            Assert.True(
                Percentile(item.Value, 95) <= 150,
                $"{item.Key} warm p95 was {Percentile(item.Value, 95):F2} ms."));
        Assert.InRange(payload.Length, 1, 2 * 1024);
        Assert.Equal(150, counter.ReaderCommands);
        output.WriteLine(
            $"Cold p50={coldP50:F2}ms, p95={coldP95:F2}ms, max={cold.Max():F2}ms; " +
            $"warm p50={warmP50:F2}ms, p95={warmP95:F2}ms, max={warm.Max():F2}ms; " +
            $"response={payload.Length:N0} bytes; SQL=1/request.");
        foreach (var item in warmBySlug)
            output.WriteLine(
                $"{item.Key} warm p50={Percentile(item.Value, 50):F2}ms, " +
                $"p95={Percentile(item.Value, 95):F2}ms, max={item.Value.Max():F2}ms.");
    }

    private static async Task SeedAsync(string connectionString)
    {
        const string sql = """
            SET statement_timeout = '15min';
            SET synchronous_commit = off;
            INSERT INTO users (id, status, role, activated_at, created_at, updated_at)
            VALUES
              ('14000000-0000-0000-0000-000000000001', 'Active', 'User', NOW(), NOW(), NOW()),
              ('14000000-0000-0000-0000-000000000002', 'Active', 'User', NOW(), NOW(), NOW());
            INSERT INTO user_profiles
              (id, user_id, display_name, creator_slug, created_at, updated_at,
               moderation_visibility, moderation_version)
            VALUES
              ('14000000-0000-0000-0000-000000000011',
               '14000000-0000-0000-0000-000000000001', 'Scale Creator',
               'scale-ผู้สร้าง', NOW(), NOW(), 'Visible', 0),
              ('14000000-0000-0000-0000-000000000012',
               '14000000-0000-0000-0000-000000000002', 'Unrelated Creator',
               'unrelated-creator', NOW(), NOW(), 'Visible', 0);
            INSERT INTO stories
              (id, creator_user_id, title, slug, synopsis, language_code, status,
               visibility, content_rating, story_type, reading_mode, published_at,
               created_at, updated_at, moderation_visibility, moderation_version)
            VALUES
              ('14000000-0000-0000-0000-000000000101',
               '14000000-0000-0000-0000-000000000001', 'Scale Story', 'scale-story',
               NULL, 'th', 'Published', 'Public', 'General', 'Novel', 'Vertical',
               NOW(), NOW(), NOW(), 'Visible', 0),
              ('14000000-0000-0000-0000-000000000102',
               '14000000-0000-0000-0000-000000000002', 'Unrelated Story', 'unrelated-story',
               NULL, 'en', 'Published', 'Public', 'General', 'Novel', 'Vertical',
               NOW(), NOW(), NOW(), 'Visible', 0);
            INSERT INTO episodes
              (id, story_id, title, slug, episode_number, sort_order, status,
               visibility, synopsis, published_at, deleted_at, created_at, updated_at,
               moderation_visibility, moderation_version, word_count)
            SELECT
              md5('reader-nav-target-' || value)::uuid,
              '14000000-0000-0000-0000-000000000101'::uuid,
              'Episode ' || value,
              CASE WHEN value = 5001 THEN 'ตอน-5001' ELSE 'episode-' || value END,
              value, value,
              CASE
                WHEN value IN (1, 5000, 5001, 10000) THEN 'Published'
                WHEN value % 29 = 0 THEN 'Draft'
                WHEN value % 31 = 0 THEN 'Archived'
                WHEN value % 37 = 0 THEN 'Deleted'
                ELSE 'Published'
              END,
              CASE WHEN value = 5001 OR value % 23 = 0 THEN 'Unlisted' ELSE 'Public' END,
              NULL, NOW(), CASE WHEN value % 37 = 0 AND value NOT IN (1,5000,5001,10000) THEN NOW() END,
              NOW(), NOW(),
              CASE WHEN value % 41 = 0 AND value NOT IN (1,5000,5001,10000) THEN 'Hidden' ELSE 'Visible' END,
              0, 0
            FROM generate_series(1, 10000) AS value;
            INSERT INTO episodes
              (id, story_id, title, slug, episode_number, sort_order, status,
               visibility, synopsis, published_at, created_at, updated_at,
               moderation_visibility, moderation_version, word_count)
            SELECT
              md5('reader-nav-global-' || value)::uuid,
              '14000000-0000-0000-0000-000000000102'::uuid,
              'Unrelated ' || value, 'unrelated-' || value, value, value,
              CASE WHEN value % 19 = 0 THEN 'Draft' WHEN value % 43 = 0 THEN 'Archived' ELSE 'Published' END,
              CASE WHEN value % 17 = 0 THEN 'Unlisted' ELSE 'Public' END,
              NULL, NOW(), NOW(), NOW(),
              CASE WHEN value % 47 = 0 THEN 'Hidden' ELSE 'Visible' END, 0, 0
            FROM generate_series(1, 990000) AS value;
            ANALYZE stories;
            ANALYZE user_profiles;
            ANALYZE episodes;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 900 };
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<PlanSummary> ExplainAsync(
        string connectionString,
        string name,
        CapturedCommand captured)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + captured.CommandText,
            connection) { CommandTimeout = 30 };
        foreach (var parameter in captured.Parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value ?? DBNull.Value);
        var json = (string)(await command.ExecuteScalarAsync())!;
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement[0];
        var planRoot = root.GetProperty("Plan");
        var nodeTypes = new List<string>();
        var sequentialScans = new List<string>();
        var episodeIndexes = new List<string>();
        long maximumPlanRows = 0;
        long maximumActualRows = 0;
        Walk(planRoot);
        return new PlanSummary(
            name,
            root.GetProperty("Execution Time").GetDouble(),
            nodeTypes,
            sequentialScans,
            episodeIndexes,
            maximumPlanRows,
            maximumActualRows,
            planRoot.GetProperty("Shared Hit Blocks").GetInt64(),
            planRoot.GetProperty("Shared Read Blocks").GetInt64());

        void Walk(JsonElement node)
        {
            var nodeType = node.GetProperty("Node Type").GetString()!;
            nodeTypes.Add(nodeType);
            if (node.TryGetProperty("Plan Rows", out var planRows))
                maximumPlanRows = Math.Max(maximumPlanRows, planRows.GetInt64());
            if (node.TryGetProperty("Actual Rows", out var actualRows))
                maximumActualRows = Math.Max(maximumActualRows, actualRows.GetInt64());
            if (nodeType == "Seq Scan" && node.TryGetProperty("Relation Name", out var relation))
                sequentialScans.Add(relation.GetString()!);
            if (node.TryGetProperty("Relation Name", out var indexedRelation)
                && indexedRelation.GetString() == "episodes"
                && node.TryGetProperty("Index Name", out var indexName))
                episodeIndexes.Add(indexName.GetString()!);
            if (node.TryGetProperty("Plans", out var children))
                foreach (var child in children.EnumerateArray()) Walk(child);
        }
    }

    private static async Task<Measurement> MeasureProjectionAsync(
        string connectionString,
        string episodeSlug)
    {
        var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        await using var db = new NovelVerseDbContext(options);
        return await MeasureProjectionAsync(new CreatorEpisodeNavigationReadStore(db), episodeSlug);
    }

    private static async Task<Measurement> MeasureProjectionAsync(
        CreatorEpisodeNavigationReadStore store,
        string episodeSlug)
    {
        var timer = Stopwatch.StartNew();
        var response = await store.GetAsync("scale-ผู้สร้าง", "scale-story", episodeSlug, default);
        Assert.NotNull(response);
        var payload = JsonSerializer.SerializeToUtf8Bytes(response, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
        });
        timer.Stop();
        return new Measurement(timer.Elapsed.TotalMilliseconds, payload);
    }

    private static double Percentile(IEnumerable<double> values, int percentile)
    {
        var ordered = values.Order().ToArray();
        var rank = (percentile / 100d) * (ordered.Length - 1);
        var lower = (int)Math.Floor(rank);
        var upper = (int)Math.Ceiling(rank);
        return lower == upper
            ? ordered[lower]
            : ordered[lower] + ((ordered[upper] - ordered[lower]) * (rank - lower));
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
                command.Parameters.Cast<DbParameter>()
                    .Select(x => new CapturedParameter(x.ParameterName, x.Value))
                    .ToArray()));
            return ValueTask.FromResult(result);
        }
    }

    private sealed class SqlCounterInterceptor : DbCommandInterceptor
    {
        private int _readerCommands;
        public int ReaderCommands => Volatile.Read(ref _readerCommands);
        public void Reset() => Interlocked.Exchange(ref _readerCommands, 0);
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _readerCommands);
            return ValueTask.FromResult(result);
        }
    }

    private sealed record Lookup(string Name, string EpisodeSlug);
    private sealed record CapturedParameter(string Name, object? Value);
    private sealed record CapturedCommand(string CommandText, IReadOnlyList<CapturedParameter> Parameters);
    private sealed record Measurement(double ElapsedMilliseconds, byte[] Payload);
    private sealed record PlanSummary(
        string Name,
        double ExecutionMilliseconds,
        IReadOnlyList<string> NodeTypes,
        IReadOnlyList<string> SequentialScanRelations,
        IReadOnlyList<string> EpisodeIndexes,
        long MaximumPlanRows,
        long MaximumActualRows,
        long SharedHitBlocks,
        long SharedReadBlocks);
}
