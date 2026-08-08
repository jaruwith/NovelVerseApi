using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Infrastructure.Notifications;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class SocialEngagementService(
    NovelVerseDbContext db,
    TimeProvider clock,
    NotificationProducerSupport notifications,
    INotificationTelemetry telemetry) : ISocialEngagementService
{
    private static IQueryable<Story> PublicStories(NovelVerseDbContext db) => db.Stories.Where(s => s.Status == StoryStatus.Published && s.Visibility == StoryVisibility.Public && s.DeletedAt == null && s.ModerationVisibility == ModerationVisibility.Visible && s.Episodes.Any(e => e.Status == EpisodeStatus.Published && e.Visibility == EpisodeVisibility.Public && e.DeletedAt == null && e.ModerationVisibility == ModerationVisibility.Visible));
    public async Task<SocialStateResponse> LikeAsync(Guid userId, Guid storyId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync($"social-actor:{userId}", ct);
        await EnsureActiveActorAsync(userId, ct);
        await LockAsync($"like:{userId}:{storyId}", ct);
        _ = await PublicStories(db).SingleOrDefaultAsync(x => x.Id == storyId, ct) ?? throw new NotFoundException("Content was not found.");
        var row = await db.StoryLikes.SingleOrDefaultAsync(x => x.UserId == userId && x.StoryId == storyId, ct);
        if (row is null) { db.StoryLikes.Add(new StoryLike(Guid.NewGuid(), userId, storyId, clock.GetUtcNow())); await db.SaveChangesAsync(ct); }
        await tx.CommitAsync(ct); return new(storyId, true, clock.GetUtcNow());
    }
    public async Task<SocialStateResponse> UnlikeAsync(Guid userId, Guid storyId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync($"social-actor:{userId}", ct);
        await EnsureActiveActorAsync(userId, ct);
        await LockAsync($"like:{userId}:{storyId}", ct);
        var row = await db.StoryLikes.SingleOrDefaultAsync(x => x.UserId == userId && x.StoryId == storyId, ct);
        if (row is not null) { db.StoryLikes.Remove(row); await db.SaveChangesAsync(ct); }
        await tx.CommitAsync(ct); return new(storyId, false, clock.GetUtcNow());
    }
    public async Task<SocialStateResponse> FollowAsync(Guid userId, Guid creatorProfileId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync($"social-actor:{userId}", ct);
        await EnsureActiveActorAsync(userId, ct);
        var recipientCandidate = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.Id == creatorProfileId)
            .Select(profile => (Guid?)profile.UserId)
            .SingleOrDefaultAsync(ct);
        await notifications.LockUsersAsync([userId, recipientCandidate], ct);
        await LockAsync($"social-profile:{creatorProfileId}", ct);
        var profile = await db.UserProfiles.SingleOrDefaultAsync(x => x.Id == creatorProfileId && x.CreatorSlug != null && x.ModerationVisibility == ModerationVisibility.Visible, ct) ?? throw new NotFoundException("Creator was not found.");
        if (profile.UserId == userId) throw new ValidationException("You cannot follow yourself.");
        if (profile.UserId != recipientCandidate)
            throw new ConflictException("The Creator owner changed concurrently.");
        var row = await db.CreatorFollows.SingleOrDefaultAsync(x => x.FollowerUserId == userId && x.CreatorProfileId == creatorProfileId, ct);
        var producerOutcome = "source_replay";
        if (row is null)
        {
            var now = clock.GetUtcNow();
            row = new CreatorFollow(Guid.NewGuid(), userId, creatorProfileId, now);
            db.CreatorFollows.Add(row);
            if (await notifications.IsEligibleRecipientAsync(profile.UserId, ct))
            {
                var actorSnapshot = await notifications.GetActorSnapshotAsync(userId, ct);
                var write = await notifications.AddAsync(
                    new CreatorFollowNotificationEvent(
                        now,
                        userId,
                        actorSnapshot.DisplayName,
                        profile.UserId,
                        row.Id,
                        creatorProfileId),
                    ct);
                producerOutcome = write.Inserted ? "written" : "duplicate_intent";
            }
            else producerOutcome = "recipient_ineligible";
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        telemetry.RecordProducer(NotificationEventType.CreatorFollowCreated, producerOutcome);
        return new(creatorProfileId, true, clock.GetUtcNow());
    }
    public async Task<SocialStateResponse> UnfollowAsync(Guid userId, Guid creatorProfileId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync($"social-actor:{userId}", ct);
        await EnsureActiveActorAsync(userId, ct);
        await LockAsync($"social-profile:{creatorProfileId}", ct);
        var row = await db.CreatorFollows.SingleOrDefaultAsync(x => x.FollowerUserId == userId && x.CreatorProfileId == creatorProfileId, ct);
        if (row is not null) { db.CreatorFollows.Remove(row); await db.SaveChangesAsync(ct); }
        await tx.CommitAsync(ct); return new(creatorProfileId, false, clock.GetUtcNow());
    }
    public async Task<bool> IsLikedAsync(Guid? userId, Guid storyId, CancellationToken ct)
    {
        if (!await PublicStories(db).AnyAsync(x => x.Id == storyId, ct))
            throw new NotFoundException("Content was not found.");
        return userId is not null && await db.StoryLikes.AnyAsync(x => x.UserId == userId && x.StoryId == storyId, ct);
    }
    public Task<bool> IsFollowingAsync(Guid? userId, Guid creatorProfileId, CancellationToken ct) => userId is null ? Task.FromResult(false) : db.CreatorFollows.AnyAsync(x => x.FollowerUserId == userId && x.CreatorProfileId == creatorProfileId, ct);
    public async Task<bool> IsFollowingBySlugAsync(Guid? userId, string slug, CancellationToken ct)
        => await IsFollowingAsync(userId, await ProfileId(slug, ct), ct);
    public async Task<SocialStateResponse> FollowBySlugAsync(Guid userId, string slug, CancellationToken ct) => await FollowAsync(userId, await ProfileId(slug, ct), ct);
    public async Task<SocialStateResponse> UnfollowBySlugAsync(Guid userId, string slug, CancellationToken ct)
    {
        var profileId = await db.UserProfiles
            .Where(x => x.CreatorSlug == slug)
            .Select(x => x.Id)
            .SingleOrDefaultAsync(ct);
        return profileId == Guid.Empty
            ? new(Guid.Empty, false, clock.GetUtcNow())
            : await UnfollowAsync(userId, profileId, ct);
    }
    private Task LockAsync(string key, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    private async Task EnsureActiveActorAsync(Guid userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(
                user => user.Id == userId &&
                        user.DeletedAt == null,
                ct))
            throw new UnauthorizedAccessException("The authenticated account is unavailable.");
    }
    private async Task<Guid> ProfileId(string slug, CancellationToken ct) => await db.UserProfiles.Where(x => x.CreatorSlug == slug && x.ModerationVisibility == ModerationVisibility.Visible).Select(x => x.Id).SingleOrDefaultAsync(ct) is var id && id != Guid.Empty ? id : throw new NotFoundException("Creator was not found.");
}
