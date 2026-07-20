using System.Reflection;
using NovelVerse.Application.Features.Health.Interfaces;
using NovelVerse.Application.Features.Health.Responses;

namespace NovelVerse.Application.Features.Health.Services;

public sealed class HealthService : IHealthService
{
    public Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        var response = new HealthResponse("Healthy", "NovelVerse.Api", version, DateTimeOffset.UtcNow);

        return Task.FromResult(response);
    }
}
