using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Episode.Requests;
using NovelVerse.Application.Features.Episode.Responses;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.ReaderState;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.ReaderState;

public sealed class ReaderStateIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task Bookmark_IsAuthenticatedIdempotentPrivateAndRemovable()
    {
        var creator = await ActiveUser("bookmark-creator");
        var reader = await ActiveUser("bookmark-reader");
        var other = await ActiveUser("bookmark-other");
        var story = await Story(creator.Client, "Bookmark Public", StoryVisibility.Public);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await fixture.RequireFactory().CreateClient().PostAsync($"/api/v1/me/library/stories/{story.Id}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reader.Client.PostAsync($"/api/v1/me/library/stories/{story.Id}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reader.Client.PostAsync($"/api/v1/me/library/stories/{story.Id}", null)).StatusCode);

        var mine = await reader.Client.GetFromJsonAsync<PagedResponse<LibraryStoryResponse>>("/api/v1/me/library", Json);
        var theirs = await other.Client.GetFromJsonAsync<PagedResponse<LibraryStoryResponse>>("/api/v1/me/library", Json);
        Assert.Single(mine!.Items);
        Assert.Empty(theirs!.Items);
        Assert.DoesNotContain("UserId", JsonSerializer.Serialize(mine, Json), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.NoContent,
            (await reader.Client.DeleteAsync($"/api/v1/me/library/stories/{story.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await reader.Client.DeleteAsync($"/api/v1/me/library/stories/{story.Id}")).StatusCode);
    }

    [Fact]
    public async Task Bookmark_AllowsPublishedUnlistedAndConcealsInaccessibleStories()
    {
        var creator = await ActiveUser("visibility-creator");
        var reader = await ActiveUser("visibility-reader");
        var unlisted = await Story(creator.Client, "Bookmark Unlisted", StoryVisibility.Unlisted);
        var draft = await Story(creator.Client, "Bookmark Draft", StoryVisibility.Public, false);
        var archived = await Story(creator.Client, "Bookmark Archived", StoryVisibility.Public);
        var deleted = await Story(creator.Client, "Bookmark Deleted", StoryVisibility.Public);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.Stories.Where(x => x.Id == archived.Id).ExecuteUpdateAsync(x => x.SetProperty(s => s.Status, StoryStatus.Archived));
            await db.Stories.Where(x => x.Id == deleted.Id).ExecuteUpdateAsync(x => x
                .SetProperty(s => s.Status, StoryStatus.Deleted).SetProperty(s => s.DeletedAt, DateTimeOffset.UtcNow));
        }
        Assert.Equal(HttpStatusCode.OK,
            (await reader.Client.PostAsync($"/api/v1/me/library/stories/{unlisted.Id}", null)).StatusCode);
        foreach (var id in new[] { draft.Id, archived.Id, deleted.Id })
            Assert.Equal(HttpStatusCode.NotFound,
                (await reader.Client.PostAsync($"/api/v1/me/library/stories/{id}", null)).StatusCode);
    }

    [Fact]
    public async Task Progress_UpsertsOneEpisodePerStoryAndIsIsolated()
    {
        var creator = await ActiveUser("progress-creator");
        var reader = await ActiveUser("progress-reader");
        var other = await ActiveUser("progress-other");
        var story = await Story(creator.Client, "Progress Novel", StoryVisibility.Public);
        var first = await Episode(creator.Client, story.Id, "First", 1);
        var second = await Episode(creator.Client, story.Id, "Second", 2);
        await PublishEpisodes(first.Id, second.Id);

        var firstResult = await PutProgress(reader.Client, story.Id, first.Id);
        var secondResult = await PutProgress(reader.Client, story.Id, second.Id);
        Assert.Equal(second.Id, secondResult.EpisodeId);
        Assert.True(secondResult.LastAccessedAt >= firstResult.LastAccessedAt);

        var page = await reader.Client.GetFromJsonAsync<PagedResponse<ReadingProgressResponse>>(
            "/api/v1/me/reading-progress", Json);
        Assert.Single(page!.Items);
        Assert.Equal(second.Id, page.Items.Single().EpisodeId);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.Client.GetAsync($"/api/v1/me/reading-progress/{story.Id}")).StatusCode);

        using var pageResponse = await reader.Client.GetAsync("/api/v1/me/reading-progress");
        using var storyResponse = await reader.Client.GetAsync($"/api/v1/me/reading-progress/{story.Id}");
        Assert.True(pageResponse.Headers.CacheControl?.Private);
        Assert.True(pageResponse.Headers.CacheControl?.NoStore);
        Assert.True(storyResponse.Headers.CacheControl?.Private);
        Assert.True(storyResponse.Headers.CacheControl?.NoStore);

        var anotherStory = await Story(creator.Client, "Mismatch Story", StoryVisibility.Public);
        Assert.Equal(HttpStatusCode.NotFound,
            (await reader.Client.PutAsJsonAsync("/api/v1/me/reading-progress",
                new UpsertReadingProgressRequest(anotherStory.Id, second.Id), Json)).StatusCode);
    }

    [Fact]
    public async Task Progress_PagedAndPerStoryQueriesApplyTheSameEligibilityPredicate()
    {
        var creator = await ActiveUser("progress-parity-creator");
        var reader = await ActiveUser("progress-parity-reader");
        var cases = new List<(StoryResponse Story, CreatorEpisodeResponse Episode)>();
        foreach (var name in new[] { "Draft Story", "Archived Story", "Deleted Story", "Hidden Story",
                     "Draft Episode", "Archived Episode", "Deleted Episode", "Hidden Episode" })
        {
            var story = await Story(creator.Client, $"Parity {name}", StoryVisibility.Public);
            var episode = await Episode(creator.Client, story.Id, "Readable Episode", 1);
            await PublishEpisodes(episode.Id);
            await PutProgress(reader.Client, story.Id, episode.Id);
            cases.Add((story, episode));
        }

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.Stories.Where(x => x.Id == cases[0].Story.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.Status, StoryStatus.Draft));
            await db.Stories.Where(x => x.Id == cases[1].Story.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.Status, StoryStatus.Archived));
            await db.Stories.Where(x => x.Id == cases[2].Story.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.Status, StoryStatus.Deleted)
                    .SetProperty(s => s.DeletedAt, DateTimeOffset.UtcNow));
            await db.Stories.Where(x => x.Id == cases[3].Story.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.ModerationVisibility, ModerationVisibility.Hidden));
            await db.Episodes.Where(x => x.Id == cases[4].Episode.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Status, EpisodeStatus.Draft));
            await db.Episodes.Where(x => x.Id == cases[5].Episode.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Status, EpisodeStatus.Archived));
            await db.Episodes.Where(x => x.Id == cases[6].Episode.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Status, EpisodeStatus.Deleted)
                    .SetProperty(e => e.DeletedAt, DateTimeOffset.UtcNow));
            await db.Episodes.Where(x => x.Id == cases[7].Episode.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.ModerationVisibility, ModerationVisibility.Hidden));
        }

        var page = await reader.Client.GetFromJsonAsync<PagedResponse<ReadingProgressResponse>>(
            "/api/v1/me/reading-progress?page=1&pageSize=20", Json);
        Assert.Empty(page!.Items);
        foreach (var (story, _) in cases)
            Assert.Equal(HttpStatusCode.NotFound,
                (await reader.Client.GetAsync($"/api/v1/me/reading-progress/{story.Id}")).StatusCode);
    }

    [Fact]
    public async Task Progress_RejectsAnonymousDraftArchivedAndDeletedEpisodes()
    {
        var creator = await ActiveUser("invalid-progress-creator");
        var reader = await ActiveUser("invalid-progress-reader");
        var story = await Story(creator.Client, "Invalid Progress", StoryVisibility.Public);
        var draft = await Episode(creator.Client, story.Id, "Draft", 1);
        var archived = await Episode(creator.Client, story.Id, "Archived", 2);
        var deleted = await Episode(creator.Client, story.Id, "Deleted", 3);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.Episodes.Where(x => x.Id == archived.Id).ExecuteUpdateAsync(x => x
                .SetProperty(e => e.Status, EpisodeStatus.Archived));
            await db.Episodes.Where(x => x.Id == deleted.Id).ExecuteUpdateAsync(x => x
                .SetProperty(e => e.Status, EpisodeStatus.Deleted).SetProperty(e => e.DeletedAt, DateTimeOffset.UtcNow));
        }
        foreach (var id in new[] { draft.Id, archived.Id, deleted.Id })
            Assert.Equal(HttpStatusCode.NotFound,
                (await reader.Client.PutAsJsonAsync("/api/v1/me/reading-progress",
                    new UpsertReadingProgressRequest(story.Id, id), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await fixture.RequireFactory().CreateClient().PutAsJsonAsync("/api/v1/me/reading-progress",
                new UpsertReadingProgressRequest(story.Id, draft.Id), Json)).StatusCode);
    }

    [Fact]
    public async Task ReaderStateSchema_HasRequiredUniqueAndRecencyIndexes()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Model;
        var bookmark = model.FindEntityType("NovelVerse.Domain.Entities.StoryBookmark")!;
        var progress = model.FindEntityType("NovelVerse.Domain.Entities.ReadingProgress")!;
        Assert.Contains(bookmark.GetIndexes(), x => x.IsUnique &&
            x.Properties.Select(p => p.Name).SequenceEqual(["UserId", "StoryId"]));
        Assert.Contains(progress.GetIndexes(), x => x.IsUnique &&
            x.Properties.Select(p => p.Name).SequenceEqual(["UserId", "StoryId"]));
        Assert.Contains(progress.GetIndexes(), x =>
            x.Properties.Select(p => p.Name).SequenceEqual(["UserId", "LastAccessedAt"]));
    }

    [Theory]
    [InlineData(StoryType.Novel)]
    [InlineData(StoryType.Comic)]
    [InlineData(StoryType.Video)]
    public async Task Progress_MapsResumeDiscriminatorForEveryStoryType(StoryType type)
    {
        var creator = await ActiveUser($"resume-creator-{type}");
        var reader = await ActiveUser($"resume-reader-{type}");
        var story = await Story(creator.Client, $"Resume {type}", StoryVisibility.Public, true, type);
        var episode = await Episode(creator.Client, story.Id, "Resume Episode", 1);
        await PublishEpisodes(episode.Id);
        var result = await PutProgress(reader.Client, story.Id, episode.Id);
        Assert.Equal(type, result.StoryType);
        Assert.Equal(story.Slug, result.StorySlug);
        Assert.Equal(episode.Slug, result.EpisodeSlug);
    }

    private async Task<ReadingProgressResponse> PutProgress(HttpClient client, Guid storyId, Guid episodeId)
    {
        using var response = await client.PutAsJsonAsync("/api/v1/me/reading-progress",
            new UpsertReadingProgressRequest(storyId, episodeId), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ReadingProgressResponse>(Json))!;
    }

    private async Task<(HttpClient Client, Guid UserId)> ActiveUser(string prefix)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var signIn = await scope.ServiceProvider.GetRequiredService<IUserService>()
            .DevelopmentSocialSignInAsync(new DevelopmentSocialSignInRequest(
                SocialProvider.Google, Guid.NewGuid().ToString(), $"{Guid.NewGuid()}@reader.test", prefix),
                CancellationToken.None);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var documents = await db.LegalDocuments.Where(x => x.IsActive && x.IsRequired).Select(x => x.Id).ToArrayAsync();
        await scope.ServiceProvider.GetRequiredService<ILegalDocumentService>().AcceptAsync(signIn.User.Id,
            new AcceptLegalDocumentsRequest(documents, AcceptanceSource.Development), CancellationToken.None);
        await db.UserProfiles.Where(x => x.UserId == signIn.User.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.CreatorSlug, $"{prefix}-{signIn.User.Id:N}"));
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signIn.Tokens.AccessToken);
        return (client, signIn.User.Id);
    }

    private async Task<StoryResponse> Story(HttpClient client, string title, StoryVisibility visibility,
        bool publish = true, StoryType type = StoryType.Novel)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var category = await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Categories
            .Where(x => x.IsActive).OrderBy(x => x.SortOrder).Select(x => x.Id).FirstAsync();
        using var created = await client.PostAsJsonAsync("/api/v1/creator/stories",
            new CreateStoryRequest(title, Synopsis: "Reader state integration synopsis",
                Visibility: visibility, CategoryIds: [category], Tags: ["reader-state"], StoryType: type), Json);
        created.EnsureSuccessStatusCode();
        var story = (await created.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
        if (!publish) return story;
        using var response = await client.PostAsync($"/api/v1/creator/stories/{story.Id}/publish", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
    }

    private static async Task<CreatorEpisodeResponse> Episode(HttpClient client, Guid storyId, string title, int number)
    {
        using var response = await client.PostAsJsonAsync($"/api/v1/creator/stories/{storyId}/episodes",
            new CreateEpisodeRequest(title, number, number), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
    }

    private async Task PublishEpisodes(params Guid[] ids)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Episodes.Where(x => ids.Contains(x.Id))
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.Status, EpisodeStatus.Published)
                .SetProperty(e => e.PublishedAt, DateTimeOffset.UtcNow));
    }
}
