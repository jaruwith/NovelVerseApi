using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.ReaderState;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class ReaderStateQuery(NovelVerseDbContext db) : IReaderStateQuery
{
    public Task<UserStatus?> UserStatusAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => (UserStatus?)x.Status).SingleOrDefaultAsync(ct);
    public Task<Story?> PublicStoryAsync(Guid storyId, CancellationToken ct) =>
        db.Stories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == storyId &&
            x.Status == StoryStatus.Published && x.DeletedAt == null &&
            x.ModerationVisibility == ModerationVisibility.Visible, ct);
    public Task<Episode?> PublicEpisodeAsync(Guid storyId, Guid episodeId, CancellationToken ct) =>
        db.Episodes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == episodeId && x.StoryId == storyId &&
            x.Status == EpisodeStatus.Published && x.DeletedAt == null &&
            x.ModerationVisibility == ModerationVisibility.Visible &&
            x.Story.Status == StoryStatus.Published && x.Story.DeletedAt == null &&
            x.Story.ModerationVisibility == ModerationVisibility.Visible, ct);
    public Task<StoryBookmark?> BookmarkAsync(Guid userId, Guid storyId, CancellationToken ct) =>
        db.StoryBookmarks.SingleOrDefaultAsync(x => x.UserId == userId && x.StoryId == storyId, ct);
    public Task<ReadingProgress?> ProgressEntityAsync(Guid userId, Guid storyId, CancellationToken ct) =>
        db.ReadingProgress.SingleOrDefaultAsync(x => x.UserId == userId && x.StoryId == storyId, ct);
    public Task<LibraryStoryResponse?> BookmarkResponseAsync(Guid userId, Guid storyId, CancellationToken ct) =>
        ProjectBookmarks(db.StoryBookmarks.AsNoTracking().Where(x => x.UserId == userId && x.StoryId == storyId))
            .SingleOrDefaultAsync(ct);
    public Task<ReadingProgressResponse?> ProgressResponseAsync(Guid userId, Guid storyId, CancellationToken ct) =>
        ProjectProgress(EligibleProgress(db.ReadingProgress.AsNoTracking()
            .Where(x => x.UserId == userId && x.StoryId == storyId)))
            .SingleOrDefaultAsync(ct);
    public async Task<(IReadOnlyCollection<LibraryStoryResponse>, long)> LibraryAsync(
        Guid userId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.StoryBookmarks.AsNoTracking().Where(x => x.UserId == userId &&
            db.Stories.Any(s => s.Id == x.StoryId && s.Status == StoryStatus.Published && s.DeletedAt == null));
        var total = await q.LongCountAsync(ct);
        return (await ProjectBookmarks(q.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id))
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct), total);
    }
    public async Task<(IReadOnlyCollection<ReadingProgressResponse>, long)> ProgressAsync(
        Guid userId, int page, int pageSize, CancellationToken ct)
    {
        var q = EligibleProgress(db.ReadingProgress.AsNoTracking().Where(x => x.UserId == userId));
        var total = await q.LongCountAsync(ct);
        return (await ProjectProgress(q.OrderByDescending(x => x.LastAccessedAt).ThenBy(x => x.Id))
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct), total);
    }
    public void Add(StoryBookmark bookmark) => db.StoryBookmarks.Add(bookmark);
    public void Add(ReadingProgress progress) => db.ReadingProgress.Add(progress);
    public void Remove(StoryBookmark bookmark) => db.StoryBookmarks.Remove(bookmark);

    private IQueryable<ReadingProgress> EligibleProgress(IQueryable<ReadingProgress> query) =>
        query.Where(progress => db.Episodes.Any(episode => episode.Id == progress.EpisodeId &&
            episode.StoryId == progress.StoryId && episode.Status == EpisodeStatus.Published &&
            episode.DeletedAt == null && episode.ModerationVisibility == ModerationVisibility.Visible &&
            episode.Story.Status == StoryStatus.Published && episode.Story.DeletedAt == null &&
            episode.Story.ModerationVisibility == ModerationVisibility.Visible));

    private IQueryable<LibraryStoryResponse> ProjectBookmarks(IQueryable<StoryBookmark> q) =>
        q.Select(bookmark => new LibraryStoryResponse(
            bookmark.StoryId,
            db.Stories.Where(s => s.Id == bookmark.StoryId).Select(s => s.Title).Single(),
            db.Stories.Where(s => s.Id == bookmark.StoryId).Select(s => s.Slug).Single(),
            db.UserProfiles.Where(p => p.UserId == db.Stories.Where(s => s.Id == bookmark.StoryId)
                .Select(s => s.CreatorUserId).Single()).Select(p => p.CreatorSlug!).Single(),
            db.UserProfiles.Where(p => p.UserId == db.Stories.Where(s => s.Id == bookmark.StoryId)
                .Select(s => s.CreatorUserId).Single()).Select(p => p.DisplayName).Single(),
            db.Stories.Where(s => s.Id == bookmark.StoryId).Select(s => s.Synopsis).Single(),
            db.Stories.Where(s => s.Id == bookmark.StoryId).Select(s => s.StoryType).Single(),
            db.MediaAssets.Where(a => a.Id == db.Stories.Where(s => s.Id == bookmark.StoryId)
                    .Select(s => s.CoverMediaAssetId).Single() &&
                a.Purpose == MediaAssetPurpose.StoryCover && a.Status == MediaAssetStatus.Active)
                .Select(a => "/api/v1/media-assets/" + a.Id + "/content").SingleOrDefault(),
            db.StoryCategories.Where(sc => sc.StoryId == bookmark.StoryId && sc.Category.IsActive)
                .OrderBy(sc => sc.Category.SortOrder)
                .Select(sc => new CategoryResponse(sc.Category.Id, sc.Category.Code, sc.Category.Name,
                    sc.Category.Slug, sc.Category.IsActive, sc.Category.SortOrder)).ToArray(),
            bookmark.CreatedAt,
            db.Stories.Any(s => s.Id == bookmark.StoryId &&
                s.ModerationVisibility == ModerationVisibility.Visible),
            db.Stories.Any(s => s.Id == bookmark.StoryId &&
                s.ModerationVisibility == ModerationVisibility.Hidden) ? "CONTENT_UNAVAILABLE" : null));
    private IQueryable<ReadingProgressResponse> ProjectProgress(IQueryable<ReadingProgress> q) =>
        q.Select(progress => new ReadingProgressResponse(
            progress.StoryId,
            db.Stories.Where(s => s.Id == progress.StoryId).Select(s => s.Title).Single(),
            db.Stories.Where(s => s.Id == progress.StoryId).Select(s => s.Slug).Single(),
            db.UserProfiles.Where(p => p.UserId == db.Stories.Where(s => s.Id == progress.StoryId)
                .Select(s => s.CreatorUserId).Single()).Select(p => p.CreatorSlug!).Single(),
            db.Stories.Where(s => s.Id == progress.StoryId).Select(s => s.StoryType).Single(),
            progress.EpisodeId,
            db.Episodes.Where(e => e.Id == progress.EpisodeId).Select(e => e.Title).Single(),
            db.Episodes.Where(e => e.Id == progress.EpisodeId).Select(e => e.Slug).Single(),
            progress.LastAccessedAt));
}
