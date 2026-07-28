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
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Story;

public sealed class PublicDiscoveryIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task Discovery_OnlyReturnsPublicPublishedStoriesAndMapsSafeCardMetadata()
    {
        var creator = await CreateActiveCreator();
        var categoryId = await ActiveCategoryId();
        var novel = await CreateStory(creator.Client, "Discovery Novel", StoryType.Novel, StoryVisibility.Public, categoryId);
        var comic = await CreateStory(creator.Client, "Discovery Comic", StoryType.Comic, StoryVisibility.Public, categoryId);
        var video = await CreateStory(creator.Client, "Discovery Video", StoryType.Video, StoryVisibility.Public, categoryId);
        var unlisted = await CreateStory(creator.Client, "Hidden Unlisted", StoryType.Novel, StoryVisibility.Unlisted, categoryId);
        var draft = await CreateStory(creator.Client, "Hidden Draft", StoryType.Novel, StoryVisibility.Public, categoryId, publish: false);
        var archived = await CreateStory(creator.Client, "Hidden Archived", StoryType.Novel, StoryVisibility.Public, categoryId);
        var deleted = await CreateStory(creator.Client, "Hidden Deleted", StoryType.Novel, StoryVisibility.Public, categoryId);
        var cover = new MediaAsset(Guid.NewGuid(), creator.UserId, MediaAssetPurpose.StoryCover,
            MediaStorageProvider.Local, $"2026/07/{Guid.NewGuid():N}.png", "cover.png",
            "image/png", ".png", 68, 2, 2, new string('a', 64), DateTimeOffset.UtcNow);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            db.MediaAssets.Add(cover);
            await db.SaveChangesAsync();
            await db.Stories.Where(x => x.Id == novel.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.CoverMediaAssetId, cover.Id));
            await db.Stories.Where(x => x.Id == archived.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, StoryStatus.Archived));
            await db.Stories.Where(x => x.Id == deleted.Id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, StoryStatus.Deleted)
                    .SetProperty(x => x.DeletedAt, DateTimeOffset.UtcNow));
        }

        var page = await PublicClient().GetFromJsonAsync<PagedResponse<PublicStoryResponse>>(
            "/api/v1/stories?pageSize=50", Json);
        var ids = page!.Items.Select(x => x.Id).ToHashSet();
        Assert.Contains(novel.Id, ids);
        Assert.Contains(comic.Id, ids);
        Assert.Contains(video.Id, ids);
        Assert.DoesNotContain(unlisted.Id, ids);
        Assert.DoesNotContain(draft.Id, ids);
        Assert.DoesNotContain(archived.Id, ids);
        Assert.DoesNotContain(deleted.Id, ids);

        var mapped = page.Items.Single(x => x.Id == novel.Id);
        Assert.Equal(creator.CreatorSlug, mapped.CreatorSlug);
        Assert.Equal("Discovery Tester", mapped.CreatorDisplayName);
        Assert.Equal($"/api/v1/media-assets/{cover.Id}/content", mapped.CoverUrl);
        Assert.Equal(1, mapped.PublishedEpisodeCount);
        Assert.DoesNotContain("UserId", JsonSerializer.Serialize(mapped, Json), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DirectDetail_AllowsPublishedUnlistedButConcealsOtherInaccessibleStates()
    {
        var creator = await CreateActiveCreator();
        var categoryId = await ActiveCategoryId();
        var unlisted = await CreateStory(creator.Client, "Direct Unlisted", StoryType.Video,
            StoryVisibility.Unlisted, categoryId, discoverable: false);
        var draft = await CreateStory(creator.Client, "Direct Draft", StoryType.Novel, StoryVisibility.Public, categoryId, publish: false);
        var publicClient = PublicClient();

        using var allowed = await publicClient.GetAsync($"/api/v1/stories/{creator.CreatorSlug}/{unlisted.Slug}");
        using var concealed = await publicClient.GetAsync($"/api/v1/stories/{creator.CreatorSlug}/{draft.Slug}");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, concealed.StatusCode);
    }

    [Fact]
    public async Task Discovery_FiltersByTypeAndCategoryAndSortsDeterministically()
    {
        var creator = await CreateActiveCreator();
        var categories = await ActiveCategoryIds(2);
        var first = await CreateStory(creator.Client, "Filter Novel A", StoryType.Novel, StoryVisibility.Public, categories[0]);
        var second = await CreateStory(creator.Client, "Filter Novel B", StoryType.Novel, StoryVisibility.Public, categories[0]);
        await CreateStory(creator.Client, "Other Category Comic", StoryType.Comic, StoryVisibility.Public, categories[1]);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.Stories.Where(x => x.Id == first.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.PublishedAt, DateTimeOffset.Parse("2026-01-01T00:00:00Z"))
                .SetProperty(x => x.UpdatedAt, DateTimeOffset.Parse("2026-03-01T00:00:00Z")));
            await db.Stories.Where(x => x.Id == second.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.PublishedAt, DateTimeOffset.Parse("2026-02-01T00:00:00Z"))
                .SetProperty(x => x.UpdatedAt, DateTimeOffset.Parse("2026-02-01T00:00:00Z")));
        }
        var categorySlug = await CategorySlug(categories[0]);
        var latest = await PublicClient().GetFromJsonAsync<PagedResponse<PublicStoryResponse>>(
            $"/api/v1/stories?storyType=NOVEL&categorySlug={categorySlug}&sort=LATEST&pageSize=50", Json);
        var updated = await PublicClient().GetFromJsonAsync<PagedResponse<PublicStoryResponse>>(
            $"/api/v1/stories?storyType=NOVEL&categorySlug={categorySlug}&sort=UPDATED&pageSize=50", Json);
        Assert.Equal(second.Id, latest!.Items.First(x => x.Id is var id && (id == first.Id || id == second.Id)).Id);
        Assert.Equal(first.Id, updated!.Items.First(x => x.Id is var id && (id == first.Id || id == second.Id)).Id);
        Assert.All(latest.Items.Where(x => x.Id == first.Id || x.Id == second.Id), x => Assert.Equal(StoryType.Novel, x.StoryType));

        var pageOne = await PublicClient().GetFromJsonAsync<PagedResponse<PublicStoryResponse>>(
            $"/api/v1/stories?storyType=NOVEL&categorySlug={categorySlug}&sort=LATEST&page=1&pageSize=1", Json);
        var pageTwo = await PublicClient().GetFromJsonAsync<PagedResponse<PublicStoryResponse>>(
            $"/api/v1/stories?storyType=NOVEL&categorySlug={categorySlug}&sort=LATEST&page=2&pageSize=1", Json);
        Assert.NotEqual(pageOne!.Items.Single().Id, pageTwo!.Items.Single().Id);
    }

    [Fact]
    public async Task EpisodeList_IsPublishedOnlyStableAndCategoriesAreActiveOrdered()
    {
        var creator = await CreateActiveCreator();
        var categoryId = await ActiveCategoryId();
        var story = await CreateStory(creator.Client, "Episode Discovery", StoryType.Novel,
            StoryVisibility.Unlisted, categoryId, discoverable: false);
        var second = await CreateEpisode(creator.Client, story.Id, "Second", 2, 20);
        var first = await CreateEpisode(creator.Client, story.Id, "First", 1, 10);
        await CreateEpisode(creator.Client, story.Id, "Draft", 3, 30);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.Episodes.Where(x => x.Id == first.Id || x.Id == second.Id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, EpisodeStatus.Published)
                    .SetProperty(x => x.PublishedAt, DateTimeOffset.UtcNow));
        }
        var publicClient = PublicClient();
        var episodes = await publicClient.GetFromJsonAsync<PagedResponse<PublicEpisodeResponse>>(
            $"/api/v1/stories/{creator.CreatorSlug}/{story.Slug}/episodes", Json);
        Assert.Equal([first.Id, second.Id], episodes!.Items.Select(x => x.Id));

        var categories = await publicClient.GetFromJsonAsync<CategoryResponse[]>("/api/v1/categories", Json);
        Assert.NotEmpty(categories!);
        Assert.All(categories!, x => Assert.True(x.IsActive));
        Assert.Equal(categories!.OrderBy(x => x.SortOrder).Select(x => x.Id), categories!.Select(x => x.Id));
    }

    [Fact]
    public async Task SearchFiltersRelevanceEligibilityAndLatestEpisodeMetadataAreDeterministic()
    {
        var creator = await CreateActiveCreator();
        var categoryId = await ActiveCategoryId();
        var exact = await CreateStory(creator.Client, "Thai Search Exact", StoryType.Novel,
            StoryVisibility.Public, categoryId);
        var fallback = await CreateStory(creator.Client, "Fallback Result", StoryType.Novel,
            StoryVisibility.Public, categoryId);
        var zeroEpisode = await CreateStory(creator.Client, "Zero Episode Direct", StoryType.Novel,
            StoryVisibility.Public, categoryId, discoverable: false);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.Stories.Where(x => x.Id == fallback.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Synopsis, "thai search exact in synopsis"));
        }

        var result = await PublicClient().GetFromJsonAsync<PagedResponse<PublicStoryResponse>>(
            $"/api/v1/stories?q=%20%20THAI%20%20SEARCH%20%20EXACT%20%20&sort=RELEVANCE" +
            $"&storyType=NOVEL&tag=DISCOVERY&creatorSlug={creator.CreatorSlug}" +
            "&languageCode=th&contentRating=GENERAL&pageSize=50", Json);
        var matches = result!.Items.Where(x => x.Id == exact.Id || x.Id == fallback.Id).ToArray();
        Assert.Equal(exact.Id, matches.First().Id);
        Assert.DoesNotContain(result.Items, x => x.Id == zeroEpisode.Id);
        var mapped = result.Items.Single(x => x.Id == exact.Id);
        Assert.Equal(1, mapped.PublishedEpisodeCount);
        Assert.NotNull(mapped.LatestPublishedEpisodeId);
        Assert.NotNull(mapped.LatestPublishedEpisodeSlug);
        Assert.NotNull(mapped.LatestPublishedEpisodeTitle);
        Assert.NotNull(mapped.LatestPublishedEpisodeAt);

        using var direct = await PublicClient().GetAsync(
            $"/api/v1/stories/{creator.CreatorSlug}/{zeroEpisode.Slug}");
        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        foreach (var sort in new[] { "RELEVANCE", "POPULAR", "TRENDING", "UNKNOWN" })
        {
            var path = sort == "RELEVANCE"
                ? "/api/v1/stories?sort=RELEVANCE"
                : $"/api/v1/stories?sort={sort}";
            using var invalid = await PublicClient().GetAsync(path);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
    }

    private HttpClient PublicClient() => fixture.RequireFactory().CreateClient();

    private async Task<(HttpClient Client, Guid UserId, string CreatorSlug)> CreateActiveCreator()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var signIn = await scope.ServiceProvider.GetRequiredService<IUserService>()
            .DevelopmentSocialSignInAsync(new DevelopmentSocialSignInRequest(
                SocialProvider.Google, Guid.NewGuid().ToString(), $"{Guid.NewGuid()}@discovery.test", "Discovery Tester"),
                CancellationToken.None);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var documents = await db.LegalDocuments.Where(x => x.IsActive && x.IsRequired).Select(x => x.Id).ToArrayAsync();
        await scope.ServiceProvider.GetRequiredService<ILegalDocumentService>().AcceptAsync(signIn.User.Id,
            new AcceptLegalDocumentsRequest(documents, AcceptanceSource.Development), CancellationToken.None);
        var slug = $"discovery-{signIn.User.Id:N}";
        await db.UserProfiles.Where(x => x.UserId == signIn.User.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.CreatorSlug, slug));
        var client = PublicClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signIn.Tokens.AccessToken);
        return (client, signIn.User.Id, slug);
    }

    private async Task<StoryResponse> CreateStory(HttpClient client, string title, StoryType type,
        StoryVisibility visibility, Guid categoryId, bool publish = true, bool discoverable = true)
    {
        using var createdResponse = await client.PostAsJsonAsync("/api/v1/creator/stories",
            new CreateStoryRequest(title, Synopsis: "Public discovery synopsis", Visibility: visibility,
                CategoryIds: [categoryId], Tags: ["discovery"], StoryType: type), Json);
        createdResponse.EnsureSuccessStatusCode();
        var story = (await createdResponse.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
        if (!publish) return story;
        using var response = await client.PostAsync($"/api/v1/creator/stories/{story.Id}/publish", null);
        response.EnsureSuccessStatusCode();
        var published = (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
        if (discoverable)
        {
            var episode = await CreateEpisode(client, story.Id, $"{title} Episode", 1, 1);
            await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Episodes
                .Where(x => x.Id == episode.Id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, EpisodeStatus.Published)
                    .SetProperty(x => x.PublishedAt, DateTimeOffset.UtcNow));
        }
        return published;
    }

    private static async Task<CreatorEpisodeResponse> CreateEpisode(HttpClient client, Guid storyId,
        string title, int number, int sortOrder)
    {
        using var response = await client.PostAsJsonAsync($"/api/v1/creator/stories/{storyId}/episodes",
            new CreateEpisodeRequest(title, number, sortOrder, Synopsis: $"{title} synopsis"), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
    }

    private async Task<Guid> ActiveCategoryId() => (await ActiveCategoryIds(1)).Single();
    private async Task<Guid[]> ActiveCategoryIds(int count)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Categories.AsNoTracking()
            .Where(x => x.IsActive).OrderBy(x => x.SortOrder).Take(count).Select(x => x.Id).ToArrayAsync();
    }
    private async Task<string> CategorySlug(Guid id)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Categories.AsNoTracking()
            .Where(x => x.Id == id).Select(x => x.Slug).SingleAsync();
    }
}
