using NovelVerse.Application.Features.Health.Responses;

namespace NovelVerse.Application.Features.Health.Interfaces;

public interface IHealthService
{
    Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken);
}
