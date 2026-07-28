using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class StoryQuery(NovelVerseDbContext db) : IStoryQuery
{
    public async Task<(User? User, UserProfile? Profile)> GetCreatorAsync(Guid id, CancellationToken ct)
    {
        var result = await db.Users
            .Where(user => user.Id == id)
            .Select(user => new
            {
                User = user,
                Profile = db.UserProfiles.SingleOrDefault(profile => profile.UserId == user.Id)
            })
            .SingleOrDefaultAsync(ct);

        return result is null ? (null, null) : (result.User, result.Profile);
    }

    public Task<Story?> FindOwnedAsync(Guid userId, Guid storyId, CancellationToken ct) =>
        db.Stories
            .AsSplitQuery()
            .Include(story => story.StoryCategories)
            .ThenInclude(join => join.Category)
            .Include(story => story.StoryTags)
            .ThenInclude(join => join.Tag)
            .Include(story => story.Episodes)
            .SingleOrDefaultAsync(
                story => story.Id == storyId &&
                         story.CreatorUserId == userId &&
                         story.DeletedAt == null,
                ct);

    public Task<bool> SlugExistsAsync(string slug, Guid? exceptStoryId, CancellationToken ct) =>
        db.Stories.AsNoTracking().AnyAsync(
            story => story.Slug == slug &&
                     story.DeletedAt == null &&
                     (!exceptStoryId.HasValue || story.Id != exceptStoryId),
            ct);

    public async Task<IReadOnlyCollection<Category>> GetCategoriesAsync(
        IEnumerable<Guid> ids,
        CancellationToken ct)
    {
        var categoryIds = ids.ToArray();
        return await db.Categories.Where(category => categoryIds.Contains(category.Id)).ToArrayAsync(ct);
    }

    public async Task<IReadOnlyCollection<Category>> GetActiveCategoriesAsync(CancellationToken ct) =>
        await db.Categories
            .AsNoTracking()
            .Where(category => category.IsActive)
            .OrderBy(category => category.SortOrder)
            .ToArrayAsync(ct);

    public Task<Tag?> FindTagAsync(string normalizedName, CancellationToken ct) =>
        db.Tags.SingleOrDefaultAsync(tag => tag.NormalizedName == normalizedName, ct);

    public void Add(Story story) => db.Stories.Add(story);
    public void Add(Tag tag) => db.Tags.Add(tag);
    public void Add(StoryCategory join) => db.StoryCategories.Add(join);
    public void Add(StoryTag join) => db.StoryTags.Add(join);
    public void RemoveCategories(IEnumerable<StoryCategory> joins) => db.StoryCategories.RemoveRange(joins);
    public void RemoveTags(IEnumerable<StoryTag> joins) => db.StoryTags.RemoveRange(joins);

    public async Task<(IReadOnlyCollection<StorySummaryResponse> Items, long Total)> CreatorListAsync(
        Guid userId,
        StoryStatus? status,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var query = db.Stories.AsNoTracking()
            .Where(story => story.CreatorUserId == userId && story.DeletedAt == null);
        if (status.HasValue)
        {
            query = query.Where(story => story.Status == status);
        }

        var total = await query.LongCountAsync(ct);
        var items = await query
            .OrderByDescending(story => story.UpdatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(story => new StorySummaryResponse(
                story.Id, story.Title, story.Slug, story.Synopsis, story.LanguageCode,
                story.Status, story.Visibility, story.ContentRating, story.CoverMediaAssetId,
                story.PublishedAt, story.ArchivedAt, story.CreatedAt, story.UpdatedAt,
                story.StoryType, story.ReadingMode))
            .ToArrayAsync(ct);

        return (items, total);
    }

    public async Task<(IReadOnlyCollection<PublicStoryResponse> Items, long Total)> PublicListAsync(
        string? q,
        string? categorySlug,
        string? tag,
        string? creatorSlug,
        string? languageCode,
        ContentRating? rating,
        StoryType? storyType,
        string sort,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var query = PublicStories(q, categorySlug, tag, creatorSlug, languageCode, rating, storyType);
        var total = await query.LongCountAsync(ct);
        if (sort == "RELEVANCE")
        {
            var exact = q!;
            var prefix = EscapeLike(q!) + "%";
            var contains = "%" + EscapeLike(q!) + "%";
            query = query.OrderByDescending(story =>
                    story.Title.ToLower() == exact ? 7 :
                    EF.Functions.ILike(story.Title, prefix, "\\") ? 6 :
                    EF.Functions.ILike(story.Title, contains, "\\") ? 5 :
                    db.UserProfiles.Any(profile => profile.UserId == story.CreatorUserId &&
                        (EF.Functions.ILike(profile.DisplayName, contains, "\\") ||
                         EF.Functions.ILike(profile.CreatorSlug!, contains, "\\"))) ? 4 :
                    story.StoryTags.Any(join =>
                        EF.Functions.ILike(join.Tag.NormalizedName, contains, "\\")) ? 3 :
                    story.StoryCategories.Any(join => join.Category.IsActive &&
                        (EF.Functions.ILike(join.Category.Name, contains, "\\") ||
                         EF.Functions.ILike(join.Category.Slug, contains, "\\"))) ? 2 :
                    story.Synopsis != null && EF.Functions.ILike(story.Synopsis, contains, "\\") ? 1 : 0)
                .ThenByDescending(story => story.UpdatedAt)
                .ThenByDescending(story => story.Id);
        }
        else if (sort == "UPDATED")
        {
            query = query.OrderByDescending(story => story.UpdatedAt)
                .ThenByDescending(story => story.PublishedAt)
                .ThenBy(story => story.Id);
        }
        else
        {
            query = query.OrderByDescending(story => story.PublishedAt)
                .ThenByDescending(story => story.UpdatedAt)
                .ThenBy(story => story.Id);
        }

        var items = await ProjectPublic(query.Skip((page - 1) * pageSize).Take(pageSize))
            .AsSplitQuery()
            .ToArrayAsync(ct);
        return (items, total);
    }

    public Task<PublicStoryResponse?> PublicDetailAsync(
        string creatorSlug,
        string storySlug,
        CancellationToken ct) =>
        ProjectPublic(db.Stories.AsNoTracking().Where(story =>
                story.Slug == storySlug &&
                story.Status == StoryStatus.Published &&
                story.DeletedAt == null &&
                story.ModerationVisibility == ModerationVisibility.Visible &&
                db.UserProfiles.Any(profile =>
                    profile.UserId == story.CreatorUserId && profile.CreatorSlug == creatorSlug)))
            .AsSplitQuery()
            .SingleOrDefaultAsync(ct);

    private IQueryable<Story> PublicStories(
        string? q,
        string? categorySlug,
        string? tag,
        string? creatorSlug,
        string? languageCode,
        ContentRating? rating,
        StoryType? storyType)
    {
        var query = db.Stories.AsNoTracking().Where(story =>
            story.Status == StoryStatus.Published &&
            story.Visibility == StoryVisibility.Public &&
            story.DeletedAt == null &&
            story.ModerationVisibility == ModerationVisibility.Visible &&
            story.Episodes.Any(episode =>
                episode.Status == EpisodeStatus.Published &&
                episode.Visibility == EpisodeVisibility.Public &&
                episode.DeletedAt == null &&
                episode.ModerationVisibility == ModerationVisibility.Visible));
        if (categorySlug is not null)
        {
            query = query.Where(story =>
                story.StoryCategories.Any(join => join.Category.IsActive &&
                    join.Category.Slug == categorySlug));
        }
        if (tag is not null)
        {
            query = query.Where(story => story.StoryTags.Any(join => join.Tag.NormalizedName == tag));
        }
        if (creatorSlug is not null)
        {
            query = query.Where(story => db.UserProfiles.Any(profile =>
                profile.UserId == story.CreatorUserId && profile.CreatorSlug == creatorSlug));
        }
        if (languageCode is not null)
        {
            query = query.Where(story => story.LanguageCode == languageCode);
        }
        if (rating.HasValue)
        {
            query = query.Where(story => story.ContentRating == rating);
        }
        if (storyType.HasValue)
        {
            query = query.Where(story => story.StoryType == storyType);
        }
        if (q is not null)
        {
            var contains = "%" + EscapeLike(q) + "%";
            query = query.Where(story =>
                EF.Functions.ILike(story.Title, contains, "\\") ||
                (story.Synopsis != null && EF.Functions.ILike(story.Synopsis, contains, "\\")) ||
                db.UserProfiles.Any(profile => profile.UserId == story.CreatorUserId &&
                    (EF.Functions.ILike(profile.DisplayName, contains, "\\") ||
                     EF.Functions.ILike(profile.CreatorSlug!, contains, "\\"))) ||
                story.StoryTags.Any(join =>
                    EF.Functions.ILike(join.Tag.NormalizedName, contains, "\\")) ||
                story.StoryCategories.Any(join => join.Category.IsActive &&
                    (EF.Functions.ILike(join.Category.Name, contains, "\\") ||
                     EF.Functions.ILike(join.Category.Slug, contains, "\\"))));
        }
        return query;
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private IQueryable<PublicStoryResponse> ProjectPublic(IQueryable<Story> query) =>
        query.Select(story => new PublicStoryResponse(
            story.Id,
            db.UserProfiles
                .Where(profile => profile.UserId == story.CreatorUserId)
                .Select(profile => profile.CreatorSlug!)
                .Single(),
            db.UserProfiles
                .Where(profile => profile.UserId == story.CreatorUserId)
                .Select(profile => profile.DisplayName)
                .Single(),
            story.Title,
            story.Slug,
            story.Synopsis,
            story.LanguageCode,
            story.Visibility,
            story.ContentRating,
            story.CoverMediaAssetId,
            db.MediaAssets
                .Where(asset => asset.Id == story.CoverMediaAssetId &&
                                asset.Purpose == MediaAssetPurpose.StoryCover &&
                                asset.Status == MediaAssetStatus.Active)
                .Select(asset => "/api/v1/media-assets/" + asset.Id + "/content")
                .SingleOrDefault(),
            story.PublishedAt!.Value,
            story.UpdatedAt,
            story.Episodes.Count(episode =>
                episode.Status == EpisodeStatus.Published &&
                episode.Visibility == EpisodeVisibility.Public &&
                episode.DeletedAt == null &&
                episode.ModerationVisibility == ModerationVisibility.Visible),
            story.Episodes.Where(episode =>
                    episode.Status == EpisodeStatus.Published &&
                    episode.Visibility == EpisodeVisibility.Public &&
                    episode.DeletedAt == null &&
                    episode.ModerationVisibility == ModerationVisibility.Visible)
                .OrderByDescending(episode => episode.PublishedAt)
                .ThenByDescending(episode => episode.Id)
                .Select(episode => (Guid?)episode.Id).FirstOrDefault(),
            story.Episodes.Where(episode =>
                    episode.Status == EpisodeStatus.Published &&
                    episode.Visibility == EpisodeVisibility.Public &&
                    episode.DeletedAt == null &&
                    episode.ModerationVisibility == ModerationVisibility.Visible)
                .OrderByDescending(episode => episode.PublishedAt)
                .ThenByDescending(episode => episode.Id)
                .Select(episode => episode.Slug).FirstOrDefault(),
            story.Episodes.Where(episode =>
                    episode.Status == EpisodeStatus.Published &&
                    episode.Visibility == EpisodeVisibility.Public &&
                    episode.DeletedAt == null &&
                    episode.ModerationVisibility == ModerationVisibility.Visible)
                .OrderByDescending(episode => episode.PublishedAt)
                .ThenByDescending(episode => episode.Id)
                .Select(episode => episode.Title).FirstOrDefault(),
            story.Episodes.Where(episode =>
                    episode.Status == EpisodeStatus.Published &&
                    episode.Visibility == EpisodeVisibility.Public &&
                    episode.DeletedAt == null &&
                    episode.ModerationVisibility == ModerationVisibility.Visible)
                .OrderByDescending(episode => episode.PublishedAt)
                .ThenByDescending(episode => episode.Id)
                .Select(episode => episode.PublishedAt).FirstOrDefault(),
            story.StoryCategories
                .Where(join => join.Category.IsActive)
                .OrderBy(join => join.Category.SortOrder)
                .Select(join => new CategoryResponse(
                    join.Category.Id, join.Category.Code, join.Category.Name,
                    join.Category.Slug, join.Category.IsActive, join.Category.SortOrder))
                .ToArray(),
            story.StoryTags
                .OrderBy(join => join.Tag.Name)
                .Select(join => new TagResponse(join.Tag.Id, join.Tag.Name, join.Tag.Slug))
                .ToArray(),
            story.StoryType,
            story.ReadingMode));
}
