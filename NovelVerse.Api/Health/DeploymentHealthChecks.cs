using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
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
