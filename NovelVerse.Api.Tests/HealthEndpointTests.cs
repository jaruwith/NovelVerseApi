using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using NovelVerse.Application.Features.Health.Responses;

namespace NovelVerse.Api.Tests;

public sealed class HealthEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public HealthEndpointTests(WebApplicationFactory<Program> factory)
    {
        _client = factory
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.ClearProviders()))
            .CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task GetHealth_ReturnsCompleteHealthyResponse()
    {
        using var response = await _client.GetAsync("/api/v1/health");
        var health = await response.Content.ReadFromJsonAsync<HealthResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(health);
        Assert.False(string.IsNullOrWhiteSpace(health.Status));
        Assert.False(string.IsNullOrWhiteSpace(health.Service));
        Assert.False(string.IsNullOrWhiteSpace(health.Version));
        Assert.NotEqual(default, health.UtcTimestamp);
    }
}
