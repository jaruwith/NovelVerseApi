using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;

namespace NovelVerse.Api.Tests;

public sealed class DeploymentHealthEndpointTests : IAsyncLifetime
{
    private PostgreSqlContainer _postgres = null!;
    private WebApplicationFactory<Program> _healthyFactory = null!;

    public async Task InitializeAsync()
    {
        _postgres = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("novelverse_health_tests")
            .WithUsername("novelverse")
            .WithPassword("novelverse_health_tests")
            .Build();
        await _postgres.StartAsync();
        _healthyFactory = CreateFactory(_postgres.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        await _healthyFactory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Liveness_IsAnonymousFastAndIndependentOfPostgreSql()
    {
        await using var unavailableFactory = CreateFactory(UnavailableConnectionString());
        using var client = unavailableFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var timer = Stopwatch.StartNew();
        using var response = await client.GetAsync("/api/v1/health/live");
        timer.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(2), $"Liveness took {timer.Elapsed}.");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("Healthy", (await response.Content.ReadFromJsonAsync<ProbeResponse>())?.Status);
    }

    [Fact]
    public async Task Readiness_IsHealthyWithoutMutatingSchemaOrApplyingMigrations()
    {
        var before = await CountPublicTablesAsync();
        using var client = _healthyFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/api/v1/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("Healthy", (await response.Content.ReadFromJsonAsync<ProbeResponse>())?.Status);
        Assert.Equal(before, await CountPublicTablesAsync());
        Assert.Equal(0, before);
    }

    [Fact]
    public async Task Readiness_IsBoundedAndNonReadyWhenPostgreSqlIsUnavailable()
    {
        await using var unavailableFactory = CreateFactory(UnavailableConnectionString());
        using var client = unavailableFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var timer = Stopwatch.StartNew();
        using var response = await client.GetAsync("/api/v1/health/ready");
        timer.Stop();
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Readiness took {timer.Elapsed}.");
        Assert.Contains("Unhealthy", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Password", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Readiness_IsNonReadyWhenDurableMediaMountIsRequiredButAbsent()
    {
        await using var factory = CreateFactory(_postgres.GetConnectionString(), requireDurableMediaMount: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/api/v1/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Unhealthy", body, StringComparison.Ordinal);
        Assert.DoesNotContain("/proc/", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExistingMetadataHealthEndpoint_RemainsAvailableWithoutAuthentication()
    {
        using var client = _healthyFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("NovelVerse.Api", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> CreateFactory(string connectionString, bool requireDurableMediaMount = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:NovelVerse", connectionString);
            builder.UseSetting("Notifications:Worker:Enabled", "false");
            builder.UseSetting("Deployment:RequireDurableMediaMount", requireDurableMediaMount.ToString());
            builder.ConfigureLogging(logging => logging.ClearProviders());
        });

    private async Task<int> CountPublicTablesAsync()
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'", connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static string UnavailableConnectionString() =>
        "Host=127.0.0.1;Port=1;Database=novelverse;Username=novelverse;Password=not-a-secret;Timeout=1;Command Timeout=1";

    private sealed record ProbeResponse(string Status);
}
