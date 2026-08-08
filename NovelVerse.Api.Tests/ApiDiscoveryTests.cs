using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace NovelVerse.Api.Tests;

public sealed class ApiDiscoveryTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ApiDiscoveryTests(WebApplicationFactory<Program> factory)
    {
        _client = factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureLogging(logging => logging.ClearProviders());
            })
            .CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Development_DiscoveryEndpointsLoadAndRootIsUnmapped()
    {
        using var openApi = await _client.GetAsync("/openapi/v1.json");
        using var scalar = await _client.GetAsync("/scalar/v1");
        using var root = await _client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
        Assert.Equal(HttpStatusCode.OK, scalar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, root.StatusCode);
    }

    [Fact]
    public async Task OpenApi_DeclaresJwtBearerForAuthenticatedOperationsOnly()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        var bearer = root.GetProperty("components")
            .GetProperty("securitySchemes")
            .GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
        Assert.Equal("JWT", bearer.GetProperty("bearerFormat").GetString());

        var paths = root.GetProperty("paths");
        AssertBearerRequired(paths.GetProperty("/api/v1/users/me").GetProperty("get"));
        AssertBearerRequired(paths.GetProperty("/api/v1/users/me/profile").GetProperty("put"));
        Assert.False(paths.GetProperty("/api/v1/stories").GetProperty("get").TryGetProperty("security", out _));
        var discoveryParameters = paths.GetProperty("/api/v1/stories").GetProperty("get")
            .GetProperty("parameters").EnumerateArray()
            .Select(parameter => parameter.GetProperty("name").GetString()).ToArray();
        Assert.All(new[] { "q", "page", "pageSize", "storyType", "categorySlug", "tag",
            "creatorSlug", "languageCode", "contentRating", "sort" },
            parameter => Assert.Contains(parameter, discoveryParameters));
        Assert.True(paths.TryGetProperty("/api/v1/stories/{creatorSlug}/{storySlug}", out _));
        Assert.True(paths.TryGetProperty("/api/v1/stories/{creatorSlug}/{storySlug}/episodes", out _));
        Assert.True(paths.TryGetProperty("/api/v1/categories", out _));
        AssertBearerRequired(paths.GetProperty("/api/v1/me/library").GetProperty("get"));
        AssertBearerRequired(paths.GetProperty("/api/v1/me/library/stories/{storyId}").GetProperty("post"));
        AssertBearerRequired(paths.GetProperty("/api/v1/me/reading-progress").GetProperty("put"));
        AssertBearerRequired(paths.GetProperty("/api/v1/me/reading-progress/{storyId}").GetProperty("get"));
        Assert.False(paths.GetProperty("/api/v1/auth/refresh").GetProperty("post").TryGetProperty("security", out _));
    }

    [Fact]
    public async Task OpenApi_DoesNotPublishDeploymentProbeEndpoints()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/health", out _));
        Assert.False(paths.TryGetProperty("/api/v1/health/live", out _));
        Assert.False(paths.TryGetProperty("/api/v1/health/ready", out _));
    }

    private static void AssertBearerRequired(JsonElement operation)
    {
        var security = operation.GetProperty("security");
        Assert.Contains(security.EnumerateArray(), requirement =>
            requirement.TryGetProperty("Bearer", out var scopes) &&
            scopes.ValueKind == JsonValueKind.Array);
    }
}
