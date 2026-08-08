using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NovelVerse.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace NovelVerse.Api.Tests.Identity;

public sealed class PostgreSqlIdentityFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    public string MediaRoot { get; } = Path.Combine(Path.GetTempPath(), $"novelverse-media-tests-{Guid.NewGuid():N}");

    public WebApplicationFactory<Program>? Factory { get; private set; }
    public string? UnavailableReason { get; private set; }
    public bool IsAvailable => Factory is not null;

    public async Task InitializeAsync()
    {
        try
        {
            _container = new PostgreSqlBuilder("postgres:16-alpine")
                .WithDatabase("novelverse_tests")
                .WithUsername("novelverse")
                .WithPassword("novelverse_tests")
                .Build();
            await _container.StartAsync();
            Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("MediaStorage:LocalRoot", MediaRoot);
                builder.UseSetting("MediaStorage:MaxFileSizeBytes", "1024");
                builder.UseSetting("MediaStorage:MaxWidth", "100");
                builder.UseSetting("MediaStorage:MaxHeight", "100");
                builder.UseSetting("Notifications:Worker:Enabled", "false");
                builder.ConfigureLogging(logging => logging.ClearProviders());
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<DbContextOptions<NovelVerseDbContext>>();
                    services.AddSingleton<SqlCommandCounter>();
                    services.AddDbContext<NovelVerseDbContext>((provider, options) =>
                        options
                            .UseNpgsql(_container.GetConnectionString())
                            .AddInterceptors(provider.GetRequiredService<SqlCommandCounter>()));
                });
            });
            using var scope = Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Database.MigrateAsync();
        }
        catch (Exception exception)
        {
            UnavailableReason = $"Docker/PostgreSQL Testcontainers unavailable: {exception.Message}";
        }
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null) await Factory.DisposeAsync();
        if (_container is not null) await _container.DisposeAsync();
        var resolved = Path.GetFullPath(MediaRoot);
        var temp = Path.GetFullPath(Path.GetTempPath());
        if (resolved.StartsWith(temp, StringComparison.OrdinalIgnoreCase) && Directory.Exists(resolved))
            Directory.Delete(resolved, recursive: true);
    }

    public WebApplicationFactory<Program> RequireFactory()
    {
        if (Factory is null || UnavailableReason is not null)
            throw new InvalidOperationException(UnavailableReason ?? "Docker is unavailable.");
        return Factory;
    }
}
