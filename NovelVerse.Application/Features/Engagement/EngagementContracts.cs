using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Engagement;

public sealed record StartEngagementSessionRequest(
    EngagementTargetType TargetType, Guid TargetId, string ClientSessionKey, string IdempotencyKey);
public sealed record EngagementActivityRequest(
    string IdempotencyKey, int Sequence, string ClientSessionKey,
    EngagementActivityType EvidenceType, int ReportedActiveSeconds, decimal ProgressPercent,
    Guid? ReachedContentId = null, bool FinalContentReached = false,
    decimal? PlaybackSeconds = null, decimal? DurationSeconds = null, bool ProviderEnded = false,
    int? ReachedPosition = null, int? TotalItems = null);
public sealed record EngagementSessionResponse(
    Guid SessionId, EngagementTargetType TargetType, DateTimeOffset StartedAt,
    int HeartbeatIntervalSeconds, int InactivityTimeoutSeconds, bool CountedNewView,
    bool Qualified, bool Completed);
public sealed record EngagementActivityResponse(
    Guid SessionId, int AcceptedActiveSeconds, decimal HighestAcceptedProgress,
    bool Qualified, bool Completed, EngagementSuppressionReason SuppressionReason);
public sealed record EngagementViewer(Guid? UserId, string? AnonymousToken);

public interface IEngagementService
{
    Task<EngagementSessionResponse> StartAsync(EngagementViewer viewer, StartEngagementSessionRequest request, CancellationToken ct);
    Task<EngagementActivityResponse> ActivityAsync(EngagementViewer viewer, Guid sessionId, EngagementActivityRequest request, CancellationToken ct);
    Task EndAsync(EngagementViewer viewer, Guid sessionId, CancellationToken ct);
}
