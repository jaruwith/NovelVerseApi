using System.Net;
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
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Application.Features.VideoContent.Requests;
using NovelVerse.Application.Features.VideoContent.Responses;
using NovelVerse.Application.Features.VideoContent.Services;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Video;

public sealed class YouTubeUrlParserTests
{
    [Theory]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    public void ExtractsSupportedUrls(string url, string expected) =>
        Assert.Equal(expected, YouTubeUrlParser.ExtractVideoId(url));

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("http://youtu.be/dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/playlist?list=abc")]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ&list=abc")]
    [InlineData("https://youtube.com/shorts/dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/channel/abc")]
    [InlineData("https://youtube.com/watch")]
    public void RejectsUnsupportedUrls(string url) =>
        Assert.ThrowsAny<Exception>(() => YouTubeUrlParser.ExtractVideoId(url));
}

public sealed class VideoFoundationIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) } };

    [Fact]
    public async Task VideoContentSavesReloadsPublishesAndServesPublicContract()
    {
        var (owner, creatorSlug) = await Creator();
        var categoryId = await Category();
        var storyResponse = await owner.PostAsJsonAsync("/api/v1/creator/stories",
            new CreateStoryRequest("Video Foundation", "video-foundation", "Video synopsis",
                CategoryIds: [categoryId], StoryType: StoryType.Video), Json);
        storyResponse.EnsureSuccessStatusCode();
        var story = (await storyResponse.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
        var episodeResponse = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes",
            new CreateEpisodeRequest("Video Episode", 1), Json);
        episodeResponse.EnsureSuccessStatusCode();
        var episode = (await episodeResponse.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
        var publishUrl = $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish";
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(publishUrl, null)).StatusCode);

        var url = $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/video-content";
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(url,
            new ReplaceVideoContentRequest("https://youtube.com/shorts/dQw4w9WgXcQ", null), Json)).StatusCode);
        var savedResponse = await owner.PutAsJsonAsync(url,
            new ReplaceVideoContentRequest("https://youtu.be/dQw4w9WgXcQ", "Demo"), Json);
        savedResponse.EnsureSuccessStatusCode();
        var saved = (await savedResponse.Content.ReadFromJsonAsync<VideoContentResponse>(Json))!;
        Assert.Equal("dQw4w9WgXcQ", saved.VideoId);
        Assert.Equal("YOUTUBE", saved.Provider);
        Assert.Equal("https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg", saved.ThumbnailUrl);
        Assert.Equal(saved.Id, (await owner.GetFromJsonAsync<VideoContentResponse>(url, Json))!.Id);

        (await owner.PostAsync($"/api/v1/creator/stories/{story.Id}/publish", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync(publishUrl, null)).EnsureSuccessStatusCode();
        var publicContent = await fixture.RequireFactory().CreateClient().GetFromJsonAsync<VideoContentResponse>(
            $"/api/v1/stories/{creatorSlug}/{story.Slug}/episodes/{episode.Slug}/video-content", Json);
        Assert.Equal(saved.VideoId, publicContent!.VideoId);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        Assert.Equal(saved.VideoId, (await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .VideoContents.SingleAsync(x => x.EpisodeId == episode.Id)).VideoId);
    }

    [Fact]
    public async Task NovelEpisodeRejectsVideoContent()
    {
        var (owner, _) = await Creator();
        var categoryId = await Category();
        var storyResponse = await owner.PostAsJsonAsync("/api/v1/creator/stories",
            new CreateStoryRequest("Novel Guard", Synopsis: "Novel synopsis",
                CategoryIds: [categoryId], StoryType: StoryType.Novel), Json);
        var story = (await storyResponse.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
        var episodeResponse = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes",
            new CreateEpisodeRequest("Novel Episode", 1), Json);
        var episode = (await episodeResponse.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/video-content",
            new ReplaceVideoContentRequest("https://youtu.be/dQw4w9WgXcQ", null), Json)).StatusCode);
    }

    private async Task<(HttpClient Client, string Slug)> Creator()
    {
        var raw = fixture.RequireFactory().CreateClient();
        var response = await raw.PostAsJsonAsync("/api/v1/dev/auth/social-sign-in",
            new DevelopmentSocialSignInRequest(SocialProvider.Google, Guid.NewGuid().ToString(),
                $"{Guid.NewGuid():N}@test.local", "Video Creator"), Json);
        var auth = (await response.Content.ReadFromJsonAsync<DevelopmentSignInResponse>(Json))!;
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.Tokens.AccessToken);
        var docs = await client.GetFromJsonAsync<LegalDocumentResponse[]>("/api/v1/legal-documents/current", Json);
        (await client.PostAsJsonAsync("/api/v1/legal-acceptances",
            new AcceptLegalDocumentsRequest(docs!.Where(x => x.IsRequired).Select(x => x.Id).ToArray(),
                AcceptanceSource.Development), Json)).EnsureSuccessStatusCode();
        var slug = $"video-{auth.User.Id:N}";
        (await client.PutAsJsonAsync("/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Video Creator", slug), Json)).EnsureSuccessStatusCode();
        return (client, slug);
    }

    private async Task<Guid> Category()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .Categories.Select(x => x.Id).FirstAsync();
    }
}
