using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Social;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class SocialPrivacyService(NovelVerseDbContext db) : ISocialPrivacyService
{
    public async Task<SocialPrivacyResult> UnlinkUserAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is not null)
            return await UnlinkWithinTransactionAsync(userId, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await UnlinkWithinTransactionAsync(userId, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<SocialPrivacyResult> UnlinkWithinTransactionAsync(
        Guid userId,
        CancellationToken ct)
    {
        await LockAsync($"social-actor:{userId}", ct);

        var ownedProfileIds = await db.UserProfiles
            .Where(profile => profile.UserId == userId)
            .OrderBy(profile => profile.Id)
            .Select(profile => profile.Id)
            .ToArrayAsync(ct);

        foreach (var profileId in ownedProfileIds)
            await LockAsync($"social-profile:{profileId}", ct);

        var incomingFollows = ownedProfileIds.Length == 0
            ? 0
            : await db.CreatorFollows
                .Where(follow => ownedProfileIds.Contains(follow.CreatorProfileId))
                .ExecuteDeleteAsync(ct);
        var outgoingFollows = await db.CreatorFollows
            .Where(follow => follow.FollowerUserId == userId)
            .ExecuteDeleteAsync(ct);
        var storyLikes = await db.StoryLikes
            .Where(like => like.UserId == userId)
            .ExecuteDeleteAsync(ct);

        return new SocialPrivacyResult(storyLikes, outgoingFollows, incomingFollows);
    }

    private Task LockAsync(string key, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
            ct);
}
