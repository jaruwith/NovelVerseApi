using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Episode.Requests;
using NovelVerse.Application.Features.Episode.Responses;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Application.Features.NovelContent.Requests;
using NovelVerse.Application.Features.NovelContent.Responses;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.NovelContent;

public sealed class Sprint03BNovelContentSmokeTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) } };

    [Fact]
    public async Task CompleteNovelContentWorkflowRunsThroughHttpAndPostgreSql()
    {
        var (owner, creatorSlug) = await Creator();
        var (other, _) = await Creator();
        var category = await Category();
        var story = await Story(owner, category, StoryType.Novel);
        var episode = await Episode(owner, story.Id, EpisodeVisibility.Unlisted);
        var contentUrl = $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/content";

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(contentUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.RequireFactory().CreateClient()
            .PutAsJsonAsync(contentUrl, new ReplaceNovelContentRequest([]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(contentUrl,
            new ReplaceNovelContentRequest(null), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(contentUrl,
            new ReplaceNovelContentRequest([new(EpisodeContentBlockType.Text, " ")]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(contentUrl,
            new ReplaceNovelContentRequest([new(EpisodeContentBlockType.Text, "<script>alert(1)</script>")]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(contentUrl,
            new ReplaceNovelContentRequest([new(EpisodeContentBlockType.Text,
                new string('x', 20_001))]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(contentUrl,
            new ReplaceNovelContentRequest([new(EpisodeContentBlockType.Image)]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(contentUrl,
            new ReplaceNovelContentRequest([new(EpisodeContentBlockType.Divider, "no")]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(contentUrl,
            new ReplaceNovelContentRequest([new((EpisodeContentBlockType)999)]), Json)).StatusCode);

        var empty = await Replace(owner, contentUrl, []);
        Assert.Empty(empty.Blocks);
        Assert.Equal(0, empty.WordCount);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish", null)).StatusCode);

        var imageOnly = await Replace(owner, contentUrl,
            [new(EpisodeContentBlockType.Image, MediaAssetId: Guid.NewGuid()),
             new(EpisodeContentBlockType.Divider)]);
        Assert.Equal(0, imageOnly.WordCount);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish", null)).StatusCode);

        var imageId = Guid.NewGuid();
        var mixed = await Replace(owner, contentUrl,
        [
            new(EpisodeContentBlockType.Text, "  hello ภาษาไทย  "),
            new(EpisodeContentBlockType.Image, MediaAssetId: imageId),
            new(EpisodeContentBlockType.Divider),
            new(EpisodeContentBlockType.Text, "second block")
        ]);
        Assert.Equal([1, 2, 3, 4], mixed.Blocks.Select(x => x.SortOrder));
        Assert.Equal([EpisodeContentBlockType.Text, EpisodeContentBlockType.Image,
            EpisodeContentBlockType.Divider, EpisodeContentBlockType.Text],
            mixed.Blocks.Select(x => x.Type));
        Assert.Equal("hello ภาษาไทย", mixed.Blocks.First().TextContent);
        Assert.True(mixed.WordCount > 4);

        var replaced = await Replace(owner, contentUrl,
            [new(EpisodeContentBlockType.Text, "replacement")]);
        Assert.Single(replaced.Blocks);
        Assert.Equal(1, replaced.Blocks.Single().SortOrder);
        Assert.Equal(1, replaced.WordCount);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var persisted = await db.EpisodeContentBlocks.Where(x => x.EpisodeId == episode.Id)
                .OrderBy(x => x.SortOrder).ToArrayAsync();
            Assert.Single(persisted);
            Assert.Equal(persisted.Length, persisted.Select(x => x.SortOrder).Distinct().Count());
        }

        var anonymous = fixture.RequireFactory().CreateClient();
        var publicUrl = $"/api/v1/stories/{creatorSlug}/{story.Slug}/episodes/{episode.Slug}/content";
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(publicUrl)).StatusCode);
        var publishEpisode = await owner.PostAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish", null);
        publishEpisode.EnsureSuccessStatusCode();
        var detail = await publishEpisode.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json);
        Assert.Equal(1, detail!.WordCount);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(publicUrl)).StatusCode);
        (await owner.PostAsync($"/api/v1/creator/stories/{story.Id}/publish", null)).EnsureSuccessStatusCode();
        var publicContent = await anonymous.GetFromJsonAsync<NovelContentResponse>(publicUrl, Json);
        Assert.Single(publicContent!.Blocks);
        Assert.Equal(1, publicContent.WordCount);

        (await owner.PostAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/archive", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(publicUrl)).StatusCode);
        (await owner.PostAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/restore", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish", null)).EnsureSuccessStatusCode();
        (await owner.DeleteAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(publicUrl)).StatusCode);

        var deletedEpisode = await Episode(owner, story.Id, EpisodeVisibility.Public);
        await owner.DeleteAsync($"/api/v1/creator/stories/{story.Id}/episodes/{deletedEpisode.Id}");
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsJsonAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{deletedEpisode.Id}/content",
            new ReplaceNovelContentRequest([]), Json)).StatusCode);
    }

    [Fact]
    public async Task ComicAndVideoRejectNovelBlocks_AndOpenApiContainsContentRoutes()
    {
        var (owner, _) = await Creator();
        var category = await Category();
        foreach (var type in new[] { StoryType.Comic, StoryType.Video })
        {
            var story = await Story(owner, category, type);
            var episode = await Episode(owner, story.Id, EpisodeVisibility.Public);
            var response = await owner.PutAsJsonAsync(
                $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/content",
                new ReplaceNovelContentRequest([new(EpisodeContentBlockType.Text, "text")]), Json);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            (await owner.PostAsync(
                $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish", null))
                .EnsureSuccessStatusCode();
        }
        using var doc = JsonDocument.Parse(await fixture.RequireFactory().CreateClient()
            .GetStringAsync("/openapi/v1.json"));
        var paths = doc.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty(
            "/api/v1/creator/stories/{storyId}/episodes/{episodeId}/content", out _));
        Assert.True(paths.TryGetProperty(
            "/api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/content", out _));
    }

    private async Task<(HttpClient Client, string CreatorSlug)> Creator()
    {
        var raw = fixture.RequireFactory().CreateClient();
        var signIn = await raw.PostAsJsonAsync("/api/v1/dev/auth/social-sign-in",
            new DevelopmentSocialSignInRequest(SocialProvider.Google, $"3b-{Guid.NewGuid()}",
                $"3b-{Guid.NewGuid()}@test.local", "Creator"), Json);
        signIn.EnsureSuccessStatusCode();
        var auth = (await signIn.Content.ReadFromJsonAsync<DevelopmentSignInResponse>(Json))!;
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.Tokens.AccessToken);
        var docs = await client.GetFromJsonAsync<LegalDocumentResponse[]>(
            "/api/v1/legal-documents/current", Json);
        (await client.PostAsJsonAsync("/api/v1/legal-acceptances",
            new AcceptLegalDocumentsRequest(docs!.Where(x => x.IsRequired).Select(x => x.Id).ToArray(),
                AcceptanceSource.Development), Json)).EnsureSuccessStatusCode();
        var slug = $"sprint-3b-{auth.User.Id:N}";
        (await client.PutAsJsonAsync("/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Creator", slug), Json)).EnsureSuccessStatusCode();
        return (client, slug);
    }
    private async Task<Guid> Category()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .Categories.Select(x => x.Id).FirstAsync();
    }
    private static async Task<StoryResponse> Story(HttpClient client, Guid category, StoryType type)
    {
        var response = await client.PostAsJsonAsync("/api/v1/creator/stories",
            new CreateStoryRequest($"Story {Guid.NewGuid():N}", Synopsis: "Ready",
                CategoryIds: [category], StoryType: type), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
    }
    private static async Task<CreatorEpisodeResponse> Episode(
        HttpClient client, Guid storyId, EpisodeVisibility visibility)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/v1/creator/stories/{storyId}/episodes",
            new CreateEpisodeRequest($"Episode {Guid.NewGuid():N}", Random.Shared.Next(1, int.MaxValue),
                Visibility: visibility), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
    }
    private static async Task<NovelContentResponse> Replace(HttpClient client, string url,
        IReadOnlyCollection<NovelContentBlockRequest> blocks)
    {
        var response = await client.PutAsJsonAsync(url, new ReplaceNovelContentRequest(blocks), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<NovelContentResponse>(Json))!;
    }
}
