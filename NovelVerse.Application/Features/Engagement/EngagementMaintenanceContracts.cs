namespace NovelVerse.Application.Features.Engagement;

public sealed record EngagementCleanupResult(int ActivityFacts, int Sessions, int DailyViewers, int StoryRollups, int EpisodeRollups);
public sealed record EngagementPrivacyResult(int ActivityFacts, int Sessions, int DailyViewers);

public interface IEngagementMaintenanceService
{
    Task<EngagementCleanupResult> CleanupAsync(DateTimeOffset now, int batchSize = 500, CancellationToken ct = default);
    Task<EngagementPrivacyResult> EraseAuthenticatedViewerAsync(Guid userId, int batchSize = 500, CancellationToken ct = default);
}
