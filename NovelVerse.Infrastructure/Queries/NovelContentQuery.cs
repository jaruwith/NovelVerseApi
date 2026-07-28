using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.NovelContent.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class NovelContentQuery(NovelVerseDbContext db) : INovelContentQuery
{
    public async Task<(User? User, UserProfile? Profile)> GetCreatorAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
        var profile = user is null ? null :
            await db.UserProfiles.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        return (user, profile);
    }

    public Task<Episode?> FindOwnedAsync(Guid userId, Guid storyId, Guid episodeId,
        CancellationToken ct) =>
        db.Episodes.Include(x => x.Story).Include(x => x.ContentBlocks)
            .SingleOrDefaultAsync(x => x.Id == episodeId && x.StoryId == storyId &&
                x.DeletedAt == null && x.Story.CreatorUserId == userId &&
                x.Story.DeletedAt == null, ct);

    public Task<Episode?> FindPublicAsync(string creatorSlug, string storySlug,
        string episodeSlug, CancellationToken ct) =>
        db.Episodes.AsNoTracking().Include(x => x.Story).Include(x => x.ContentBlocks)
            .SingleOrDefaultAsync(x => x.Slug == episodeSlug &&
                x.Status == EpisodeStatus.Published && x.DeletedAt == null &&
                x.ModerationVisibility == ModerationVisibility.Visible &&
                x.Story.Slug == storySlug && x.Story.Status == StoryStatus.Published &&
                x.Story.DeletedAt == null &&
                x.Story.ModerationVisibility == ModerationVisibility.Visible && db.UserProfiles.Any(p =>
                    p.UserId == x.Story.CreatorUserId && p.CreatorSlug == creatorSlug), ct);

    public void RemoveRange(IEnumerable<EpisodeContentBlock> blocks) =>
        db.EpisodeContentBlocks.RemoveRange(blocks);

    public void AddRange(IEnumerable<EpisodeContentBlock> blocks) =>
        db.EpisodeContentBlocks.AddRange(blocks);
}
