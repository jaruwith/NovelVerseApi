using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Application.Features.Identity.Responses;
using NovelVerse.Application.Features.Media.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NovelVerse.Api.Tests.Media;

public sealed class MediaAssetIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) } };

    [Theory]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("png", "image/png")]
    [InlineData("webp", "image/webp")]
    public async Task ValidImagesAreInspectedPersistedAndPubliclyDelivered(string format, string mime)
    {
        var owner = await ActiveUser();
        var response = await Upload(owner, await Image(format, 3, 2), $"ignored.{format}", mime);
        response.EnsureSuccessStatusCode();
        var asset = (await response.Content.ReadFromJsonAsync<MediaAssetResponse>(Json))!;
        Assert.Equal((3, 2, mime), (asset.Width, asset.Height, asset.MimeType));
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var persisted = await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .MediaAssets.SingleAsync(x => x.Id == asset.Id);
        Assert.Equal(64, persisted.Sha256Hash.Length);
        Assert.DoesNotContain("ignored", persisted.StorageKey);
        var keySegments = persisted.StorageKey.Split('/');
        Assert.Equal(3, keySegments.Length);
        Assert.All(keySegments, segment => Assert.NotEqual("..", segment));
        var content = await fixture.RequireFactory().CreateClient().GetAsync(asset.ContentUrl);
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        Assert.Equal(mime, content.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", content.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task ValidationAuthenticationOwnershipAndDeletionAreEnforced()
    {
        var anonymous = fixture.RequireFactory().CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Upload(anonymous, await Image("png", 2, 2), "x.png", "image/png")).StatusCode);
        var owner = await ActiveUser();
        var other = await ActiveUser();
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(owner, [], "empty.png", "image/png")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(owner, new byte[1100], "large.png", "image/png")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(owner, [1, 2, 3], "fake.png", "image/png")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Upload(owner, await Image("png", 2, 2), "spoof.jpg", "image/jpeg")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Upload(owner, await Image("png", 101, 1), "wide.png", "image/png")).StatusCode);
        var uploaded = await Upload(owner, await Image("png", 2, 2), "../../unsafe.exe", "image/png");
        uploaded.EnsureSuccessStatusCode();
        var asset = (await uploaded.Content.ReadFromJsonAsync<MediaAssetResponse>(Json))!;
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/media-assets/{asset.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/v1/media-assets/{asset.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/v1/media-assets/{asset.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(asset.ContentUrl)).StatusCode);
    }

    [Fact]
    public async Task OpenApiDiscoversAllMediaRoutes()
    {
        using var document = JsonDocument.Parse(await fixture.RequireFactory().CreateClient()
            .GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/v1/media-assets", out var collection));
        Assert.True(collection.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/v1/media-assets/{mediaAssetId}", out var item));
        Assert.True(item.TryGetProperty("get", out _));
        Assert.True(item.TryGetProperty("delete", out _));
        Assert.True(paths.TryGetProperty("/api/v1/media-assets/{mediaAssetId}/content", out _));
    }

    private async Task<HttpClient> ActiveUser()
    {
        var raw = fixture.RequireFactory().CreateClient();
        var signIn = await raw.PostAsJsonAsync("/api/v1/dev/auth/social-sign-in",
            new DevelopmentSocialSignInRequest(SocialProvider.Google, Guid.NewGuid().ToString(),
                $"{Guid.NewGuid():N}@test.local", "Media Owner"), Json);
        signIn.EnsureSuccessStatusCode();
        var auth = (await signIn.Content.ReadFromJsonAsync<DevelopmentSignInResponse>(Json))!;
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.Tokens.AccessToken);
        var docs = await client.GetFromJsonAsync<LegalDocumentResponse[]>("/api/v1/legal-documents/current", Json);
        (await client.PostAsJsonAsync("/api/v1/legal-acceptances",
            new AcceptLegalDocumentsRequest(docs!.Where(x => x.IsRequired).Select(x => x.Id).ToArray(),
                AcceptanceSource.Development), Json)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<HttpResponseMessage> Upload(HttpClient client, byte[] bytes,
        string filename, string contentType)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", filename);
        form.Add(new StringContent("NOVEL_CONTENT"), "purpose");
        return await client.PostAsync("/api/v1/media-assets", form);
    }

    private static async Task<byte[]> Image(string format, int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(30, 80, 180));
        await using var stream = new MemoryStream();
        switch (format)
        {
            case "jpeg": await image.SaveAsJpegAsync(stream); break;
            case "png": await image.SaveAsPngAsync(stream); break;
            case "webp": await image.SaveAsWebpAsync(stream); break;
        }
        return stream.ToArray();
    }
}
