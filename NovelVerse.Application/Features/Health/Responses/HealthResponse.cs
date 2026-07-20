namespace NovelVerse.Application.Features.Health.Responses;

public sealed record HealthResponse(
    string Status,
    string Service,
    string Version,
    DateTimeOffset UtcTimestamp);
