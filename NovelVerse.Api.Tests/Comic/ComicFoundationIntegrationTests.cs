using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.ComicPages.Requests;
using NovelVerse.Application.Features.ComicPages.Responses;
using NovelVerse.Application.Features.Episode.Requests;
using NovelVerse.Application.Features.Episode.Responses;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Application.Features.Media.Responses;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NovelVerse.Api.Tests.Comic;

public sealed class ComicFoundationIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) } };

    [Fact]
    public async Task ComicAuthoringReordersDeletesPublishesAndServesPublicPages()
    {
        var (owner, slug) = await Creator();
        var category = await Category();
        var storyResponse = await owner.PostAsJsonAsync("/api/v1/creator/stories",
            new CreateStoryRequest("Comic Foundation", Synopsis: "Ready to publish", CategoryIds: [category],
                StoryType: StoryType.Comic), Json);
        storyResponse.EnsureSuccessStatusCode();
        var story = (await storyResponse.Content.ReadFromJsonAsync<StoryResponse>(Json))!;
        var episodeResponse = await owner.PostAsJsonAsync($"/api/v1/creator/stories/{story.Id}/episodes",
            new CreateEpisodeRequest("Comic Episode", 1), Json);
        episodeResponse.EnsureSuccessStatusCode();
        var episode = (await episodeResponse.Content.ReadFromJsonAsync<CreatorEpisodeResponse>(Json))!;
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(
            $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish", null)).StatusCode);

        var first = await Upload(owner, MediaAssetPurpose.ComicPage, new Rgba32(10, 20, 30));
        var second = await Upload(owner, MediaAssetPurpose.ComicPage, new Rgba32(40, 50, 60));
        var novel = await Upload(owner, MediaAssetPurpose.NovelContent, new Rgba32(70, 80, 90));
        var url = $"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/comic-pages";
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(url,
            new ReplaceComicPagesRequest([new(novel.Id)]), Json)).StatusCode);
        var saved = await Replace(owner, url, [first.Id, second.Id]);
        Assert.Equal([first.Id, second.Id], saved.Pages.Select(x => x.MediaAssetId));
        var reordered = await Replace(owner, url, [second.Id, first.Id]);
        Assert.Equal([second.Id, first.Id], reordered.Pages.Select(x => x.MediaAssetId));
        var deleted = await Replace(owner, url, [second.Id]);
        Assert.Single(deleted.Pages);
        Assert.Single((await owner.GetFromJsonAsync<ComicPagesResponse>(url, Json))!.Pages);

        (await owner.PostAsync($"/api/v1/creator/stories/{story.Id}/publish", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/v1/creator/stories/{story.Id}/episodes/{episode.Id}/publish", null))
            .EnsureSuccessStatusCode();
        var publicPages = await fixture.RequireFactory().CreateClient().GetFromJsonAsync<ComicPagesResponse>(
            $"/api/v1/stories/{slug}/{story.Slug}/episodes/{episode.Slug}/comic-pages", Json);
        Assert.Single(publicPages!.Pages);
        Assert.Equal(second.Id, publicPages.Pages.Single().MediaAssetId);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .ComicPages.Where(x => x.EpisodeId == episode.Id).ToArrayAsync());
    }

    private async Task<(HttpClient, string)> Creator()
    {
        var raw = fixture.RequireFactory().CreateClient();
        var response = await raw.PostAsJsonAsync("/api/v1/dev/auth/social-sign-in",
            new DevelopmentSocialSignInRequest(SocialProvider.Google, Guid.NewGuid().ToString(),
                $"{Guid.NewGuid():N}@test.local", "Comic Creator"), Json);
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<DevelopmentSignInResponse>(Json))!;
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.Tokens.AccessToken);
        var docs = await client.GetFromJsonAsync<LegalDocumentResponse[]>("/api/v1/legal-documents/current", Json);
        (await client.PostAsJsonAsync("/api/v1/legal-acceptances",
            new AcceptLegalDocumentsRequest(docs!.Where(x => x.IsRequired).Select(x => x.Id).ToArray(),
                AcceptanceSource.Development), Json)).EnsureSuccessStatusCode();
        var slug = $"comic-{auth.User.Id:N}";
        (await client.PutAsJsonAsync("/api/v1/users/me/profile",
            new UpdateUserProfileRequest("Comic Creator", slug), Json)).EnsureSuccessStatusCode();
        return (client, slug);
    }

    private async Task<Guid> Category()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .Categories.Select(x => x.Id).FirstAsync();
    }

    private static async Task<MediaAssetResponse> Upload(HttpClient client,
        MediaAssetPurpose purpose, Rgba32 color)
    {
        using var image = new Image<Rgba32>(3, 3, color);
        await using var stream = new MemoryStream();
        await image.SaveAsPngAsync(stream);
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(stream.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "page.png");
        form.Add(new StringContent(purpose == MediaAssetPurpose.ComicPage ? "COMIC_PAGE" : "NOVEL_CONTENT"), "purpose");
        var response = await client.PostAsync("/api/v1/media-assets", form);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MediaAssetResponse>(Json))!;
    }

    private static async Task<ComicPagesResponse> Replace(HttpClient client, string url, Guid[] ids)
    {
        var response = await client.PutAsJsonAsync(url,
            new ReplaceComicPagesRequest(ids.Select(x => new ComicPageRequest(x)).ToArray()), Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ComicPagesResponse>(Json))!;
    }
}
