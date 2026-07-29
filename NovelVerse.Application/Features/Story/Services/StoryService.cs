using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Story.Interfaces;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using StoryEntity = NovelVerse.Domain.Entities.Story;
using System.Text.RegularExpressions;

namespace NovelVerse.Application.Features.Story.Services;

public sealed class StoryService(IStoryQuery query, IStoryUnitOfWork unitOfWork) : IStoryService
{
    public Task<StoryResponse> CreateAsync(Guid userId, CreateStoryRequest request, CancellationToken ct)
    {
        Validate(
            request.Title, request.Slug, request.Synopsis, request.LanguageCode,
            request.CategoryIds, request.Tags);

        return unitOfWork.ExecuteAsync(async token =>
        {
            await RequireCreator(userId, token);
            var slug = string.IsNullOrWhiteSpace(request.Slug)
                ? SlugGenerator.Generate(request.Title)
                : request.Slug.Trim();
            if (string.IsNullOrWhiteSpace(slug))
            {
                throw Field(nameof(request.Slug), "Slug cannot be empty after normalization.");
            }

            if (request.Slug is null)
            {
                slug = await UniqueGeneratedSlug(slug, token);
            }
            else if (await query.SlugExistsAsync(slug, null, token))
            {
                throw new ConflictException("The supplied story slug is already in use.");
            }

            var now = DateTimeOffset.UtcNow;
            var story = new StoryEntity(
                Guid.NewGuid(), userId, request.Title.Trim(), slug, TrimOrNull(request.Synopsis),
                request.LanguageCode, request.Visibility, request.ContentRating,
                request.CoverMediaAssetId, now, request.StoryType, request.ReadingMode);
            query.Add(story);
            await ReplaceTaxonomy(story, request.CategoryIds ?? [], request.Tags ?? [], now, token);
            return Map(story);
        }, ct);
    }

    public async Task<PagedResponse<StorySummaryResponse>> GetCreatorListAsync(
        Guid userId,
        CreatorStoryListRequest request,
        CancellationToken ct)
    {
        await RequireActive(userId, ct);
        new PaginationRequest(request.Page, request.PageSize).Validate();
        var (items, total) = await query.CreatorListAsync(
            userId, request.Status, request.Page, request.PageSize, ct);
        return PagedResponse<StorySummaryResponse>.Create(
            items, request.Page, request.PageSize, total);
    }

    public async Task<StoryResponse> GetCreatorAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await RequireActive(userId, ct);
        return Map(await Owned(userId, id, ct));
    }

    public Task<StoryResponse> UpdateAsync(
        Guid userId,
        Guid id,
        UpdateStoryRequest request,
        CancellationToken ct)
    {
        Validate(
            request.Title, request.Slug, request.Synopsis, request.LanguageCode,
            request.CategoryIds, request.Tags);

        return unitOfWork.ExecuteAsync(async token =>
        {
            await RequireActive(userId, token);
            var story = await Owned(userId, id, token);
            var slug = request.Slug?.Trim() ?? story.Slug;
            if (story.Status != StoryStatus.Draft && slug != story.Slug)
            {
                throw new ConflictException("Slug may be changed only while the story is DRAFT.");
            }
            if (slug != story.Slug && await query.SlugExistsAsync(slug, story.Id, token))
            {
                throw new ConflictException("The supplied story slug is already in use.");
            }

            var now = DateTimeOffset.UtcNow;
            story.Update(
                request.Title.Trim(), slug, TrimOrNull(request.Synopsis), request.LanguageCode,
                request.Visibility, request.ContentRating, request.CoverMediaAssetId, now,
                request.StoryType, request.ReadingMode);
            await ReplaceTaxonomy(
                story, request.CategoryIds ?? [], request.Tags ?? [], now, token);
            if (story.Status == StoryStatus.Published &&
                !story.StoryCategories.Any(join => join.Category.IsActive))
            {
                throw Field("categoryIds", "A published story must retain at least one active category.");
            }
            return Map(story);
        }, ct);
    }

    public Task<StoryResponse> PublishAsync(Guid userId, Guid id, CancellationToken ct) =>
        Transition(userId, id, StoryStatus.Draft, (story, _) =>
        {
            if (string.IsNullOrWhiteSpace(story.Synopsis))
            {
                throw Field("synopsis", "Synopsis is required for publishing.");
            }
            if (!story.StoryCategories.Any(join => join.Category.IsActive))
            {
                throw Field("categoryIds", "At least one active category is required for publishing.");
            }
            story.Publish(DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        }, ct);

    public Task<StoryResponse> ArchiveAsync(Guid userId, Guid id, CancellationToken ct) =>
        Transition(userId, id, StoryStatus.Published, (story, _) =>
        {
            story.Archive(DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        }, ct);

    public Task<StoryResponse> RestoreAsync(Guid userId, Guid id, CancellationToken ct) =>
        Transition(userId, id, StoryStatus.Archived, (story, _) =>
        {
            story.Restore(DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        }, ct);

    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken ct) =>
        _ = await unitOfWork.ExecuteAsync(async token =>
        {
            await RequireActive(userId, token);
            var story = await Owned(userId, id, token);
            story.Delete(DateTimeOffset.UtcNow);
            return true;
        }, ct);

    public async Task<PagedResponse<PublicStoryResponse>> GetPublicListAsync(
        PublicStoryListRequest request,
        CancellationToken ct)
    {
        new PaginationRequest(request.Page, request.PageSize).Validate();
        if (request.LanguageCode is not null &&
            !StoryRules.SupportedLanguages.Contains(request.LanguageCode))
        {
            throw Field(nameof(request.LanguageCode), "LanguageCode must be one of: th, en.");
        }
        var q = NormalizeSearch(request.Q);
        var normalizedSort = request.Sort.Trim().ToUpperInvariant();
        if (normalizedSort.Length == 0) normalizedSort = q is null ? "LATEST" : "RELEVANCE";
        if (normalizedSort is not ("LATEST" or "UPDATED" or "RELEVANCE"))
        {
            throw Field(nameof(request.Sort), "Sort must be LATEST, UPDATED, or RELEVANCE.");
        }
        if (normalizedSort == "RELEVANCE" && q is null)
            throw Field(nameof(request.Sort), "RELEVANCE requires a non-empty q.");
        if (q?.Length > 100) throw Field(nameof(request.Q), "Q must not exceed 100 characters.");

        var (items, total) = await query.PublicListAsync(
            q, TrimOrNull(request.CategorySlug), TrimOrNull(request.Tag)?.ToLowerInvariant(),
            TrimOrNull(request.CreatorSlug), request.LanguageCode?.Trim().ToLowerInvariant(),
            request.ContentRating, request.StoryType, normalizedSort, request.Page, request.PageSize, ct);
        return PagedResponse<PublicStoryResponse>.Create(
            items, request.Page, request.PageSize, total);
    }

    private static string? NormalizeSearch(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return Regex.Replace(value.Trim(), @"\s+", " ").ToLowerInvariant();
    }

    public async Task<PublicStoryResponse> GetPublicAsync(
        string creatorSlug,
        string storySlug,
        CancellationToken ct) =>
        await query.PublicDetailAsync(creatorSlug, storySlug, ct) ??
        throw new NotFoundException("Story was not found.");

    public async Task<IReadOnlyCollection<CategoryResponse>> GetCategoriesAsync(CancellationToken ct) =>
        (await query.GetActiveCategoriesAsync(ct)).Select(MapCategory).ToArray();

    private async Task<StoryResponse> Transition(
        Guid userId,
        Guid id,
        StoryStatus expected,
        Func<StoryEntity, CancellationToken, Task> action,
        CancellationToken ct) =>
        await unitOfWork.ExecuteAsync(async token =>
        {
            await RequireActive(userId, token);
            var story = await Owned(userId, id, token);
            if (story.Status != expected)
            {
                throw new ConflictException(
                    $"This operation requires story status {expected.ToString().ToUpperInvariant()}.");
            }
            await action(story, token);
            return Map(story);
        }, ct);

    private async Task RequireActive(Guid id, CancellationToken ct)
    {
        var (user, _) = await query.GetCreatorAsync(id, ct);
        if (user is null || user.Status != UserStatus.Active)
        {
            throw new ForbiddenException("An ACTIVE user account is required.");
        }
    }

    private async Task RequireCreator(Guid id, CancellationToken ct)
    {
        var (user, profile) = await query.GetCreatorAsync(id, ct);
        if (user is null || user.Status != UserStatus.Active)
        {
            throw new ForbiddenException("An ACTIVE user account is required.");
        }

        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(profile?.DisplayName))
        {
            errors["displayName"] = ["Creator display name is required."];
        }
        if (string.IsNullOrWhiteSpace(profile?.CreatorSlug))
        {
            errors["creatorSlug"] = ["Creator slug is required. Complete creator profile setup first."];
        }
        if (errors.Count > 0)
        {
            throw new ValidationException("Creator profile setup is incomplete.", errors);
        }
    }

    private async Task<StoryEntity> Owned(Guid userId, Guid id, CancellationToken ct) =>
        await query.FindOwnedAsync(userId, id, ct) ??
        throw new NotFoundException("Story was not found.");

    private async Task<string> UniqueGeneratedSlug(string root, CancellationToken ct)
    {
        var slug = root;
        var suffix = 2;
        while (await query.SlugExistsAsync(slug, null, ct))
        {
            slug = $"{root}-{suffix++}";
        }
        return slug;
    }

    private async Task ReplaceTaxonomy(
        StoryEntity story,
        IReadOnlyCollection<Guid> categoryIds,
        IReadOnlyCollection<string> tagNames,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var categories = await query.GetCategoriesAsync(categoryIds, ct);
        if (categories.Count != categoryIds.Count)
        {
            throw Field("categoryIds", "One or more categories do not exist.");
        }

        var desiredCategoryIds = categoryIds.ToHashSet();
        var removedCategories = story.StoryCategories
            .Where(join => !desiredCategoryIds.Contains(join.CategoryId))
            .ToArray();
        query.RemoveCategories(removedCategories);
        foreach (var join in removedCategories)
        {
            story.StoryCategories.Remove(join);
        }
        foreach (var category in categories)
        {
            if (story.StoryCategories.Any(join => join.CategoryId == category.Id))
            {
                continue;
            }

            var join = new StoryCategory(story.Id, category.Id);
            query.Add(join);
        }

        var desiredTags = tagNames
            .Select(rawName => new
            {
                Name = rawName.Trim(),
                NormalizedName = rawName.Trim().ToLowerInvariant()
            })
            .ToArray();
        var desiredNormalizedNames = desiredTags
            .Select(tag => tag.NormalizedName)
            .ToHashSet(StringComparer.Ordinal);
        var removedTags = story.StoryTags
            .Where(join => !desiredNormalizedNames.Contains(join.Tag.NormalizedName))
            .ToArray();
        query.RemoveTags(removedTags);
        foreach (var join in removedTags)
        {
            story.StoryTags.Remove(join);
        }

        foreach (var desiredTag in desiredTags)
        {
            if (story.StoryTags.Any(join =>
                    join.Tag.NormalizedName == desiredTag.NormalizedName))
            {
                continue;
            }

            var tag = await query.FindTagAsync(desiredTag.NormalizedName, ct);
            if (tag is null)
            {
                var slug = SlugGenerator.Generate(desiredTag.Name);
                if (string.IsNullOrEmpty(slug))
                {
                    throw Field("tags", "A tag must contain URL-safe letters or numbers.");
                }
                tag = new Tag(
                    Guid.NewGuid(), desiredTag.Name, desiredTag.NormalizedName, slug, now);
                query.Add(tag);
            }
            var join = new StoryTag(story.Id, tag.Id);
            query.Add(join);
        }
    }

    private static void Validate(
        string title,
        string? slug,
        string? synopsis,
        string language,
        IReadOnlyCollection<Guid>? categoryIds,
        IReadOnlyCollection<string>? tags)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > StoryRules.MaxTitleLength)
        {
            errors["title"] = ["Title is required and must not exceed 200 characters."];
        }
        if (synopsis?.Length > StoryRules.MaxSynopsisLength)
        {
            errors["synopsis"] = ["Synopsis must not exceed 5000 characters."];
        }
        if (!StoryRules.SupportedLanguages.Contains(language))
        {
            errors["languageCode"] = ["LanguageCode must be one of: th, en."];
        }
        if (slug is not null && !SlugGenerator.IsValid(slug))
        {
            errors["slug"] = ["Slug must be lowercase URL-safe kebab-case."];
        }

        categoryIds ??= [];
        tags ??= [];
        if (categoryIds.Count > StoryRules.MaxCategories)
        {
            errors["categoryIds"] = ["A story may have at most 3 categories."];
        }
        else if (categoryIds.Distinct().Count() != categoryIds.Count)
        {
            errors["categoryIds"] = ["Duplicate category IDs are not allowed."];
        }
        if (tags.Count > StoryRules.MaxTags)
        {
            errors["tags"] = ["A story may have at most 10 tags."];
        }
        else if (tags.Any(tag =>
                     string.IsNullOrWhiteSpace(tag) || tag.Trim().Length > StoryRules.MaxTagLength))
        {
            errors["tags"] = ["Tags must not be blank and must not exceed 50 characters."];
        }
        else if (tags.Select(tag => tag.Trim().ToLowerInvariant()).Distinct().Count() != tags.Count)
        {
            errors["tags"] = ["Duplicate tags are not allowed after normalization."];
        }
        if (errors.Count > 0)
        {
            throw new ValidationException("Story input is invalid.", errors);
        }
    }

    private static ValidationException Field(string key, string message) =>
        new("Story input is invalid.", new Dictionary<string, string[]> { { key, [message] } });

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static StoryResponse Map(StoryEntity story) =>
        new(
            story.Id, story.Title, story.Slug, story.Synopsis, story.LanguageCode,
            story.Status, story.Visibility, story.ContentRating, story.CoverMediaAssetId,
            story.PublishedAt, story.ArchivedAt, story.CreatedAt, story.UpdatedAt,
            story.StoryCategories.Select(join => MapCategory(join.Category)).ToArray(),
            story.StoryTags.Select(join =>
                new TagResponse(join.Tag.Id, join.Tag.Name, join.Tag.Slug)).ToArray(),
            story.StoryType, story.ReadingMode);

    private static CategoryResponse MapCategory(Category category) =>
        new(category.Id, category.Code, category.Name, category.Slug,
            category.IsActive, category.SortOrder);
}
