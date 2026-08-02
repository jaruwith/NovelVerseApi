using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.ReaderNavigation;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using DomainEpisode = NovelVerse.Domain.Entities.Episode;
using DomainStory = NovelVerse.Domain.Entities.Story;

namespace NovelVerse.Api.Tests.ReaderNavigation;

public sealed class ReaderNavigationIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Theory]
    [InlineData(StoryType.Novel)]
    [InlineData(StoryType.Comic)]
    [InlineData(StoryType.Video)]
    public async Task Navigation_IsTypeNeutralAndUsesExactUnicodeSlugs(StoryType storyType)
    {
        var seeded = await SeedStoryAsync(storyType, creatorSlug: $"ผู้สร้าง-{Guid.NewGuid():N}",
            storySlug: $"เรื่อง-{storyType}-{Guid.NewGuid():N}");
        var first = CreateEpisode(seeded.Story.Id, "ตอน-หนึ่ง", 1, 10);
        var current = CreateEpisode(seeded.Story.Id, "ตอน-สอง", 2, 20);
        var last = CreateEpisode(seeded.Story.Id, "ตอน-สาม", 3, 30);
        await AddEpisodesAsync(first, current, last);

        using var response = await Client().GetAsync(Path(seeded, current.Slug));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<CreatorEpisodeNavigationResponse>(Json);
        Assert.NotNull(result);
        Assert.Equal(storyType, result.Story.StoryType);
        Assert.Equal(seeded.CreatorSlug, result.Story.CreatorSlug);
        Assert.Equal(seeded.Story.Slug, result.Story.Slug);
        Assert.Equal(current.Slug, result.CurrentEpisode.Slug);
        Assert.Equal(first.Slug, result.PreviousEpisode!.Slug);
        Assert.Equal(last.Slug, result.NextEpisode!.Slug);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Navigation_UsesAuthoritativeOrderAndSkipsEveryIneligibleNeighbor()
    {
        var seeded = await SeedStoryAsync();
        var first = CreateEpisode(seeded.Story.Id, "first", 1, 10);
        var draft = CreateEpisode(seeded.Story.Id, "draft", 2, 15, publish: false);
        var hidden = CreateEpisode(seeded.Story.Id, "hidden", 3, 20);
        hidden.Hide(seeded.Story.CreatorUserId, DateTimeOffset.UtcNow);
        var archived = CreateEpisode(seeded.Story.Id, "archived", 4, 25);
        archived.Archive(DateTimeOffset.UtcNow);
        var deleted = CreateEpisode(seeded.Story.Id, "deleted", 5, 30);
        deleted.Delete(DateTimeOffset.UtcNow);
        var unlisted = CreateEpisode(seeded.Story.Id, "unlisted-neighbor", 6, 35, EpisodeVisibility.Unlisted);
        var middle = CreateEpisode(seeded.Story.Id, "middle", 7, 40);
        var last = CreateEpisode(seeded.Story.Id, "last", 8, 50);
        await AddEpisodesAsync(first, draft, hidden, archived, deleted, unlisted, middle, last);

        var firstResult = await GetAsync(seeded, first);
        var middleResult = await GetAsync(seeded, middle);
        var lastResult = await GetAsync(seeded, last);

        Assert.Null(firstResult.PreviousEpisode);
        Assert.Equal(middle.Slug, firstResult.NextEpisode!.Slug);
        Assert.Equal(first.Slug, middleResult.PreviousEpisode!.Slug);
        Assert.Equal(last.Slug, middleResult.NextEpisode!.Slug);
        Assert.Equal(middle.Slug, lastResult.PreviousEpisode!.Slug);
        Assert.Null(lastResult.NextEpisode);
    }

    [Fact]
    public async Task Navigation_TiedSortOrderUsesEpisodeNumberAndSingleEpisodeHasNoNeighbors()
    {
        var seeded = await SeedStoryAsync();
        var first = CreateEpisode(seeded.Story.Id, "tie-one", 1, 10);
        var second = CreateEpisode(seeded.Story.Id, "tie-two", 2, 10);
        var third = CreateEpisode(seeded.Story.Id, "tie-three", 3, 10);
        await AddEpisodesAsync(first, second, third);

        var result = await GetAsync(seeded, second);
        Assert.Equal(first.Slug, result.PreviousEpisode!.Slug);
        Assert.Equal(third.Slug, result.NextEpisode!.Slug);

        var singleStory = await SeedStoryAsync();
        var only = CreateEpisode(singleStory.Story.Id, "only", 1, 10);
        await AddEpisodesAsync(only);
        var single = await GetAsync(singleStory, only);
        Assert.Null(single.PreviousEpisode);
        Assert.Null(single.NextEpisode);
    }

    [Fact]
    public async Task Navigation_CurrentUnlistedIsDirectOnly()
    {
        var seeded = await SeedStoryAsync();
        var first = CreateEpisode(seeded.Story.Id, "public-before", 1, 10);
        var current = CreateEpisode(seeded.Story.Id, "direct-only", 2, 20, EpisodeVisibility.Unlisted);
        var last = CreateEpisode(seeded.Story.Id, "public-after", 3, 30);
        await AddEpisodesAsync(first, current, last);

        var result = await GetAsync(seeded, current);
        Assert.Equal(EpisodeVisibility.Unlisted, result.CurrentEpisode.Visibility);
        Assert.Null(result.PreviousEpisode);
        Assert.Null(result.NextEpisode);
    }

    [Fact]
    public async Task Navigation_ConcealsStoryAndCurrentEpisodeLifecycleStatesGenerically()
    {
        foreach (var state in new[]
        {
            "story-draft", "story-archived", "story-deleted", "story-hidden",
            "episode-draft", "episode-archived", "episode-deleted", "episode-hidden"
        })
        {
            var publishStory = state != "story-draft";
            var seeded = await SeedStoryAsync(publish: publishStory);
            var current = CreateEpisode(seeded.Story.Id, $"current-concealed-{Guid.NewGuid():N}", 1, 10);
            await AddEpisodesAsync(current);
            await ApplyConcealedStateAsync(seeded, current, state);

            using var response = await Client().GetAsync(Path(seeded, current.Slug));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
            Assert.Equal("Episode was not found.", problem.RootElement.GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Navigation_RequiresExactCreatorStoryAndEpisodeCombination()
    {
        var first = await SeedStoryAsync();
        var second = await SeedStoryAsync();
        var firstEpisode = CreateEpisode(first.Story.Id, "exact-episode", 1, 10);
        var secondEpisode = CreateEpisode(second.Story.Id, "other-episode", 1, 10);
        await AddEpisodesAsync(firstEpisode, secondEpisode);

        foreach (var path in new[]
        {
            $"/api/v1/stories/{Uri.EscapeDataString(second.CreatorSlug)}/{Uri.EscapeDataString(first.Story.Slug)}/episodes/{Uri.EscapeDataString(firstEpisode.Slug)}/navigation",
            $"/api/v1/stories/{Uri.EscapeDataString(first.CreatorSlug)}/{Uri.EscapeDataString(second.Story.Slug)}/episodes/{Uri.EscapeDataString(firstEpisode.Slug)}/navigation",
            Path(first, secondEpisode.Slug),
            Path(first, "missing")
        })
        {
            using var response = await Client().GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Navigation_ModerationRestoreReturnsCurrentTruth()
    {
        var seeded = await SeedStoryAsync();
        var current = CreateEpisode(seeded.Story.Id, "restorable", 1, 10);
        current.Hide(seeded.Story.CreatorUserId, DateTimeOffset.UtcNow);
        await AddEpisodesAsync(current);
        using (var hidden = await Client().GetAsync(Path(seeded, current.Slug)))
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var tracked = await db.Episodes.SingleAsync(x => x.Id == current.Id);
            tracked.RestoreVisibility(seeded.Story.CreatorUserId, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }

        using var restored = await Client().GetAsync(Path(seeded, current.Slug));
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
    }

    [Fact]
    public async Task Navigation_UsesExactlyOneSqlCommandForSuccessBoundariesUnlistedAndNotFound()
    {
        var seeded = await SeedStoryAsync();
        var first = CreateEpisode(seeded.Story.Id, "count-first", 1, 10);
        var middle = CreateEpisode(seeded.Story.Id, "count-middle", 2, 20);
        var last = CreateEpisode(seeded.Story.Id, "count-last", 3, 30);
        var unlisted = CreateEpisode(seeded.Story.Id, "count-unlisted", 4, 40, EpisodeVisibility.Unlisted);
        await AddEpisodesAsync(first, middle, last, unlisted);
        var counter = fixture.RequireFactory().Services.GetRequiredService<SqlCommandCounter>();

        foreach (var slug in new[] { first.Slug, middle.Slug, last.Slug, unlisted.Slug, "missing" })
        {
            counter.Reset();
            using var response = await Client().GetAsync(Path(seeded, slug));
            _ = await response.Content.ReadAsByteArrayAsync();
            await Task.Delay(25);
            Assert.Equal(1, counter.ReaderCommands);
        }
    }

    [Theory]
    [InlineData("reorder")]
    [InlineData("hide")]
    [InlineData("archive")]
    [InlineData("delete")]
    [InlineData("current-unlisted")]
    public async Task Navigation_ConcurrentLifecycleChangeIsNeverTornAndRetryIsCurrent(string mutation)
    {
        var seeded = await SeedStoryAsync();
        var first = CreateEpisode(seeded.Story.Id, $"race-first-{mutation}", 1, 10);
        var current = CreateEpisode(seeded.Story.Id, $"race-current-{mutation}", 2, 20);
        var target = CreateEpisode(seeded.Story.Id, $"race-target-{mutation}", 3, 30);
        await AddEpisodesAsync(first, current, target);
        var connectionString = await ConnectionStringAsync();

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var sql = mutation switch
        {
            "reorder" => "UPDATE episodes SET sort_order = 5 WHERE id = @id",
            "hide" => "UPDATE episodes SET moderation_visibility = 'Hidden' WHERE id = @id",
            "archive" => "UPDATE episodes SET status = 'Archived' WHERE id = @id",
            "delete" => "UPDATE episodes SET status = 'Deleted', deleted_at = NOW() WHERE id = @id",
            "current-unlisted" => "UPDATE episodes SET visibility = 'Unlisted' WHERE id = @id",
            _ => throw new InvalidOperationException()
        };
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddWithValue("id", mutation == "current-unlisted" ? current.Id : target.Id);
            await command.ExecuteNonQueryAsync();
        }

        var inFlight = GetAsync(seeded, current);
        await Task.Delay(100);
        await transaction.CommitAsync();
        var observed = await inFlight;
        AssertConsistentSnapshot(observed, mutation, first.Slug, target.Slug);

        var latest = await GetAsync(seeded, current);
        if (mutation == "reorder")
        {
            Assert.Equal(first.Slug, latest.PreviousEpisode!.Slug);
            Assert.Null(latest.NextEpisode);
        }
        else if (mutation == "current-unlisted")
        {
            Assert.Equal(EpisodeVisibility.Unlisted, latest.CurrentEpisode.Visibility);
            Assert.Null(latest.PreviousEpisode);
            Assert.Null(latest.NextEpisode);
        }
        else
        {
            Assert.Equal(first.Slug, latest.PreviousEpisode!.Slug);
            Assert.Null(latest.NextEpisode);
        }
    }

    [Fact]
    public async Task Navigation_BoundedTimeoutReturnsProblemDetailsWithoutFallbackQuery()
    {
        var seeded = await SeedStoryAsync();
        var current = CreateEpisode(seeded.Story.Id, "timeout-current", 1, 10);
        await AddEpisodesAsync(current);
        var counter = fixture.RequireFactory().Services.GetRequiredService<SqlCommandCounter>();
        await using var connection = new NpgsqlConnection(await ConnectionStringAsync());
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await new NpgsqlCommand("LOCK TABLE episodes IN ACCESS EXCLUSIVE MODE", connection, transaction)
            .ExecuteNonQueryAsync();

        counter.Reset();
        using var response = await Client().GetAsync(Path(seeded, current.Slug));
        await transaction.RollbackAsync();

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(1, counter.ReaderCommands);
        Assert.DoesNotContain("currentEpisode", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Navigation_RuntimeOpenApiIsAdditiveAnonymousAndExact()
    {
        using var response = await Client().GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        var operation = document.RootElement.GetProperty("paths")
            .GetProperty("/api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/navigation")
            .GetProperty("get");
        var responses = operation.GetProperty("responses");
        Assert.True(responses.TryGetProperty("200", out _));
        Assert.True(responses.TryGetProperty("404", out _));
        Assert.True(responses.TryGetProperty("504", out _));
        Assert.False(responses.TryGetProperty("429", out _));
        Assert.False(operation.TryGetProperty("security", out var security) && security.GetArrayLength() > 0);
        var serialized = operation.ToString();
        Assert.DoesNotContain("userId", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("creatorId", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ordinal", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("total", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("series", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("volume", serialized, StringComparison.OrdinalIgnoreCase);

        var responseSchema = responses.GetProperty("200").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema");
        var navigationSchema = ResolveSchema(responseSchema);
        AssertProperties(navigationSchema, "story", "currentEpisode", "previousEpisode", "nextEpisode");
        AssertProperties(ResolveProperty(navigationSchema, "story"),
            "id", "title", "creatorSlug", "slug", "storyType");
        AssertProperties(ResolveProperty(navigationSchema, "currentEpisode"),
            "id", "title", "slug", "episodeNumber", "sortOrder", "visibility");
        AssertProperties(ResolveProperty(navigationSchema, "previousEpisode"),
            "title", "slug", "episodeNumber");
        AssertProperties(ResolveProperty(navigationSchema, "nextEpisode"),
            "title", "slug", "episodeNumber");

        JsonElement ResolveProperty(JsonElement schema, string property) =>
            ResolveSchema(schema.GetProperty("properties").GetProperty(property));

        JsonElement ResolveSchema(JsonElement schema)
        {
            if (schema.TryGetProperty("$ref", out var reference))
            {
                var name = reference.GetString()!.Split('/')[^1];
                return document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(name);
            }
            if (schema.TryGetProperty("anyOf", out var variants))
                foreach (var variant in variants.EnumerateArray())
                    if (variant.TryGetProperty("$ref", out _)) return ResolveSchema(variant);
            if (schema.TryGetProperty("oneOf", out variants))
                foreach (var variant in variants.EnumerateArray())
                    if (variant.TryGetProperty("$ref", out _)) return ResolveSchema(variant);
            return schema;
        }

        static void AssertProperties(JsonElement schema, params string[] expected)
        {
            var actual = schema.GetProperty("properties").EnumerateObject()
                .Select(x => x.Name).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(expected.Order(StringComparer.Ordinal), actual);
        }
    }

    private static void AssertConsistentSnapshot(
        CreatorEpisodeNavigationResponse observed,
        string mutation,
        string firstSlug,
        string targetSlug)
    {
        if (mutation == "reorder")
        {
            var before = observed.PreviousEpisode?.Slug == firstSlug && observed.NextEpisode?.Slug == targetSlug;
            var after = observed.PreviousEpisode?.Slug == firstSlug && observed.NextEpisode is null;
            Assert.True(before || after);
        }
        else if (mutation == "current-unlisted")
        {
            var before = observed.CurrentEpisode.Visibility == EpisodeVisibility.Public
                && observed.PreviousEpisode?.Slug == firstSlug && observed.NextEpisode?.Slug == targetSlug;
            var after = observed.CurrentEpisode.Visibility == EpisodeVisibility.Unlisted
                && observed.PreviousEpisode is null && observed.NextEpisode is null;
            Assert.True(before || after);
        }
        else
        {
            Assert.Equal(firstSlug, observed.PreviousEpisode!.Slug);
            Assert.True(observed.NextEpisode is null || observed.NextEpisode.Slug == targetSlug);
        }
    }

    private HttpClient Client() => fixture.RequireFactory().CreateClient();

    private async Task<CreatorEpisodeNavigationResponse> GetAsync(SeededStory seeded, DomainEpisode episode)
    {
        using var response = await Client().GetAsync(Path(seeded, episode.Slug));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreatorEpisodeNavigationResponse>(Json))!;
    }

    private static string Path(SeededStory seeded, string episodeSlug) =>
        $"/api/v1/stories/{Uri.EscapeDataString(seeded.CreatorSlug)}/{Uri.EscapeDataString(seeded.Story.Slug)}" +
        $"/episodes/{Uri.EscapeDataString(episodeSlug)}/navigation";

    private async Task<SeededStory> SeedStoryAsync(
        StoryType storyType = StoryType.Novel,
        string? creatorSlug = null,
        string? storySlug = null,
        bool publish = true)
    {
        var now = DateTimeOffset.UtcNow;
        var user = new User(Guid.NewGuid(), now);
        user.Activate(now);
        creatorSlug ??= $"reader-nav-{user.Id:N}";
        var profile = new UserProfile(Guid.NewGuid(), user.Id, "Reader Navigation Creator", now);
        profile.UpdateCreatorProfile("Reader Navigation Creator", creatorSlug, now);
        var story = new DomainStory(Guid.NewGuid(), user.Id, "Reader Navigation Story",
            storySlug ?? $"reader-nav-story-{Guid.NewGuid():N}", null, "th", StoryVisibility.Public,
            ContentRating.General, null, now, storyType);
        if (publish) story.Publish(now);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        db.AddRange(user, profile, story);
        await db.SaveChangesAsync();
        return new SeededStory(creatorSlug, story);
    }

    private static DomainEpisode CreateEpisode(
        Guid storyId,
        string slug,
        int episodeNumber,
        int sortOrder,
        EpisodeVisibility visibility = EpisodeVisibility.Public,
        bool publish = true)
    {
        var now = DateTimeOffset.UtcNow;
        var episode = new DomainEpisode(Guid.NewGuid(), storyId, $"Episode {episodeNumber}", slug,
            episodeNumber, sortOrder, visibility, null, now);
        if (publish) episode.Publish(now);
        return episode;
    }

    private async Task AddEpisodesAsync(params DomainEpisode[] episodes)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        db.Episodes.AddRange(episodes);
        await db.SaveChangesAsync();
    }

    private async Task ApplyConcealedStateAsync(SeededStory seeded, DomainEpisode current, string state)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        if (state == "story-archived")
            await db.Stories.Where(x => x.Id == seeded.Story.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, StoryStatus.Archived));
        if (state == "story-deleted")
            await db.Stories.Where(x => x.Id == seeded.Story.Id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, StoryStatus.Deleted)
                    .SetProperty(x => x.DeletedAt, DateTimeOffset.UtcNow));
        if (state == "story-hidden")
            await db.Stories.Where(x => x.Id == seeded.Story.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.ModerationVisibility, ModerationVisibility.Hidden));
        if (state == "episode-hidden")
            await db.Episodes.Where(x => x.Id == current.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.ModerationVisibility, ModerationVisibility.Hidden));
        if (state == "episode-draft")
            await db.Episodes.Where(x => x.Id == current.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, EpisodeStatus.Draft));
        if (state == "episode-archived")
            await db.Episodes.Where(x => x.Id == current.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, EpisodeStatus.Archived));
        if (state == "episode-deleted")
            await db.Episodes.Where(x => x.Id == current.Id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, EpisodeStatus.Deleted)
                    .SetProperty(x => x.DeletedAt, DateTimeOffset.UtcNow));
    }

    private async Task<string> ConnectionStringAsync()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        return db.Database.GetConnectionString()!;
    }

    private sealed record SeededStory(string CreatorSlug, DomainStory Story);
}
