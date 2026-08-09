using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using NovelVerse.Infrastructure;

namespace NovelVerse.Api.Tests;

public sealed class DeploymentConfigurationValidationTests
{
    [Fact]
    public void Production_registration_rejects_missing_runtime_password()
    {
        var configuration = Configuration(
            "Host=db.internal;Database=novelverse;Username=novelverse_runtime;SSL Mode=VerifyFull");

        var error = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddInfrastructure(configuration, isDevelopment: false));

        Assert.Equal(
            "Connection string 'NovelVerse' must contain a deployed runtime credential outside Development.",
            error.Message);
    }

    [Theory]
    [InlineData("Disable")]
    [InlineData("Require")]
    [InlineData("VerifyCA")]
    public void Production_registration_requires_full_certificate_and_hostname_validation(string sslMode)
    {
        var configuration = Configuration(
            $"Host=db.internal;Database=novelverse;Username=novelverse_runtime;Password=not-a-real-secret;SSL Mode={sslMode}");

        var error = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddInfrastructure(configuration, isDevelopment: false));

        Assert.Equal(
            "Connection string 'NovelVerse' must use SSL Mode=VerifyFull outside Development.",
            error.Message);
    }

    [Fact]
    public void Production_registration_accepts_complete_deployment_contract_without_connecting()
    {
        var configuration = Configuration(
            "Host=db.internal;Database=novelverse;Username=novelverse_runtime;Password=not-a-real-secret;SSL Mode=VerifyFull;Maximum Pool Size=30");

        var services = new ServiceCollection().AddInfrastructure(configuration, isDevelopment: false);

        Assert.NotEmpty(services);
    }

    [Fact]
    public void Production_registration_rejects_runtime_pool_budget_mismatch()
    {
        var configuration = Configuration(
            "Host=db.internal;Database=novelverse;Username=novelverse_runtime;Password=not-a-real-secret;SSL Mode=VerifyFull;Maximum Pool Size=31");

        var error = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddInfrastructure(configuration, isDevelopment: false));

        Assert.Equal(
            "Connection string 'NovelVerse' Maximum Pool Size does not match the deployment budget.",
            error.Message);
    }

    [Fact]
    public void Development_registration_retains_local_connection_convenience()
    {
        var configuration = Configuration(
            "Host=localhost;Database=novelverse;Username=postgres;Password=postgres;SSL Mode=Disable");

        var services = new ServiceCollection().AddInfrastructure(configuration, isDevelopment: true);

        Assert.NotEmpty(services);
    }

    [Fact]
    public async Task Telemetry_destination_loss_does_not_block_liveness()
    {
        using var factory = ProductionFactory(builder =>
        {
            builder.UseSetting("Observability:Enabled", "true");
            builder.UseSetting("APPLICATIONINSIGHTS_CONNECTION_STRING", "");
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        using var response = await client.GetAsync("/api/v1/health/live");

        response.EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("Jwt:Issuer", "", "JWT issuer is required.")]
    [InlineData("Jwt:Audience", "", "JWT audience is required.")]
    [InlineData("Jwt:AccessTokenMinutes", "0", "JWT token lifetimes must be positive.")]
    [InlineData("Jwt:RefreshTokenDays", "0", "JWT token lifetimes must be positive.")]
    public void Production_startup_rejects_invalid_JWT_contract(
        string setting,
        string value,
        string expectedMessage)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:NovelVerse",
                $"Host=production-test.invalid;Database=novelverse;Username=novelverse_runtime;Password={new string('x', 32)};SSL Mode=VerifyFull");
            builder.UseSetting("Jwt:SigningKey", "production-test-only-signing-key-with-at-least-32-characters");
            builder.UseSetting("Notifications:Cursor:CurrentKeyId", "production-test");
            builder.UseSetting("Notifications:Cursor:CurrentKeyBase64",
                "cHJvZHVjdGlvbi10ZXN0LWN1cnNvci1rZXktd2l0aC0zMi1ieXRlcw==");
            builder.UseSetting("Notifications:Worker:Enabled", "false");
            builder.UseSetting("Deployment:ExpectedRuntimeMaxPoolSize", "30");
            builder.UseSetting(setting, value);
        });

        var error = Assert.ThrowsAny<Exception>(() => _ = factory.Services);

        Assert.Contains(expectedMessage, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_forwarded_headers_accept_only_the_ACA_owned_protocol_field()
    {
        using var factory = ProductionFactory(_ => { });

        var options = factory.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        Assert.Equal(1, options.ForwardLimit);
        Assert.Equal(ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
        Assert.Empty(options.KnownProxies);
        Assert.Empty(options.KnownIPNetworks);
        Assert.Empty(options.AllowedHosts);
    }

    private static WebApplicationFactory<Program> ProductionFactory(Action<IWebHostBuilder> configure) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:NovelVerse",
                $"Host=production-test.invalid;Database=novelverse;Username=novelverse_runtime;Password={new string('x', 32)};SSL Mode=VerifyFull;Maximum Pool Size=30");
            builder.UseSetting("Jwt:SigningKey", "production-test-only-signing-key-with-at-least-32-characters");
            builder.UseSetting("Notifications:Cursor:CurrentKeyId", "production-test");
            builder.UseSetting("Notifications:Cursor:CurrentKeyBase64",
                "cHJvZHVjdGlvbi10ZXN0LWN1cnNvci1rZXktd2l0aC0zMi1ieXRlcw==");
            builder.UseSetting("Notifications:Worker:Enabled", "false");
            builder.UseSetting("Deployment:ExpectedRuntimeMaxPoolSize", "30");
            configure(builder);
        });

    private static IConfiguration Configuration(string connectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:NovelVerse"] = connectionString,
                ["Deployment:ExpectedRuntimeMaxPoolSize"] = "30"
            })
            .Build();
}
