using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Engagement;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class EngagementMaintenanceService(NovelVerseDbContext db) : IEngagementMaintenanceService
{
    public async Task<EngagementCleanupResult> CleanupAsync(DateTimeOffset now, int batchSize = 500, CancellationToken ct = default)
    {
        ValidateBatch(batchSize);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var factIds = await db.EngagementActivityFacts.Where(x => x.CreatedAt < now.AddDays(-30))
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(batchSize).ToListAsync(ct);
        var facts = await db.EngagementActivityFacts.Where(x => factIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var sessionIds = await db.EngagementSessions.Where(x => x.CreatedAt < now.AddDays(-90))
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(batchSize).ToListAsync(ct);
        await db.EngagementActivityFacts.Where(x => sessionIds.Contains(x.SessionId)).ExecuteDeleteAsync(ct);
        var sessions = await db.EngagementSessions.Where(x => sessionIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var viewerIds = await db.EngagementDailyViewers.Where(x => x.CreatedAt < now.AddDays(-90))
            .OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(batchSize).ToListAsync(ct);
        var viewers = await db.EngagementDailyViewers.Where(x => viewerIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var cutoff = DateOnly.FromDateTime(now.UtcDateTime.AddMonths(-25));
        var storyKeys = await db.StoryEngagementDaily.Where(x => x.Date < cutoff).OrderBy(x => x.Date)
            .Select(x => new { x.Date, x.StoryId }).Take(batchSize).ToListAsync(ct);
        var story = 0;
        foreach (var key in storyKeys) story += await db.StoryEngagementDaily.Where(x => x.Date == key.Date && x.StoryId == key.StoryId).ExecuteDeleteAsync(ct);
        var episodeKeys = await db.EpisodeEngagementDaily.Where(x => x.Date < cutoff).OrderBy(x => x.Date)
            .Select(x => new { x.Date, x.EpisodeId }).Take(batchSize).ToListAsync(ct);
        var episode = 0;
        foreach (var key in episodeKeys) episode += await db.EpisodeEngagementDaily.Where(x => x.Date == key.Date && x.EpisodeId == key.EpisodeId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        return new(facts, sessions, viewers, story, episode);
    }

    public async Task<EngagementPrivacyResult> EraseAuthenticatedViewerAsync(Guid userId, int batchSize = 500, CancellationToken ct = default)
    {
        ValidateBatch(batchSize);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sessionIds = await db.EngagementSessions.Where(x => x.UserId == userId).OrderBy(x => x.CreatedAt)
            .Select(x => x.Id).Take(batchSize).ToListAsync(ct);
        var facts = await db.EngagementActivityFacts.Where(x => sessionIds.Contains(x.SessionId)).ExecuteDeleteAsync(ct);
        var sessions = await db.EngagementSessions.Where(x => sessionIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var viewerIds = await db.EngagementDailyViewers.Where(x => x.UserId == userId).OrderBy(x => x.CreatedAt)
            .Select(x => x.Id).Take(batchSize).ToListAsync(ct);
        var viewers = await db.EngagementDailyViewers.Where(x => viewerIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        return new(facts, sessions, viewers);
    }

    private static void ValidateBatch(int size)
    {
        if (size is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(size));
    }
}
