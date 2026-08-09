using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using NovelVerse.Application.Features.Media;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Health;

public static class DeploymentHealthChecks
{
    private static readonly string[] LiveTag = ["live"];
    private static readonly string[] ReadyTag = ["ready"];

    public static IServiceCollection AddDeploymentHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: LiveTag)
            .AddCheck<PostgreSqlReadinessHealthCheck>(
                "postgresql",
                failureStatus: HealthStatus.Unhealthy,
                tags: ReadyTag,
                timeout: TimeSpan.FromSeconds(3))
            .AddCheck<DurableMediaReadinessHealthCheck>(
                "durable-media",
                failureStatus: HealthStatus.Unhealthy,
                tags: ReadyTag,
                timeout: TimeSpan.FromSeconds(3));
        return services;
    }

    public static IEndpointRouteBuilder MapDeploymentHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/api/v1/health/live", ProbeOptions(LiveTag))
            .AllowAnonymous();
        endpoints.MapHealthChecks("/api/v1/health/ready", ProbeOptions(ReadyTag))
            .AllowAnonymous();
        return endpoints;
    }

    private static HealthCheckOptions ProbeOptions(IReadOnlyCollection<string> tags) => new()
    {
        Predicate = registration => registration.Tags.Overlaps(tags),
        ResponseWriter = static (context, report) =>
        {
            context.Response.ContentType = "application/json";
            context.Response.Headers.CacheControl = "no-store";
            return context.Response.WriteAsJsonAsync(
                new ProbeResponse(report.Status == HealthStatus.Healthy ? "Healthy" : "Unhealthy"),
                cancellationToken: context.RequestAborted);
        }
    };

    private sealed record ProbeResponse(string Status);
}

internal sealed class DurableMediaReadinessHealthCheck(
    IConfiguration configuration,
    IOptions<MediaStorageOptions> mediaOptions,
    IHostEnvironment environment) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue<bool>("Deployment:RequireDurableMediaMount"))
            return HealthCheckResult.Healthy();

        try
        {
            var root = Path.GetFullPath(Path.IsPathRooted(mediaOptions.Value.LocalRoot)
                ? mediaOptions.Value.LocalRoot
                : Path.Combine(environment.ContentRootPath, mediaOptions.Value.LocalRoot));
            if (!OperatingSystem.IsLinux() || !await IsMountedAsync(root, cancellationToken))
                return HealthCheckResult.Unhealthy("Durable media storage is not mounted.");

            Directory.CreateDirectory(root);
            var probe = Path.Combine(root, $".readiness-{Guid.NewGuid():N}");
            try
            {
                await File.WriteAllBytesAsync(probe, [0x4e, 0x56], cancellationToken);
                var bytes = await File.ReadAllBytesAsync(probe, cancellationToken);
                return bytes is [0x4e, 0x56]
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy("Durable media storage failed its bounded write/read probe.");
            }
            finally
            {
                File.Delete(probe);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Durable media readiness check timed out.");
        }
        catch
        {
            return HealthCheckResult.Unhealthy("Durable media storage is unavailable.");
        }
    }

    private static async Task<bool> IsMountedAsync(string expectedPath, CancellationToken cancellationToken)
    {
        var expected = expectedPath.TrimEnd(Path.DirectorySeparatorChar);
        foreach (var line in await File.ReadAllLinesAsync("/proc/self/mountinfo", cancellationToken))
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length > 4 && string.Equals(UnescapeMountPath(fields[4]).TrimEnd('/'), expected,
                    StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string UnescapeMountPath(string value) => value
        .Replace("\\040", " ", StringComparison.Ordinal)
        .Replace("\\011", "\t", StringComparison.Ordinal)
        .Replace("\\012", "\n", StringComparison.Ordinal)
        .Replace("\\134", "\\", StringComparison.Ordinal);
}

internal sealed class PostgreSqlReadinessHealthCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Database;
            return await database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Required data store is unavailable.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Readiness check timed out.");
        }
        catch
        {
            return HealthCheckResult.Unhealthy("Required data store is unavailable.");
        }
    }
}
