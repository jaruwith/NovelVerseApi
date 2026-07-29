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
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Application.Features.VideoContent.Requests;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Episode;

public sealed class Sprint03AEpisodeSmokeTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) } };

    [Fact]
    public async Task CompleteEpisodeWorkflowRunsThroughHttpAndPostgreSql()
    {
        var (owner, ownerId, creatorSlug) = await Creator(true);
        var (other, _, _) = await Creator(true);
        var category = await Category();
        var story = await CreateStory(owner, new("Episode Story", Synopsis: "Ready",
            CategoryIds: [category], StoryType: StoryType.Video,
            ReadingMode: ReadingMode.RightToLeft));
        Assert.Equal(StoryType.Video, story.StoryType);
        Assert.Equal(ReadingMode.RightToLeft, story.ReadingMode);

        const string thaiTitle = "ตอนที่ หนึ่ง";
        var firstResponse = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes",
            new CreateEpisodeRequest(thaiTitle, 1), Json);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        Assert.NotNull(firstResponse.Headers.Location);
        var first = (await firstResponse.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
        Assert.Equal("ตอนที่-หนึ่ง", first.Slug);
        Assert.Equal(EpisodeStatus.Draft, first.Status);
        Assert.Equal(EpisodeVisibility.Public, first.Visibility);

        var second = await CreateEpisode(owner, story.Id, new(thaiTitle, 2, Visibility: EpisodeVisibility.Unlisted));
        Assert.Equal("ตอนที่-หนึ่ง-2", second.Slug);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.GetAsync($"/api/v1/creator/stories/{story.Id}/episodes/{first.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes",
            new CreateEpisodeRequest("Duplicate", 1), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes",
            new CreateEpisodeRequest("Duplicate slug", 3, Slug: first.Slug), Json)).StatusCode);

        var typeChange = await owner.PutAsJsonAsync($"/api/v1/creator/stories/{story.Id}",
            new UpdateStoryRequest(story.Title, story.Slug, story.Synopsis, story.LanguageCode,
                story.Visibility, story.ContentRating, null, [category], [],
                StoryType.Comic, ReadingMode.Vertical), Json);
        Assert.Equal(HttpStatusCode.Conflict, typeChange.StatusCode);

        var missing = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes/reorder",
            new ReorderEpisodesRequest([first.Id]), Json);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var duplicate = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes/reorder",
            new ReorderEpisodesRequest([first.Id, first.Id]), Json);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        var foreign = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes/reorder",
            new ReorderEpisodesRequest([first.Id, Guid.NewGuid()]), Json);
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        var reorderedResponse = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes/reorder",
            new ReorderEpisodesRequest([second.Id, first.Id]), Json);
        reorderedResponse.EnsureSuccessStatusCode();
        var reordered = (await reorderedResponse.Content.ReadFromJsonAsync<CreatorEpisodeResponse[]>(Json))!;
        Assert.Equal([1, 2], reordered.Select(x => x.SortOrder));
        Assert.Equal([2, 1], reordered.Select(x => x.EpisodeNumber));

        await SaveVideo(owner, story.Id, first.Id);
        await SaveVideo(owner, story.Id, second.Id);
        first = await Transition(owner, story.Id, first.Id, "publish");
        AssertSameDatabaseTimestamp(first.UpdatedAt, await StoryUpdatedAt(story.Id));
        second = await Transition(owner, story.Id, second.Id, "publish");
        AssertSameDatabaseTimestamp(second.UpdatedAt, await StoryUpdatedAt(story.Id));
        var slugChange = await owner.PutAsJsonAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{first.Id}",
            new UpdateEpisodeRequest(first.Title, "forbidden", 1, 2, first.Visibility), Json);
        Assert.Equal(HttpStatusCode.Conflict, slugChange.StatusCode);

        await owner.PostAsync($"/api/v1/creator/stories/{story.Id}/publish", null);
        var anonymous = fixture.RequireFactory().CreateClient();
        var publicList = await anonymous.GetFromJsonAsync<PagedResponse<PublicEpisodeResponse>>(
            $"/api/v1/stories/{creatorSlug}/{story.Slug}/episodes?page=1&pageSize=1", Json);
        Assert.Single(publicList!.Items);
        Assert.Equal(first.Id, publicList.Items.Single().Id);
        Assert.Equal(1, publicList.TotalItems);
        var directUnlisted = await anonymous.GetFromJsonAsync<PublicEpisodeResponse>(
            $"/api/v1/stories/{creatorSlug}/{story.Slug}/episodes/{second.Slug}", Json);
        Assert.Equal(second.Id, directUnlisted!.Id);

        var archivedEpisode = await Transition(owner, story.Id, first.Id, "archive");
        AssertSameDatabaseTimestamp(archivedEpisode.UpdatedAt, await StoryUpdatedAt(story.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(
            $"/api/v1/stories/{creatorSlug}/{story.Slug}/episodes/{first.Slug}")).StatusCode);
        var restored = await Transition(owner, story.Id, first.Id, "restore");
        AssertSameDatabaseTimestamp(restored.UpdatedAt, await StoryUpdatedAt(story.Id));
        Assert.Equal(EpisodeStatus.Draft, restored.Status);
        await owner.DeleteAsync($"/api/v1/creator/stories/{story.Id}/episodes/{first.Id}");
        var deletedEpisodeUpdatedAt = await EpisodeUpdatedAt(first.Id);
        AssertSameDatabaseTimestamp(deletedEpisodeUpdatedAt, await StoryUpdatedAt(story.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{first.Id}")).StatusCode);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.True(await db.Episodes.AnyAsync(x => x.Id == first.Id && x.DeletedAt != null));
        Assert.Equal(ownerId, (await db.Stories.SingleAsync(x => x.Id == story.Id)).CreatorUserId);
    }

    [Fact]
    public async Task InactiveUserCannotManageEpisodes_AndOpenApiContainsEveryRoute()
    {
        var (active, _, _) = await Creator(true);
        var category = await Category();
        var story = await CreateStory(active, new("Owner", Synopsis: "Ready", CategoryIds: [category]));
        var (inactive, _, _) = await Creator(false);
        Assert.Equal(HttpStatusCode.Forbidden, (await inactive.PostAsJsonAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes", new CreateEpisodeRequest("No", 1), Json)).StatusCode);
        using var doc = JsonDocument.Parse(await fixture.RequireFactory().CreateClient().GetStringAsync("/openapi/v1.json"));
        var paths = doc.RootElement.GetProperty("paths");
        string[] expected =
        [
            "/api/v1/creator/stories/{storyId}/episodes",
            "/api/v1/creator/stories/{storyId}/episodes/{episodeId}",
            "/api/v1/creator/stories/{storyId}/episodes/{episodeId}/publish",
            "/api/v1/creator/stories/{storyId}/episodes/{episodeId}/archive",
            "/api/v1/creator/stories/{storyId}/episodes/{episodeId}/restore",
            "/api/v1/creator/stories/{storyId}/episodes/reorder",
            "/api/v1/stories/{creatorSlug}/{storySlug}/episodes",
            "/api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}"
        ];
        Assert.All(expected, path => Assert.True(paths.TryGetProperty(path, out _), path));
    }

    private async Task<(HttpClient, Guid, string)> Creator(bool activate)
    {
        var raw = fixture.RequireFactory().CreateClient();
        var signInResponse = await raw.PostAsJsonAsync("/api/v1/dev/auth/social-sign-in",
            new DevelopmentSocialSignInRequest(SocialProvider.Google, $"3a-{Guid.NewGuid()}",
                $"3a-{Guid.NewGuid()}@test.local", "Creator"), Json);
        signInResponse.EnsureSuccessStatusCode();
        var signIn = (await signInResponse.Content.ReadFromJsonAsync<DevelopmentSignInResponse>(Json))!;
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signIn.Tokens.AccessToken);
        var slug = $"sprint-3a-{signIn.User.Id:N}";
        if (activate)
        {
            var documents = await client.GetFromJsonAsync<LegalDocumentResponse[]>("/api/v1/legal-documents/current", Json);
            await client.PostAsJsonAsync("/api/v1/legal-acceptances",
                new AcceptLegalDocumentsRequest(documents!.Where(x => x.IsRequired).Select(x => x.Id).ToArray(), AcceptanceSource.Development), Json);
            await client.PutAsJsonAsync("/api/v1/users/me/profile", new UpdateUserProfileRequest("Creator", slug), Json);
        }
        return (client, signIn.User.Id, slug);
    }
    private async Task<Guid> Category()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Categories.Select(x => x.Id).FirstAsync();
    }
    private static async Task<StoryResponse> CreateStory(HttpClient c, CreateStoryRequest request)
    {
        var r = await c.PostAsJsonAsync("/api/v1/creator/stories", request, Json); r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
    }
    private static async Task<CreatorEpisodeResponse> CreateEpisode(HttpClient c, Guid story, CreateEpisodeRequest request)
    {
        var r = await c.PostAsJsonAsync($"/api/v1/creator/stories/{story}/episodes", request, Json); r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
    }
    private static async Task<CreatorEpisodeResponse> Transition(HttpClient c, Guid story, Guid episode, string action)
    {
        var r = await c.PostAsync($"/api/v1/creator/stories/{story}/episodes/{episode}/{action}", null); r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
    }

    private async Task<DateTimeOffset> StoryUpdatedAt(Guid storyId)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Stories
            .Where(x => x.Id == storyId).Select(x => x.UpdatedAt).SingleAsync();
    }

    private async Task<DateTimeOffset> EpisodeUpdatedAt(Guid episodeId)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Episodes
            .Where(x => x.Id == episodeId).Select(x => x.UpdatedAt).SingleAsync();
    }

    private static void AssertSameDatabaseTimestamp(DateTimeOffset expected, DateTimeOffset actual) =>
        Assert.InRange((expected - actual).Duration(), TimeSpan.Zero, TimeSpan.FromTicks(10));

    private static async Task SaveVideo(HttpClient client, Guid storyId, Guid episodeId) =>
        (await client.PutAsJsonAsync(
            $"/api/v1/creator/stories/{storyId}/episodes/{episodeId}/video-content",
            new ReplaceVideoContentRequest("https://youtu.be/dQw4w9WgXcQ", null), Json))
        .EnsureSuccessStatusCode();
}
