using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Episode.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class EpisodeQuery(NovelVerseDbContext db) : IEpisodeQuery
{
    public async Task<(User? User, UserProfile? Profile)> GetCreatorAsync(Guid id, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == id, ct);
        var profile = user is null ? null : await db.UserProfiles.SingleOrDefaultAsync(x => x.UserId == id, ct);
        return (user, profile);
    }
    public Task<Story?> FindOwnedStoryAsync(Guid userId, Guid storyId, CancellationToken ct) =>
        db.Stories.Include(x => x.Episodes).SingleOrDefaultAsync(x =>
            x.Id == storyId && x.CreatorUserId == userId && x.DeletedAt == null, ct);
    public Task<Episode?> FindOwnedAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct) =>
        db.Episodes.Include(x => x.Story).Include(x => x.ContentBlocks).Include(x => x.ComicPages)
            .Include(x => x.VideoContent)
            .SingleOrDefaultAsync(x => x.Id == episodeId && x.StoryId == storyId &&
            x.DeletedAt == null && x.Story.CreatorUserId == userId && x.Story.DeletedAt == null, ct);
    public Task<bool> SlugExistsAsync(Guid storyId, string slug, Guid? exceptId, CancellationToken ct) =>
        db.Episodes.AsNoTracking().AnyAsync(x => x.StoryId == storyId && x.Slug == slug &&
            x.DeletedAt == null && (!exceptId.HasValue || x.Id != exceptId), ct);
    public Task<bool> NumberExistsAsync(Guid storyId, int number, Guid? exceptId, CancellationToken ct) =>
        db.Episodes.AsNoTracking().AnyAsync(x => x.StoryId == storyId && x.EpisodeNumber == number &&
            x.DeletedAt == null && (!exceptId.HasValue || x.Id != exceptId), ct);
    public async Task<int> NextSortOrderAsync(Guid storyId, CancellationToken ct) =>
        (await db.Episodes.Where(x => x.StoryId == storyId && x.DeletedAt == null)
            .MaxAsync(x => (int?)x.SortOrder, ct) ?? 0) + 1;
    public void Add(Episode episode) => db.Episodes.Add(episode);
    public async Task<(IReadOnlyCollection<Episode> Items, long Total)> CreatorListAsync(Guid storyId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Episodes.AsNoTracking().Where(x => x.StoryId == storyId && x.DeletedAt == null);
        var total = await q.LongCountAsync(ct);
        return (await q.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct), total);
    }
    public async Task<IReadOnlyCollection<Episode>> AllActiveAsync(Guid storyId, CancellationToken ct) =>
        await db.Episodes.Where(x => x.StoryId == storyId && x.DeletedAt == null).ToArrayAsync(ct);
    public async Task<(IReadOnlyCollection<Episode> Items, long Total)> PublicListAsync(string creatorSlug, string storySlug, int page, int pageSize, CancellationToken ct)
    {
        var q = PublicBase(creatorSlug, storySlug).Where(x => x.Visibility == EpisodeVisibility.Public);
        var total = await q.LongCountAsync(ct);
        return (await q.OrderBy(x => x.SortOrder).ThenBy(x => x.EpisodeNumber).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct), total);
    }
    public Task<bool> PublishedStoryExistsAsync(string creatorSlug, string storySlug, CancellationToken ct) =>
        db.Stories.AsNoTracking().AnyAsync(x => x.Slug == storySlug && x.Status == StoryStatus.Published &&
            x.DeletedAt == null && x.ModerationVisibility == ModerationVisibility.Visible &&
            db.UserProfiles.Any(p => p.UserId == x.CreatorUserId && p.CreatorSlug == creatorSlug), ct);
    public Task<Episode?> PublicDetailAsync(string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct) =>
        PublicBase(creatorSlug, storySlug).SingleOrDefaultAsync(x => x.Slug == episodeSlug, ct);
    private IQueryable<Episode> PublicBase(string creatorSlug, string storySlug) =>
        db.Episodes.AsNoTracking().Where(x => x.Status == EpisodeStatus.Published && x.DeletedAt == null &&
            x.ModerationVisibility == ModerationVisibility.Visible &&
            x.Story.Status == StoryStatus.Published && x.Story.DeletedAt == null &&
            x.Story.ModerationVisibility == ModerationVisibility.Visible && x.Story.Slug == storySlug &&
            db.UserProfiles.Any(p => p.UserId == x.Story.CreatorUserId && p.CreatorSlug == creatorSlug));
}
